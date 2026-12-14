import {useState} from 'react';
import {useMutation, useQueryClient} from '@tanstack/react-query';
import {updateCourse} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {Modal} from '../../../components/shared/Modal.tsx';
import {CourseDto, CreateCourseCommand} from '../../../types/CourseTypes.ts';
import {Action, ErrorText, Field, Hint, Panel, Row} from '../../assignments/setup/SetupStyles.ts';
import {CourseDescriptionField} from './CourseDescriptionField.tsx';

export function CourseEdit({course}: {course: CourseDto}) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <Action type="button" $secondary onClick={() => setOpen(true)}>Редагувати курс</Action>
      {open && <CourseEditForm course={course} onClose={() => setOpen(false)}/>}
    </>
  );
}

function CourseEditForm({course, onClose}: {course: CourseDto; onClose: () => void}) {
  const [title, setTitle] = useState(course.title);
  const [description, setDescription] = useState(course.description ?? '');
  const cache = useQueryClient();
  const save = useMutation({
    mutationFn: (details: CreateCourseCommand) => updateCourse(course.id, details),
    onSuccess: updated => {
      cache.setQueryData(['courses', course.id], updated);
      void cache.invalidateQueries({queryKey: ['courses']});
      onClose();
    },
  });
  const details = {title: title.trim(), description: description.trim()};
  const valid = details.title.length >= 3 && details.title.length <= 100 &&
    details.description.length >= 10 && details.description.length <= 500;
  const changed = details.title !== course.title || details.description !== course.description;
  const close = () => { if (!save.isPending) onClose(); };

  return (
    <Modal title="Редагувати курс" onCancel={close}>
      <Panel as="form" onSubmit={event => {
        event.preventDefault();
        if (valid && changed && !save.isPending) save.mutate(details);
      }}>
        <div>
          <Field>Назва курсу
            <input maxLength={100} value={title} disabled={save.isPending}
              aria-describedby="course-edit-title-hint" onChange={event => setTitle(event.target.value)}/>
          </Field>
          <Hint id="course-edit-title-hint">3–100 символів.</Hint>
        </div>
        <CourseDescriptionField value={description} onChange={setDescription} disabled={save.isPending}/>
        {save.isError && <ErrorText role="alert">Не вдалося зберегти зміни. Спробуйте ще раз.</ErrorText>}
        <Row>
          <Action type="button" $secondary disabled={save.isPending} onClick={close}>Скасувати</Action>
          <Action type="submit" disabled={!valid || !changed || save.isPending}>
            {save.isPending ? 'Збереження…' : 'Зберегти зміни'}
          </Action>
        </Row>
      </Panel>
    </Modal>
  );
}
