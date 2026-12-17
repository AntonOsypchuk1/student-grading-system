import styled from 'styled-components';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useStudentSubmissions} from '../../../hooks/useStudentSubmissions.ts';
import {latestByAssignment, latestPublishedByAssignment} from '../student/studentSubmissionState.ts';
import {AssignmentsList} from './AssignmentsList.tsx';

const GroupContainer = styled.div`
    margin-bottom: 2rem;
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
  studentId?: string;
}

export function GroupAssignments({groupId, groupName, courseId, showTeacherStatus, studentId}: GroupAssignmentsProps) {
  const {getAssignmentsByGroupAndCourseQuery} = useAssignments({courseId, groupId});
  const {data: assignments, isLoading, isError} = getAssignmentsByGroupAndCourseQuery;
  const submissions = useStudentSubmissions(studentId);
  const student = studentId ? {
    latest: submissions.data ? latestByAssignment(submissions.data) : undefined,
    published: latestPublishedByAssignment(submissions.data ?? []),
    statusUnavailable: submissions.isError,
  } : undefined;

  if (isLoading) return <div>Завантаження завдань...</div>;
  if (isError) return <div role="alert">Не вдалося завантажити завдання</div>;
  if (!assignments?.length) return <div>Завдань не знайдено</div>;

  return (
    <GroupContainer>
      {!student && <GroupHeader>{groupName}</GroupHeader>}
      <AssignmentsList assignments={assignments} showTeacherStatus={showTeacherStatus} student={student}/>
    </GroupContainer>
  );
}
