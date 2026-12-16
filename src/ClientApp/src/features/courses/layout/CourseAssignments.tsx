import {Link, useParams} from "react-router-dom";
import {useGroups} from "../../../hooks/useGroups.ts";
import {useCoursesByTeacher} from "../../../hooks/useCourses.ts";
import {ErrorMessage, LoadingWrapper} from "../styles.ts";
import styled from 'styled-components';
import {Action, Row} from '../../assignments/setup/SetupStyles.ts';
import {GroupAssignments} from "../../assignments/sub/GroupAssignments.tsx";
import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import {useState} from "react";
import {MainContent} from "../../../components/shared/StyledComponents.ts";
import GroupsSidebar from "../sub/GroupsSidebar.tsx";

const LayoutContainer = styled.div<{ hasSidebar: boolean }>`
    display: grid;
    grid-template-columns: ${({hasSidebar}) =>
            hasSidebar ? '250px 1fr' : '1fr'};
    gap: 20px;
    height: 78vh;
`;

const SectionHeader = styled(Row)`
    justify-content: space-between;
    margin-bottom: .75rem;

    h3 {
        margin: 0;
    }
`;

export default function CourseAssignments() {
  const {courseId} = useParams<{ courseId: string }>();
  const {user} = useAuthContext();
  const userRole = user.data?.role.toLowerCase();
  const {data: ownedCourses} = useCoursesByTeacher(userRole === 'teacher' ? user.data?.id : undefined);
  const showTeacherStatus = userRole === 'teacher' && !!ownedCourses?.some(course => course.id === courseId);
  const [selectedGroupId, setSelectedGroupId] = useState<string | null>(null);
  const {getGroupsByCourseIdQuery, getGroupByCurrentStudentQuery} = useGroups({courseId});
  const {data: groups, isLoading} = getGroupsByCourseIdQuery;

  const teacher = userRole === 'teacher';
  const studentGroupId = getGroupByCurrentStudentQuery.data?.id;
  const group = groups?.find(item => item.id === (teacher ? selectedGroupId : studentGroupId));
  const groupId = group?.id;

  if (isLoading || (userRole === 'student' && getGroupByCurrentStudentQuery.isLoading)) {
    return <LoadingWrapper>Завантаження...</LoadingWrapper>;
  }
  if (getGroupsByCourseIdQuery.isError) return <ErrorMessage>Не вдалося завантажити групи</ErrorMessage>;
  if (!teacher && !groupId) return <ErrorMessage>Вас не віднесено до жодної групи цього курсу</ErrorMessage>;

  return (
    <LayoutContainer hasSidebar={teacher}>
      {teacher && (
        <GroupsSidebar
          groups={groups ?? []}
          selectedGroupId={groupId ?? null}
          onGroupSelect={setSelectedGroupId}
        />
      )}

      <MainContent>
        <SectionHeader>
          <h3>Завдання</h3>
          {showTeacherStatus && !!groups?.length && (
            <Action as={Link} to={`/courses/${courseId}/assignments/new`}>Створити завдання</Action>
          )}
        </SectionHeader>
        {courseId && (
          <GroupAssignments
            groupId={groupId}
            groupName={group?.name ?? 'Усі групи'}
            courseId={courseId}
            showTeacherStatus={showTeacherStatus}
            studentId={userRole === 'student' ? user.data?.id : undefined}
          />
        )}
      </MainContent>
    </LayoutContainer>
  );
}
