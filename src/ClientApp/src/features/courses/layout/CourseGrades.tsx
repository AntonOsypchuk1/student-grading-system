// features/courses/layout/CourseGrades.tsx
import {useParams} from "react-router-dom";
import {useState} from "react";
import styled from "styled-components";
import {useGroups} from "../../../hooks/useGroups";
import {FallbackItem, MainContent} from "../../../components/shared/StyledComponents";
import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import type {CourseGradingDto} from "../../../types/AnalysisTypes.ts";
import GroupsSidebar from "../sub/GroupsSidebar.tsx";
import {useGrading} from "../../../hooks/useGrading.ts";
import {Table, Td, Th, Tr} from "../../../components/shared/Table.tsx";
import StudentCourseGrades from "./StudentCourseGrades.tsx";

const Container = styled.div`
    display: grid;
    grid-template-columns: 250px 1fr;
    gap: 2rem;
`;

const Header = styled.div`
    margin-bottom: 2rem;

    h2 {
        margin: 0 0 0.5rem 0;
        color: ${props => props.theme.colors.gray[800]};
    }

    p {
        color: ${props => props.theme.colors.gray[500]};
        margin: 0;
    }
`;

const GradeCell = styled.div<{ $isFinalized: boolean }>`
    display: inline-flex;
    align-items: center;
    padding: 0.25rem 0.75rem;
    border-radius: 4px;
    font-weight: 500;
    background: ${props => props.$isFinalized
  ? props.theme.colors.success + '20'
  : props.theme.colors.danger + '20'};
    color: ${props => props.$isFinalized
  ? props.theme.colors.success
  : props.theme.colors.danger};
`;

export default function CourseGrades() {
  const {user} = useAuthContext();
  const role = user.data?.role.toLowerCase();
  if (role === 'student') return <StudentCourseGrades/>;
  if (role === 'teacher') return <TeacherCourseGrades/>;
  return <FallbackItem>Оцінки недоступні</FallbackItem>;
}

function TeacherCourseGrades() {
  const {courseId} = useParams();
  const {user} = useAuthContext();
  const teacher = user.data?.role.toLowerCase() === 'teacher';
  const [selection, setSelection] = useState<{courseId?: string; groupId: string | null}>({groupId: null});
  const {getGroupsByCourseIdQuery: groups} = useGroups({courseId});
  const selectedGroup = selection.courseId === courseId
    ? groups.data?.find(group => group.id === selection.groupId)
    : undefined;
  const {getGradingResultByCourseAndGroupQuery: grades} = useGrading({
    groupId: selectedGroup?.id,
    courseId,
    teacherGradebook: teacher,
  });

  if (groups.isLoading) return <FallbackItem>Завантаження груп...</FallbackItem>;
  if (groups.isError) return <FallbackItem>Не вдалося завантажити групи</FallbackItem>;
  if (!teacher && !groups.data?.length) return <FallbackItem>Для цього курсу не знайдено груп</FallbackItem>;

  return (
    <Container>
      <GroupsSidebar groups={groups.data ?? []} selectedGroupId={selectedGroup?.id ?? null} includeAll={teacher}
        onGroupSelect={groupId => setSelection({courseId, groupId})}/>
      <MainContent>
        {!teacher && !selectedGroup ? (
          <FallbackItem>Виберіть групу для перегляду оцінок</FallbackItem>
        ) : grades.isPending ? (
          <FallbackItem>Завантаження оцінок...</FallbackItem>
        ) : grades.isError ? (
          <FallbackItem>Не вдалося завантажити оцінки</FallbackItem>
        ) : (
          <CourseGradebook data={grades.data} groupLabel={selectedGroup?.name ?? 'Усі групи'}/>
        )}
      </MainContent>
    </Container>
  );
}

function CourseGradebook({data, groupLabel}: {data: CourseGradingDto; groupLabel: string}) {
  const assignments = data.assignmentResults;
  const students = data.students?.length ? data.students : Array.from(
    new Map(assignments.flatMap(assignment => assignment.results.map(result =>
      [result.studentId, {id: result.studentId, fullName: result.studentName}] as const))).values(),
  );
  const resultsByAssignment = assignments.map(assignment =>
    new Map(assignment.results.map(result => [result.studentId, result] as const)));

  if (!assignments.length) return <FallbackItem>Завдань не знайдено</FallbackItem>;
  if (!students.length) return <FallbackItem>Студентів не знайдено</FallbackItem>;

  return (
    <>
      <Header>
        <h2>Оцінки · {groupLabel}</h2>
        <p>Всього завдань: {assignments.length}</p>
      </Header>
      <Table>
        <thead>
          <tr>
            <Th>Студент</Th>
            {assignments.map((assignment, index) => <Th key={assignment.id}>{assignment.title || index + 1}</Th>)}
            <Th>Середнє</Th>
          </tr>
        </thead>
        <tbody>
          {students.map(student => {
            const results = resultsByAssignment.map(assignment => assignment.get(student.id));
            const grades = results.map(result => result?.editedGrade ?? result?.generatedGrade);
            const graded = grades.filter(grade => grade != null);
            const average = graded.length ? (graded.reduce((sum, grade) => sum + grade, 0) / graded.length).toFixed(2) : '—';

            return (
              <Tr key={student.id}>
                <Td>{student.fullName}</Td>
                {results.map((result, index) => (
                  <Td key={assignments[index].id}>
                    {grades[index] != null ? (
                      <GradeCell $isFinalized={result?.isFinalized ?? false}>{grades[index]}</GradeCell>
                    ) : (
                      !result ? 'Не призначено' : result.submissionDate ? 'Не оцінено' : 'Не подано'
                    )}
                  </Td>
                ))}
                <Td>{average}</Td>
              </Tr>
            );
          })}
        </tbody>
      </Table>
    </>
  );
}
