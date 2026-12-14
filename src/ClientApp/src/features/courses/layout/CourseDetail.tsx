import {useParams} from 'react-router-dom';
import styled from 'styled-components';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {useCourses, useCoursesByTeacher} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {Panel, Row} from '../../assignments/setup/SetupStyles.ts';
import {CourseEdit} from '../sub/CourseEdit.tsx';
import {CourseGroups} from '../sub/CourseGroups.tsx';
import {CourseContainer, CourseTitle, ErrorMessage, LoadingWrapper} from '../styles.ts';

const Overview = styled.div`
  display: grid;
  grid-template-columns: minmax(13rem, 1fr) minmax(0, 2fr);
  align-items: start;
  gap: 1.5rem;
  margin-top: 1.5rem;

  @media (max-width: 900px) {
    grid-template-columns: 1fr;
  }
`;

const DescriptionPanel = styled(Panel)`
  min-width: 0;

  dl, dd {
    margin: 0;
  }

  > ${Row} h2 {
    font-size: 1.125rem;
    margin: 0;
  }

  p {
    color: ${p => p.theme.colors.gray[700]};
    line-height: 1.6;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
`;

const CourseFacts = styled.dl`
  display: flex;
  flex-wrap: wrap;
  gap: .75rem 2rem;
  border-top: 1px solid ${p => p.theme.colors.gray[300]};
  padding-top: .75rem;

  dt {
    color: ${p => p.theme.colors.gray[500]};
    font-size: .875rem;
  }

  dd {
    margin-top: .25rem;
    overflow-wrap: anywhere;
  }
`;

export default function CourseDetail() {
  const {courseId = ''} = useParams();
  const {user} = useAuthContext();
  const teacher = user.data?.role.toLowerCase() === 'teacher';
  const ownedCourses = useCoursesByTeacher(teacher ? user.data?.id : undefined);
  const canManage = teacher && !!ownedCourses.data?.some(course => course.id === courseId);
  const {getCourseByIdQuery} = useCourses(courseId);
  const {getGroupsByCourseIdQuery} = useGroups({courseId});

  const {data: course, isLoading: courseLoading} = getCourseByIdQuery;
  const {data: groups = [], isLoading: groupsLoading, isError: groupsUnavailable} = getGroupsByCourseIdQuery;

  if (courseLoading || groupsLoading) {
    return <LoadingWrapper>Завантаження деталей курсу...</LoadingWrapper>;
  }

  if (!course) return <ErrorMessage>Курс не знайдено</ErrorMessage>;

  const teacherNames = course.teachers?.map(teacher => teacher.fullName).filter(Boolean) ?? [];
  const studentCount = new Set(groups.flatMap(group => (group.students ?? []).map(student => student.id))).size;

  return (
    <CourseContainer>
      <CourseTitle>{course.title}</CourseTitle>
      <Overview>
        <Panel>
          <CourseGroups courseId={course.id} groups={groups} canManage={canManage} unavailable={groupsUnavailable}/>
        </Panel>
        <DescriptionPanel>
          <Row style={{justifyContent: 'space-between'}}>
            <h2>Опис курсу</h2>
            {canManage && <CourseEdit key={course.id} course={course}/>}
          </Row>
          {course.description?.trim()
            ? <MarkdownPreview text={course.description}/>
            : <p>Опис курсу ще не додано.</p>}
          {(teacherNames.length > 0 || !groupsUnavailable) && (
            <CourseFacts>
              {teacherNames.length > 0 && <div><dt>Викладачі</dt><dd>{teacherNames.join(', ')}</dd></div>}
              {!groupsUnavailable && <div><dt>Групи</dt><dd>{groups.length}</dd></div>}
              {!groupsUnavailable && <div><dt>Студенти</dt><dd>{studentCount}</dd></div>}
            </CourseFacts>
          )}
        </DescriptionPanel>
      </Overview>
    </CourseContainer>
  );
}
