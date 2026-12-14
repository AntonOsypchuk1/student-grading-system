import {useQuery} from '@tanstack/react-query';
import styled from 'styled-components';
import {listRubrics} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {useDocuments} from '../../../hooks/useDocuments.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {AssignmentDto, assignmentGroupIds} from '../../../types/AssignmentTypes.ts';

const StatusList = styled.ul`
  display: flex;
  flex-wrap: wrap;
  gap: .5rem;
  padding: 0;
  margin: 0 0 .75rem;
  list-style: none;
`;

const Status = styled.li<{ $positive?: boolean }>`
  border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 4px;
  padding: .25rem .5rem;
  background: ${p => p.theme.colors.gray[50]};
  color: ${p => p.$positive ? p.theme.colors.primaryHover : p.theme.colors.gray[700]};
  font-size: .875rem;
`;

export function AssignmentStatus({assignment}: {assignment: AssignmentDto}) {
  const {getGroupsByCourseIdQuery: groups} = useGroups({courseId: assignment.courseId});
  const {getDocumentsByAssignmentIdQuery: documents} = useDocuments({assignmentId: assignment.id});
  const rubrics = useQuery({
    queryKey: ['atomicRubrics', assignment.id],
    queryFn: () => listRubrics(assignment.id),
  });

  const groupIds = new Set(assignmentGroupIds(assignment));
  const assignedGroups = groups.data?.filter(group => groupIds.has(group.id)) ?? [];
  const students = assignedGroups.flatMap(group => group.students ?? []);
  const rosterLoaded = groupIds.size > 0 && groupIds.size === assignedGroups.length &&
    students.every(student => !!student.userId);
  const studentIds = new Set(students.map(student => student.userId).filter(Boolean));
  const submittingStudentIds = new Set(documents.data?.map(document => document.userId));
  const submitted = [...studentIds].filter(id => id != null && submittingStudentIds.has(id)).length;
  const rubricPublished = !!rubrics.data?.length;

  let submissionStatus = 'Подання: завантаження…';
  if (groups.isError || documents.isError || (groups.isSuccess && !rosterLoaded)) {
    submissionStatus = 'Дані про подання недоступні';
  } else if (groups.isSuccess && documents.isSuccess) {
    submissionStatus = studentIds.size
      ? `Подали роботу: ${submitted} з ${studentIds.size}`
      : 'У групах ще немає студентів';
  }

  let rubricStatus = 'Рубрика: завантаження…';
  if (rubrics.isError) {
    rubricStatus = 'Статус рубрики недоступний';
  } else if (rubrics.isSuccess) {
    rubricStatus = rubricPublished ? 'Рубрику опубліковано' : 'Без опублікованої рубрики';
  }

  return (
    <StatusList aria-label="Стан завдання">
      <Status>{submissionStatus}</Status>
      <Status $positive={rubrics.isSuccess && rubricPublished}>{rubricStatus}</Status>
    </StatusList>
  );
}
