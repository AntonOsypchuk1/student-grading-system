import {useState, useRef} from 'react';
import {Link, useNavigate, useParams} from 'react-router-dom';
import {DiscardDraftButton, DraftStatus, FillExampleButton} from '../../../components/form/DraftStatus.tsx';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useCoursesByTeacher} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {useAssignmentsMutation} from '../../../hooks/useAssignments.ts';
import {useQueryClient} from '@tanstack/react-query';
import {publishRubric} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {Action, ErrorText, Hint, Panel, Row, SetupPage} from './SetupStyles.ts';
import {AssignmentFields, AssignmentFieldsValue, isAssignmentFields, validAssignmentFields} from './AssignmentFields.tsx';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {buildRubric, emptyRubric, isRubricDraft, rubricDraftKey, type RubricDraft} from './rubricDraft.ts';
import {rubricPublicationKey} from './rubricPublication.ts';
import {assignmentExample} from './gitDemo.ts';
import {RubricEditor, RubricReadOnly} from './RubricEditor.tsx';
import styled from 'styled-components';
import axios from 'axios';
const Steps = styled.ol`
  display: flex; gap: .75rem; padding: 0; list-style: none;
  li { flex: 1; border-bottom: 3px solid ${p=>p.theme.colors.gray[300]}; padding: .5rem 0; color: ${p=>p.theme.colors.gray[500]}; }
  li[aria-current], li[data-complete='true'] { color: ${p=>p.theme.colors.primary}; border-color: ${p=>p.theme.colors.primary}; font-weight: 500; }
  li[data-skipped='true'] { border-bottom-style: dashed; }
`;
const SkippedStepLabel = styled.span`
  display: inline-block;
  margin-inline-start: .5rem;
  padding: .125rem .375rem;
  border-radius: .25rem;
  background: ${p => p.theme.colors.gray[100]};
  color: ${p => p.theme.colors.gray[700]};
  font-size: ${p => p.theme.typography.fontSize.xs};
`;
type WizardDraft = {
  fields: AssignmentFieldsValue;
  useAllGroups: boolean;
  step: number;
  withRubric: boolean;
  rubric: RubricDraft;
  awaitingCreation?: boolean;
  createdId?: string;
};

function isWizardDraft(value: unknown): value is WizardDraft {
  return typeof value === 'object' && value !== null &&
    'fields' in value && isAssignmentFields(value.fields) &&
    'useAllGroups' in value && typeof value.useAllGroups === 'boolean' &&
    'step' in value && (value.step === 0 || value.step === 1 || value.step === 2) &&
    'withRubric' in value && typeof value.withRubric === 'boolean' &&
    'rubric' in value && isRubricDraft(value.rubric) &&
    (!('awaitingCreation' in value) || typeof value.awaitingCreation === 'boolean') &&
    (!('createdId' in value) || typeof value.createdId === 'string');
}

export default function AssignmentWizard() {
  const {courseId = ''} = useParams();
  const {user: {data: user}} = useAuthContext();

  if (user?.role.toLowerCase() !== 'teacher') {
    return <SetupPage>Доступно лише викладачам.</SetupPage>;
  }
  return <AssignmentWizardForm key={`${user.id}:${courseId}`} courseId={courseId} teacherId={user.id}/>;
}

function AssignmentWizardForm({courseId, teacherId}: {courseId: string; teacherId: string}) {
  const navigate = useNavigate();
  const courses = useCoursesByTeacher(teacherId);
  const course = courses.data?.find(item => item.id === courseId);
  const {getGroupsByCourseIdQuery: groupQuery} = useGroups({courseId: course?.id});
  const groups = groupQuery.data ?? [];
  const {draft: saved, saveDraft, clearDraft, storageError} = useLocalDraft(
    `sgs:assignment-create-draft:v1:${teacherId}:${courseId}`, isWizardDraft,
  );
  const current: WizardDraft = saved ?? {
    fields: {title: '', description: '', dueDate: '', attempts: '3', groupIds: []},
    useAllGroups: true,
    step: 0,
    withRubric: true,
    rubric: emptyRubric(),
  };
  const {title, description, dueDate, attempts} = current.fields;
  const {withRubric, rubric: draft, awaitingCreation: uncertain, createdId} = current;
  const groupIds = current.useAllGroups ? groups.map(group => group.id) :
    current.fields.groupIds.filter(id => groups.some(group => group.id === id));
  const fields = {...current.fields, groupIds};
  const valid = validAssignmentFields(fields);
  const step = valid || createdId || uncertain ? current.step : 0;

  function updateFields(change: Partial<AssignmentFieldsValue>) {
    saveDraft({
      ...current,
      fields: {...current.fields, ...change},
      useAllGroups: change.groupIds === undefined && current.useAllGroups,
    });
  }

  function goToStep(step: number, includeRubric = withRubric) {
    saveDraft({...current, step, withRubric: includeRubric});
  }

  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const gate = useRef(false);
  const {createAssignmentMutation} = useAssignmentsMutation();
  const cache = useQueryClient();
  const definition = buildRubric(description, draft);

  function handOffRubric(assignmentId: string) {
    if (!withRubric || !definition) return;
    try {
      const key = rubricDraftKey(teacherId, assignmentId);
      if (localStorage.getItem(key) === null) {
        localStorage.setItem(key, JSON.stringify(draft));
      }
    } catch {
      // The rubric remains part of the wizard draft if storage is unavailable.
    }
  }

  async function save() {
    if (gate.current || !valid || uncertain || createdId || (withRubric && !definition)) return;
    gate.current = true;
    setBusy(true);
    setError('');
    let progress = {...current, awaitingCreation: true};
    saveDraft(progress);

    try {
      const assignment = await createAssignmentMutation.mutateAsync({
        courseId, groupIds, title: title.trim(), description, maxAttempts: Number(attempts), dueDate,
      });
      progress = {...progress, createdId: assignment.id, awaitingCreation: false};
      saveDraft(progress);

      if (withRubric && definition) {
        const publication = {id: crypto.randomUUID(), definition};
        const key = rubricPublicationKey(rubricDraftKey(teacherId, assignment.id));
        const snapshot = JSON.stringify(publication);
        try {
          localStorage.setItem(key, snapshot);
        } catch {
          // Publication can still proceed when browser storage is unavailable.
        }

        try {
          await publishRubric(assignment.id, definition, publication.id);
          try {
            if (localStorage.getItem(key) === snapshot) localStorage.removeItem(key);
          } catch {
            // Retrying with the stored ID returns the same published version.
          }
        } catch {
          setError('Завдання створено, але публікацію рубрики не підтверджено. Відкрийте рубрику та перевірте версії.');
          return;
        } finally {
          void cache.invalidateQueries({queryKey: ['atomicRubrics', assignment.id]});
        }
      }

      clearDraft(progress);
      navigate(`/assignments/${assignment.id}`, {replace: true});
    } catch (cause) {
      const status = axios.isAxiosError(cause) ? cause.response?.status : undefined;
      if (status === 400 || status === 401 || status === 403) {
        saveDraft({...progress, awaitingCreation: false});
        setError('Не вдалося створити завдання. Перевірте дані та доступ.');
      } else {
        setError('Результат створення невідомий. Перевірте список завдань.');
      }
    } finally {
      gate.current = false;
      setBusy(false);
    }
  }
  if(courses.isPending||groupQuery.isLoading)return <SetupPage>Завантаження...</SetupPage>;
  if(courses.isError||!course||groupQuery.isError)return <SetupPage>Не вдалося завантажити доступний курс або групи.</SetupPage>;
  if(!groups.length)return <SetupPage><Hint>Спочатку додайте навчальні групи до курсу.</Hint><Link to={`/courses/${courseId}`}>До курсу</Link></SetupPage>;
  return <SetupPage><Link to={`/courses/${courseId}`}>{course.title}</Link><h2>Створення завдання</h2>
    <Steps>
      {['Завдання', 'Рубрика', 'Перегляд'].map((label, index) => {
        const skipped = index === 1 && step === 2 && !withRubric;
        return (
          <li
            key={label}
            aria-current={index === step ? 'step' : undefined}
            data-complete={index < step && !skipped}
            data-skipped={skipped}
          >
            {index + 1}. {label}
            {skipped && <SkippedStepLabel>Пропущено</SkippedStepLabel>}
          </li>
        );
      })}
    </Steps>
    {step===0&&<Panel>
      <Row style={{justifyContent: 'flex-end'}}>
        <FillExampleButton disabled={!!title || !!description} onClick={() => updateFields(assignmentExample)}>
          Заповнити приклад
        </FillExampleButton>
      </Row>
      <AssignmentFields value={fields} onChange={updateFields} groups={groups}/>
      <Row><Action type="button" disabled={!valid} onClick={()=>goToStep(1, true)}>Далі: рубрика</Action><Action type="button" $secondary disabled={!valid} onClick={()=>goToStep(2, false)}>Без рубрики</Action></Row>
    </Panel>}
    {step===1&&<><RubricEditor draft={draft} onChange={rubric => saveDraft({...current, rubric})}/><Row><Action type="button" $secondary onClick={()=>goToStep(0)}>Назад</Action><Action type="button" $secondary onClick={()=>goToStep(2, false)}>Пропустити рубрику</Action><Action type="button" disabled={!definition} onClick={()=>goToStep(2, true)}>Переглянути</Action></Row></>}
    {step===2&&<><Panel><h2>{title}</h2><Hint>{groups.filter(g=>groupIds.includes(g.id)).map(g=>g.name).join(', ')} · до {dueDate} · спроб: {attempts}</Hint><MarkdownPreview text={description}/></Panel>
      {withRubric&&definition?<RubricReadOnly definition={definition}/>:<Hint>Завдання буде створено без рубрики. Її можна опублікувати пізніше.</Hint>}
      {withRubric&&<Hint>Публікація створить незмінну версію рубрики. ШІ-оцінювання не запускається.</Hint>}
      {error&&<ErrorText role="alert">{error}</ErrorText>}
      {busy ? <Hint>Збереження…</Hint> : createdId ? (
        <Link to={`/assignments/${createdId}/rubric`} onClick={() => handOffRubric(createdId)}>
          Перейти до рубрики створеного завдання
        </Link>
      ) : uncertain ? (
        <Link to={`/courses/${courseId}/assignments`}>Перевірити завдання курсу</Link>
      ) : (
        <Row>
          <Action type="button" $secondary onClick={() => goToStep(withRubric ? 1 : 0)}>Назад</Action>
          <Action type="button" disabled={!valid || (withRubric && !definition)} onClick={() => void save()}>
            {withRubric ? 'Створити та опублікувати рубрику' : 'Створити завдання'}
          </Action>
        </Row>
      )}
    </>}
    <Row>
      <DraftStatus saved={!!saved} storageError={storageError}/>
      {saved && !busy && <DiscardDraftButton onDiscard={() => {
        clearDraft(saved);
        setError('');
      }}/>}
    </Row>
  </SetupPage>;
}
