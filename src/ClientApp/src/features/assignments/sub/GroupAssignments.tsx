import styled from 'styled-components';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {AssignmentsList} from './AssignmentsList.tsx';

const GroupContainer = styled.div`
    margin-bottom: 2rem;
    overflow: scroll;
    border-right: none;
`;

const GroupHeader = styled.h2`
    font-size: 1.25rem;
    margin-bottom: 1rem;
`;

interface GroupAssignmentsProps {
  groupId?: string;
  groupName: string;
  courseId: string;
  showTeacherStatus?: boolean;
}

export function GroupAssignments({groupId, groupName, courseId, showTeacherStatus}: GroupAssignmentsProps) {
  const {getAssignmentsByGroupAndCourseQuery} = useAssignments({courseId, groupId});
  const {data: assignments, isLoading, isError} = getAssignmentsByGroupAndCourseQuery;

  if (isLoading) return <div>Завантаження завдань...</div>;
  if (isError) return <div role="alert">Не вдалося завантажити завдання</div>;
  if (!assignments?.length) return <div>Завдань не знайдено</div>;

  return (
    <GroupContainer>
      <GroupHeader>{groupName}</GroupHeader>
      <AssignmentsList assignments={assignments} showTeacherStatus={showTeacherStatus}/>
    </GroupContainer>
  );
}
