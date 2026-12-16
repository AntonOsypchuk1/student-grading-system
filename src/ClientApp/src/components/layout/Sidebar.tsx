import {useState} from 'react';
import styled from 'styled-components';
import {NavLink, useMatch} from 'react-router-dom';
import {useAssignments} from '../../hooks/useAssignments';
import {useCoursesByStudent, useCoursesByTeacher} from '../../hooks/useCourses';
import {useGroups} from '../../hooks/useGroups';
import type {AssignmentDto} from '../../types/AssignmentTypes';
import {useAuthContext} from '../../auth/AuthProvider.tsx';

const SidebarContainer = styled.aside`
    display: flex;
    flex-direction: column;
    flex-shrink: 0;
    width: min(16rem, 35%);
    max-height: 88vh;
    overflow: auto;
    padding: 1rem;
    background: ${p => p.theme.colors.white};
    border: 1px solid ${p => p.theme.colors.gray[300]};
    border-radius: 1rem;

    @media (max-width: 640px) {
        width: 100%;
        max-height: 18rem;
    }
`;

const Nav = styled.nav`
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
    gap: 1rem;
    overflow-wrap: anywhere;
`;

const Link = styled(NavLink)`
    display: block;
    padding: .5rem .625rem;
    border-radius: .5rem;
    color: ${p => p.theme.colors.gray[700]};
    font-size: .875rem;
    font-weight: 500;

    &:hover, &[aria-current='page'] {
        color: ${p => p.theme.colors.primary};
        background: ${p => p.theme.colors.gray[100]};
    }
`;

const Courses = styled.section`
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
`;

const SectionTitle = styled.h2`
    margin: 0 0 .25rem;
    color: ${p => p.theme.colors.gray[700]};
    font-size: .875rem;
    font-weight: 600;
`;

const CourseList = styled.div`
    min-height: 0;
    overflow-y: auto;
    overscroll-behavior-y: contain;
    scrollbar-gutter: stable;
    padding: .125rem;
`;

const Branch = styled.details`
    > summary {
        display: flex;
        justify-content: space-between;
        align-items: baseline;
        gap: .375rem;
        padding: .5rem .625rem;
        border-radius: .5rem;
        color: ${p => p.theme.colors.gray[700]};
        font-size: .875rem;
        font-weight: 500;
        list-style: none;
        cursor: pointer;
    }

    > summary::-webkit-details-marker {
        display: none;
    }

    > summary:hover, &[open] > summary {
        background: ${p => p.theme.colors.gray[100]};
        color: ${p => p.theme.colors.primary};
    }

    > summary::after {
        content: '';
        flex: 0 0 .4rem;
        height: .4rem;
        margin-right: .125rem;
        border-right: 2px solid currentColor;
        border-bottom: 2px solid currentColor;
        transform: translateY(-.125rem) rotate(45deg);
    }

    &[open] > summary::after {
        transform: translateY(.0625rem) rotate(225deg);
    }
`;

const BranchContent = styled.div`
    margin: .125rem 0 .25rem .5rem;
    padding-left: .25rem;
    border-left: 1px solid ${p => p.theme.colors.gray[300]};
`;

const Status = styled.p`
    margin: 0;
    padding: .5rem .625rem;
    color: ${p => p.theme.colors.gray[700]};
    font-size: .875rem;
`;

function CourseAssignmentMenu({courseId, role, groupId, groupLoading, groupFailed, active, currentAssignment}: {
  courseId: string;
  role: string;
  groupId?: string;
  groupLoading: boolean;
  groupFailed: boolean;
  active: boolean;
  currentAssignment?: AssignmentDto;
}) {
  const [expanded, setExpanded] = useState(active);
  const canLoad = (expanded || active) && (role === 'teacher' || Boolean(groupId));
  const {getAssignmentsByGroupAndCourseQuery: assignments} = useAssignments({
    courseId: canLoad ? courseId : undefined,
    groupId: canLoad ? groupId : undefined,
  });
  const items = Array.isArray(assignments.data) ? assignments.data : [];
  const visibleAssignments = currentAssignment && !items.some(item => item.id === currentAssignment.id)
    ? [...items, currentAssignment]
    : items;
  const loading = groupLoading || assignments.isLoading;
  const failed = groupFailed || assignments.isError;

  return (
    <Branch open={active || undefined} onToggle={event => setExpanded(event.currentTarget.open)}>
      <summary>Усі завдання</summary>
      <BranchContent>
        <Link to={`/courses/${courseId}/assignments`} end>Огляд завдань</Link>
        {loading && <Status role="status">Завантаження завдань…</Status>}
        {failed && <Status role="alert">Не вдалося завантажити завдання.</Status>}
        {!loading && !failed && !visibleAssignments.length && <Status>Завдань ще немає.</Status>}
        {visibleAssignments.map(assignment => {
          const path = `/assignments/${assignment.id}`;
          return (
            <Branch key={assignment.id} open={assignment.id === currentAssignment?.id || undefined}>
              <summary>{assignment.title}</summary>
              <BranchContent>
                <Link to={path} end>Завдання</Link>
                {role === 'teacher' && (
                  <>
                    <Link to={`${path}/rubric`}>Рубрика</Link>
                    <Link to={`${path}/evaluation`}>Оцінювання</Link>
                  </>
                )}
                {role === 'student' && <Link to={`${path}/submission`}>Подання</Link>}
              </BranchContent>
            </Branch>
          );
        })}
      </BranchContent>
    </Branch>
  );
}

export const Sidebar = () => {
  const {user: {data: user}} = useAuthContext();
  const role = user?.role.toLowerCase() ?? '';
  const teacher = role === 'teacher';
  const student = role === 'student';
  const {data: teacherCourses} = useCoursesByTeacher(teacher ? user?.id : undefined);
  const {data: studentCourses} = useCoursesByStudent(student ? user?.id : undefined);
  const {getGroupByCurrentStudentQuery: group} = useGroups({});
  const courseMatch = useMatch('/courses/:courseId/*');
  const assignmentMatch = useMatch('/assignments/:assignmentId/*');
  const {getAssignmentByIdQuery} = useAssignments({assignmentId: assignmentMatch?.params.assignmentId});
  const currentAssignment = getAssignmentByIdQuery.data;
  const activeCourseId = courseMatch?.params.courseId ?? currentAssignment?.courseId;
  const courses = teacher ? teacherCourses : studentCourses;

  if (!user) return null;

  return (
    <SidebarContainer>
      <Nav aria-label="Навігація робочого простору">
        <div>
          <Link to="/" end>Інформаційна панель</Link>
          {role === 'admin' && <Link to="/groups/new">Створити групу</Link>}
        </div>
        <Courses aria-labelledby="sidebar-courses">
          <SectionTitle id="sidebar-courses">Мої курси</SectionTitle>
          <CourseList>
            {courses?.map(course => {
              const active = course.id === activeCourseId;
              return (
                <Branch key={course.id} open={active || undefined}>
                  <summary>{course.title}</summary>
                  <BranchContent>
                    <Link to={`/courses/${course.id}`} end>Огляд курсу</Link>
                    <CourseAssignmentMenu
                      courseId={course.id}
                      role={role}
                      groupId={student ? group.data?.id : undefined}
                      groupLoading={student && group.isLoading}
                      groupFailed={student && group.isError}
                      active={active && Boolean(currentAssignment || courseMatch?.params['*']?.startsWith('assignments'))}
                      currentAssignment={active ? currentAssignment : undefined}
                    />
                  </BranchContent>
                </Branch>
              );
            })}
          </CourseList>
        </Courses>
      </Nav>
    </SidebarContainer>
  );
};
