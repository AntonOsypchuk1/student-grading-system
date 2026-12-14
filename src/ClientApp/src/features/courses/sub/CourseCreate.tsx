import {useEffect, useRef, useState} from 'react';
import {Link, useNavigate} from 'react-router-dom';
import {useQueryClient} from '@tanstack/react-query';
import axios from 'axios';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useNavigation} from '../../../context/NavigationContext.tsx';
import {assignTeacherToCourse, createCourse, getCoursesByTeacher} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {DiscardDraftButton, DraftStatus, FillExampleButton} from '../../../components/form/DraftStatus.tsx';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import type {CreateCourseCommand} from '../../../types/CourseTypes.ts';
import {courseExample} from '../../assignments/setup/gitDemo.ts';
import {Action, ErrorText, Hint, Panel, Row, SetupPage} from '../../assignments/setup/SetupStyles.ts';
import {CourseFields} from './CourseFields.tsx';
import {isCourseDraft, validCourseFields} from './courseDraft.ts';

type CourseCreateDraft = CreateCourseCommand & {createdId?: string; awaitingCreation?: boolean};

function isCourseCreateDraft(value: unknown): value is CourseCreateDraft {
  return isCourseDraft(value) &&
    (!('createdId' in value) || typeof value.createdId === 'string') &&
    (!('awaitingCreation' in value) || typeof value.awaitingCreation === 'boolean');
}

export default function CourseCreate() {
  const {user: {data: user}} = useAuthContext();
  const {setLinks} = useNavigation();

  useEffect(() => { setLinks([]); }, [setLinks]);

  if (user?.role.toLowerCase() !== 'teacher') return <SetupPage>Доступно лише викладачам.</SetupPage>;
  return <CreateCourseForm key={user.id} teacherId={user.id}/>;
}

function CreateCourseForm({teacherId}: {teacherId: string}) {
  const navigate = useNavigate();
  const cache = useQueryClient();
  const {draft, saveDraft, clearDraft, storageError} = useLocalDraft(
    `sgs:course-create-draft:v1:${teacherId}`, isCourseCreateDraft,
  );
  const fields = draft ?? {title: '', description: ''};
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const gate = useRef(false);
  const valid = validCourseFields(fields);

  async function save() {
    if (gate.current || !valid || fields.awaitingCreation) return;
    gate.current = true;
    setBusy(true);
    setError('');
    let progress: CourseCreateDraft = fields;

    try {
      if (!progress.createdId) {
        progress = {...progress, awaitingCreation: true};
        saveDraft(progress);
        const created = await createCourse({title: fields.title.trim(), description: fields.description.trim()});
        progress = {...progress, createdId: created.id, awaitingCreation: false};
        saveDraft(progress);
      }

      const id = progress.createdId!;
      if (!(await getCoursesByTeacher(teacherId)).some(course => course.id === id)) {
        await assignTeacherToCourse(id, teacherId);
      }
      if (!(await getCoursesByTeacher(teacherId)).some(course => course.id === id)) {
        throw new Error('Course membership was not confirmed.');
      }
      clearDraft(progress);
      await cache.invalidateQueries({queryKey: ['courses']});
      navigate(`/courses/${id}`, {replace: true});
    } catch (cause) {
      if (progress.createdId) {
        setError('Курс створено. Не вдалося підтвердити прив’язку викладача. Спробуйте підтвердити її ще раз.');
      } else if (axios.isAxiosError(cause) && [400, 401, 403].includes(cause.response?.status ?? 0)) {
        saveDraft({...progress, awaitingCreation: false});
        setError('Не вдалося створити курс. Перевірте дані та доступ.');
      }
    } finally {
      gate.current = false;
      setBusy(false);
    }
  }

  return (
    <SetupPage>
      <Link to="/">Мої курси</Link>
      <Row style={{justifyContent: 'space-between'}}>
        <h2>Створення курсу</h2>
        <FillExampleButton disabled={!!draft || busy} onClick={() => saveDraft(courseExample)}>
          Заповнити приклад
        </FillExampleButton>
      </Row>
      <Panel as="form" onSubmit={event => { event.preventDefault(); void save(); }}>
        <CourseFields value={fields} onChange={saveDraft}
          disabled={busy || !!fields.createdId || !!fields.awaitingCreation}/>
        <Hint>Навчальні групи можна додати після створення.</Hint>
        {error && <ErrorText role="alert">{error}</ErrorText>}
        {!busy && fields.awaitingCreation && (
          <ErrorText role="alert">Результат створення невідомий. Перевірте список курсів.</ErrorText>
        )}
        <Row>
          <Link to="/">До курсів</Link>
          {draft && !busy && !draft.createdId && <DiscardDraftButton onDiscard={() => {
            clearDraft(draft);
            setError('');
          }}/>}
          <DraftStatus saved={!!draft} storageError={storageError}/>
          <Action type="submit" disabled={!valid || busy || fields.awaitingCreation}>
            {busy ? 'Збереження…' : fields.createdId ? 'Підтвердити прив’язку викладача' : 'Створити курс'}
          </Action>
        </Row>
      </Panel>
    </SetupPage>
  );
}
