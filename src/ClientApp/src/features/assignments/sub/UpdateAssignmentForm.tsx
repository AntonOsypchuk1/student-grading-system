import {useState, type FormEvent} from 'react';
import {Link, useNavigate, useParams} from 'react-router-dom';
import {useAssignments, useAssignmentsMutation} from '../../../hooks/useAssignments.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {AssignmentDto, assignmentGroupIds} from '../../../types/AssignmentTypes.ts';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {AssignmentFields, validAssignmentFields} from '../setup/AssignmentFields.tsx';
import {Action, ErrorText, Panel, Row, SetupPage} from '../setup/SetupStyles.ts';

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
  const isSubmitting = updateAssignmentMutation.isPending;
  const valid = validAssignmentFields(fields);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!valid || isSubmitting) return;

    try {
      await updateAssignmentMutation.mutateAsync({
        id: assignment.id,
        title: fields.title.trim(),
        description: fields.description,
        dueDate: fields.dueDate === assignment.dueDate.slice(0, 10) ? assignment.dueDate : fields.dueDate,
        maxAttempts: Number(fields.attempts),
        groupIds: fields.groupIds,
      });
      navigate(assignmentPath, {replace: true});
    } catch {
      // The mutation error is displayed below the form.
    }
  }

  return (
    <SetupPage>
      <h2>Редагувати завдання</h2>
      <Panel as="form" onSubmit={save}>
        <fieldset disabled={isSubmitting} style={{display: 'grid', gap: '.75rem', border: 0, padding: 0, margin: 0, minWidth: 0}}>
          <AssignmentFields value={fields} onChange={change => setFields(current => ({...current, ...change}))} groups={groups}/>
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
