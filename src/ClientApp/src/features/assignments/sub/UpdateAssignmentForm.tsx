import {type FormEvent} from 'react';
import {Link, useNavigate, useParams} from 'react-router-dom';
import styled from 'styled-components';
import {useAssignments, useAssignmentsMutation} from '../../../hooks/useAssignments.ts';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import {DiscardDraftButton, DraftStatus, FillExampleButton} from '../../../components/form/DraftStatus.tsx';
import {assignmentExample} from '../setup/gitDemo.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {AssignmentDto, assignmentGroupIds} from '../../../types/AssignmentTypes.ts';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {AssignmentFields, isAssignmentFields, validAssignmentFields} from '../setup/AssignmentFields.tsx';
import {Action, ErrorText, Panel, Row, SetupPage} from '../setup/SetupStyles.ts';

const FormFooter = styled.div`
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: start;
  gap: .75rem;
`;

export default function UpdateAssignmentForm() {
  const {assignmentId} = useParams();
  const {user: {data: user}} = useAuthContext();
  const {getAssignmentByIdQuery: assignment} = useAssignments({assignmentId});
  const {getGroupsByCourseIdQuery: groups} = useGroups({courseId: assignment.data?.courseId});

  if (assignment.isError || groups.isError) {
    return <SetupPage>Не вдалося завантажити завдання або групи.</SetupPage>;
  }
  if (!assignment.data || !groups.data || !user) {
    return <SetupPage>Завантаження...</SetupPage>;
  }

  return <AssignmentEdit key={assignment.data.id} assignment={assignment.data} groups={groups.data} teacherId={user.id}/>;
}

function AssignmentEdit({assignment, groups, teacherId}: {assignment: AssignmentDto; groups: StudentsGroupDto[]; teacherId: string}) {
  const navigate = useNavigate();
  const {updateAssignmentMutation} = useAssignmentsMutation();
  const assignmentPath = `/assignments/${assignment.id}`;
  const {draft, saveDraft, clearDraft, storageError} = useLocalDraft(
    `sgs:assignment-edit-draft:v1:${teacherId}:${assignment.id}`, isAssignmentFields,
  );
  const fields = draft ?? {
    title: assignment.title,
    description: assignment.description,
    dueDate: assignment.dueDate.slice(0, 10),
    attempts: String(assignment.maxAttempts),
    groupIds: assignmentGroupIds(assignment),
  };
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
      if (draft) clearDraft(draft);
      navigate(assignmentPath, {replace: true});
    } catch {
      // The mutation error is displayed below the form.
    }
  }

  return (
    <SetupPage>
      <Row style={{justifyContent: 'space-between'}}>
        <h2>Редагувати завдання</h2>
        <FillExampleButton disabled={!!draft || isSubmitting} onClick={() => saveDraft({...fields, ...assignmentExample})}>
          Заповнити приклад
        </FillExampleButton>
      </Row>
      <Panel as="form" onSubmit={save}>
        <fieldset disabled={isSubmitting} style={{display: 'grid', gap: '.75rem', border: 0, padding: 0, margin: 0, minWidth: 0}}>
          <AssignmentFields value={fields} onChange={change => saveDraft({...fields, ...change})} groups={groups}/>
        </fieldset>
        {updateAssignmentMutation.isError && <ErrorText role="alert">Не вдалося оновити завдання. Перевірте дані та спробуйте ще раз.</ErrorText>}
        <FormFooter>
          <Row>
            <Link to={assignmentPath}>До завдання</Link>
            {draft && !isSubmitting && <DiscardDraftButton onDiscard={() => {
              clearDraft(draft);
              updateAssignmentMutation.reset();
            }}/>}
            <DraftStatus saved={!!draft} storageError={storageError}/>
          </Row>
          <Action type="submit" disabled={!valid || isSubmitting}>{isSubmitting ? 'Збереження…' : 'Зберегти зміни'}</Action>
        </FormFooter>
      </Panel>
    </SetupPage>
  );
}
