import {useState} from 'react';
import {useFieldArray, useForm} from 'react-hook-form';
import {Link, useNavigate, useParams} from 'react-router-dom';
import {useAssignments, useAssignmentsMutation} from '../../../hooks/useAssignments.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {AssignmentDto, assignmentGroupIds, UpdateAssignmentCommand} from '../../../types/AssignmentTypes.ts';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {AssignmentFields, validAssignmentFields} from '../setup/AssignmentFields.tsx';
import {Action, ErrorText, Field, Panel, Row, SetupPage} from '../setup/SetupStyles.ts';

export default function UpdateAssignmentForm() {
  const {assignmentId} = useParams();
  const {getAssignmentByIdQuery: assignment} = useAssignments({assignmentId});
  const {getGroupsByCourseIdQuery: groups} = useGroups({courseId: assignment.data?.courseId});

  if (assignment.isError || groups.isError) {
    return <SetupPage>Не вдалося завантажити завдання або групи.</SetupPage>;
  }
  if (!assignment.data || !groups.data) {
    return <SetupPage>Завантаження...</SetupPage>;
  }

  return <AssignmentEdit key={assignment.data.id} assignment={assignment.data} groups={groups.data}/>;
}

function AssignmentEdit({assignment, groups}: {assignment: AssignmentDto; groups: StudentsGroupDto[]}) {
  const navigate = useNavigate();
  const {updateAssignmentMutation} = useAssignmentsMutation();
  const assignmentPath = `/assignments/${assignment.id}`;
  const [fields, setFields] = useState(() => ({
    title: assignment.title,
    description: assignment.description,
    dueDate: assignment.dueDate.slice(0, 10),
    attempts: String(assignment.maxAttempts),
    groupIds: assignmentGroupIds(assignment),
  }));
  const {register, control, handleSubmit, formState: {dirtyFields, errors, isSubmitting}} =
    useForm<Pick<UpdateAssignmentCommand, 'gradingCriteria'>>({
      defaultValues: {gradingCriteria: assignment.gradingCriteria ?? []},
    });
  const {fields: criteria, append, remove} = useFieldArray({control, name: 'gradingCriteria'});
  const valid = validAssignmentFields(fields);

  const save = handleSubmit(async ({gradingCriteria}) => {
    if (!valid) return;

    try {
      await updateAssignmentMutation.mutateAsync({
        id: assignment.id,
        title: fields.title.trim(),
        description: fields.description,
        dueDate: fields.dueDate === assignment.dueDate.slice(0, 10) ? assignment.dueDate : fields.dueDate,
        maxAttempts: Number(fields.attempts),
        groupIds: fields.groupIds,
        gradingCriteria: dirtyFields.gradingCriteria ? gradingCriteria : undefined,
      });
      navigate(assignmentPath, {replace: true});
    } catch {
      // The mutation error is displayed below the form.
    }
  });

  return (
    <SetupPage>
      <h2>Редагувати завдання</h2>
      <Panel as="form" onSubmit={save}>
        <fieldset disabled={isSubmitting} style={{display: 'grid', gap: '.75rem', border: 0, padding: 0, margin: 0, minWidth: 0}}>
          <AssignmentFields value={fields} onChange={change => setFields(current => ({...current, ...change}))} groups={groups}/>
          <details>
            <summary>Критерії ручного оцінювання</summary>
            {criteria.map((criterion, index) => (
              <Panel key={criterion.id}>
                <Field>Назва критерію<input {...register(`gradingCriteria.${index}.title`, {required: true})}/></Field>
                <Field>Опис критерію<input {...register(`gradingCriteria.${index}.description`, {required: true})}/></Field>
                <Row>
                  <Field>Макс. бал<input type="number" min={1} max={100}
                    {...register(`gradingCriteria.${index}.maxGrade`, {valueAsNumber: true, required: true, min: 1, max: 100})}/></Field>
                  <Field>Вага<input type="number" min={0.1} max={1} step={0.1}
                    {...register(`gradingCriteria.${index}.weight`, {valueAsNumber: true, required: true, min: 0.1, max: 1})}/></Field>
                </Row>
                <Row><Action type="button" $secondary disabled={criteria.length <= 1} onClick={() => remove(index)}>Видалити критерій</Action></Row>
              </Panel>
            ))}
            <Action type="button" $secondary disabled={criteria.length >= 5}
              onClick={() => append({id: '00000000-0000-0000-0000-000000000000', title: '', description: '', maxGrade: 0, weight: 0})}>
              Додати критерій
            </Action>
          </details>
          {errors.gradingCriteria && <ErrorText role="alert">Перевірте назву, опис, бали та вагу критеріїв.</ErrorText>}
        </fieldset>
        {updateAssignmentMutation.isError && <ErrorText role="alert">Не вдалося оновити завдання. Перевірте дані та спробуйте ще раз.</ErrorText>}
        <Row>
          <Link to={assignmentPath}>Скасувати</Link>
          <Action type="submit" disabled={!valid || isSubmitting}>{isSubmitting ? 'Збереження…' : 'Зберегти зміни'}</Action>
        </Row>
      </Panel>
    </SetupPage>
  );
}
