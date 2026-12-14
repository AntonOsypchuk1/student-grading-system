import {useState} from 'react';
import {useMutation, useQueryClient} from '@tanstack/react-query';
import {updateCourse} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import {DiscardDraftButton, DraftStatus, FillExampleButton} from '../../../components/form/DraftStatus.tsx';
import {Modal} from '../../../components/shared/Modal.tsx';
import {CourseDto, CreateCourseCommand} from '../../../types/CourseTypes.ts';
import {Action, ErrorText, Panel, Row} from '../../assignments/setup/SetupStyles.ts';
import {CourseFields} from './CourseFields.tsx';
import {isCourseDraft, validCourseFields} from './courseDraft.ts';
import {courseExample} from '../../assignments/setup/gitDemo.ts';

export function CourseEdit({course}: {course: CourseDto}) {
  const [open, setOpen] = useState(false);
  const {user: {data: user}} = useAuthContext();

  return (
    <>
      <Action type="button" $secondary onClick={() => setOpen(true)}>Редагувати курс</Action>
      {open && user && <CourseEditForm course={course} teacherId={user.id} onClose={() => setOpen(false)}/>}
    </>
  );
}

function CourseEditForm({course, teacherId, onClose}: {course: CourseDto; teacherId: string; onClose: () => void}) {
  const {draft, saveDraft, clearDraft, storageError} = useLocalDraft(
    `sgs:course-edit-draft:v1:${teacherId}:${course.id}`, isCourseDraft,
  );
  const fields = draft ?? {title: course.title, description: course.description ?? ''};
  const cache = useQueryClient();
  const save = useMutation({
    mutationFn: (fields: CreateCourseCommand) => updateCourse(course.id, {title: fields.title.trim(), description: fields.description.trim()}),
    onSuccess: (updated, submitted) => {
      clearDraft(submitted);
      cache.setQueryData(['courses', course.id], updated);
      void cache.invalidateQueries({queryKey: ['courses']});
      onClose();
    },
  });
  const valid = validCourseFields(fields);
  const changed = fields.title.trim() !== course.title || fields.description.trim() !== course.description;
  const close = () => { if (!save.isPending) onClose(); };

  return (
    <Modal title="Редагувати курс" onCancel={close}>
      <Panel as="form" onSubmit={event => {
        event.preventDefault();
        if (valid && changed && !save.isPending) save.mutate(fields);
      }}>
        <Row style={{justifyContent: 'flex-end'}}>
          <FillExampleButton disabled={!!draft || save.isPending} onClick={() => saveDraft(courseExample)}>
            Заповнити приклад
          </FillExampleButton>
        </Row>
        <CourseFields value={fields} onChange={saveDraft} disabled={save.isPending}/>
        {save.isError && <ErrorText role="alert">Не вдалося зберегти зміни. Спробуйте ще раз.</ErrorText>}
        <Row>
          <Action type="button" $secondary disabled={save.isPending} onClick={close}>Закрити</Action>
          {draft && !save.isPending && <DiscardDraftButton onDiscard={() => {
            clearDraft(draft);
            save.reset();
          }}/>}
          <DraftStatus saved={!!draft} storageError={storageError}/>
          <Action type="submit" disabled={!valid || !changed || save.isPending}>
            {save.isPending ? 'Збереження…' : 'Зберегти зміни'}
          </Action>
        </Row>
      </Panel>
    </Modal>
  );
}
