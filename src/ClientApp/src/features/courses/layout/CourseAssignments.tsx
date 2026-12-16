import {useNavigate, useParams} from "react-router-dom";
import {useGroups} from "../../../hooks/useGroups.ts";
import {useCoursesByTeacher} from "../../../hooks/useCourses.ts";
import {ErrorMessage, LoadingWrapper} from "../styles.ts";
import styled from 'styled-components';
import {compactButton} from '../../../styles/compactButton.ts';
import {GroupAssignments} from "../../assignments/sub/GroupAssignments.tsx";
import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import {useState} from "react";
import {MainContent} from "../../../components/shared/StyledComponents.ts";
import GroupsSidebar from "../sub/GroupsSidebar.tsx";

const LayoutContainer = styled.div<{ hasSidebar: boolean }>`
    position: relative;
    display: grid;
    grid-template-columns: ${({hasSidebar}) =>
            hasSidebar ? '250px 1fr' : '1fr'};
    gap: 20px;
    height: 78vh;
`;

const FloatingButton = styled.button`
    position: absolute;
    bottom: 0;
    right: 0;
    ${compactButton}
    background-color: ${props => props.theme.colors.primary};
    color: white;
    border: none;
    border-radius: 4px;
    cursor: pointer;
    font-weight: 500;
    box-shadow: 0 2px 8px rgba(0, 0, 0, 0.15);
    z-index: 10;

    &:hover {
        opacity: 0.9;
        transform: translateY(-1px);
        box-shadow: 0 4px 12px rgba(0, 0, 0, 0.2);
    }

    transition: all 0.2s ease;
`;

export default function CourseAssignments() {
  const {courseId} = useParams<{ courseId: string }>();
  const {user} = useAuthContext();
  const userRole = user.data?.role.toLowerCase();
  const {data: ownedCourses} = useCoursesByTeacher(userRole === 'teacher' ? user.data?.id : undefined);
  const showTeacherStatus = userRole === 'teacher' && !!ownedCourses?.some(course => course.id === courseId);
  const navigate = useNavigate();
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
        <h3>Завдання</h3>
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

      {showTeacherStatus && !!groups?.length && (
        <FloatingButton onClick={() => navigate(`/courses/${courseId}/assignments/new`)}>
          Створити завдання
        </FloatingButton>
      )}
    </LayoutContainer>
  );
}
