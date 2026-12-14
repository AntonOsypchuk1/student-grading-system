import {Link, useParams} from "react-router-dom";
import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import {useCoursesByTeacher} from "../../../hooks/useCourses.ts";
import {CourseGroupPicker} from "../sub/CourseGroupPicker.tsx";
import {AssignmentsList as AssignmentCards} from "../../assignments/sub/AssignmentsList.tsx";
import {assignmentGroupIds} from "../../../types/AssignmentTypes.ts";
import {useCourses} from "../../../hooks/useCourses";
import {useGroups} from "../../../hooks/useGroups";
import {useAssignments} from "../../../hooks/useAssignments";
import {useState} from "react";
import {
  AssignmentCard,
  AssignmentDescription,
  AssignmentHeader,
  AssignmentsList,
  AssignmentTitle,
  ContentGrid,
  CourseContainer,
  CourseDescription,
  CourseHeader,
  CourseStats,
  CourseTitle,
  DueDate,
  ErrorMessage,
  FilterInfo,
  GroupCard,
  GroupCount,
  GroupDetails,
  GroupHeader,
  GroupName,
  GroupsContainer,
  LeftSection,
  LoadingWrapper,
  SectionHeader,
  SectionTitle,
  StatBox,
  StudentItem,
  StudentsList
} from "../styles.ts";
import {StatLabel, StatNumber} from "../../dashboard/styles.tsx";
import {MainContent} from "../../../components/shared/StyledComponents.ts";

export default function CourseDetail() {
  const {courseId} = useParams<{ courseId: string }>();
  const {user} = useAuthContext();
  const teacher = user.data?.role.toLowerCase() === 'teacher';
  const ownedCourses = useCoursesByTeacher(teacher ? user.data?.id : undefined);
  const canManage = teacher && !!ownedCourses.data?.some(c => c.id === courseId);
  const {getCourseByIdQuery} = useCourses(courseId!);
  const {getGroupsByCourseIdQuery} = useGroups({courseId: courseId!});
  const [selectedGroupId, setSelectedGroupId] = useState<string | null>(null);

  const {getAssignmentsByGroupAndCourseQuery} = useAssignments({
    groupId: selectedGroupId ?? undefined,
    courseId: courseId!
  });

  const {data: course, isLoading: courseLoading} = getCourseByIdQuery;
  const {data: groups, isLoading: groupsLoading} = getGroupsByCourseIdQuery;
  const {data: assignments, isLoading: assignmentsLoading} = getAssignmentsByGroupAndCourseQuery;

  if (courseLoading || groupsLoading) {
    return <LoadingWrapper>Завантаження деталей курсу...</LoadingWrapper>;
  }

  if (!course) return <ErrorMessage>Курс не знайдено</ErrorMessage>;

  return (
    <CourseContainer>
      <CourseHeader>
        <div>
          <CourseTitle>{course.title}</CourseTitle>
          <CourseDescription>{course.description}</CourseDescription>
        </div>
        <CourseStats>
          <StatBox>
            <StatNumber>{groups?.length || 0}</StatNumber>
            <StatLabel>Груп</StatLabel>
          </StatBox>
          <StatBox>
            <StatNumber>{assignments?.length || 0}</StatNumber>
            <StatLabel>Завдання</StatLabel>
          </StatBox>
        </CourseStats>
      </CourseHeader>

      <ContentGrid>
        <LeftSection>
          <SectionTitle>Групи</SectionTitle>
          {canManage && <CourseGroupPicker courseId={course.id} linkedIds={(groups ?? []).map(g => g.id)}/>}
          <button type="button" onClick={() => setSelectedGroupId(null)}>Усі групи</button>
          <GroupsContainer>
            {groups?.map(group => (
              <GroupCard
                key={group.id}
                isSelected={selectedGroupId === group.id}
                onClick={() => setSelectedGroupId(group.id)}
              >
                <GroupHeader>
                  <GroupName>{group.name}</GroupName>
                  <GroupCount>{group.students?.length || 0} студентів</GroupCount>
                </GroupHeader>
                {selectedGroupId === group.id && (
                  <GroupDetails>
                    <StudentsList>
                      {group.students?.map(student => (
                        <StudentItem key={student.id}>
                          {student.fullName}
                        </StudentItem>
                      ))}
                    </StudentsList>
                  </GroupDetails>
                )}
              </GroupCard>
            ))}
          </GroupsContainer>
        </LeftSection>

        <MainContent>
          <SectionHeader>
            <SectionTitle>Завдання</SectionTitle>
            {canManage && !!groups?.length && <Link to={`/courses/${course.id}/assignments/new`}>+ Створити завдання</Link>}
            <FilterInfo>
              {selectedGroupId
                ? `Показано для ${groups?.find(g => g.id === selectedGroupId)?.name}`
                : 'Показано всі завдання'}
            </FilterInfo>
          </SectionHeader>

          {assignmentsLoading ? (
            <LoadingWrapper>Завантаження завдань...</LoadingWrapper>
          ) : canManage ? (
            <AssignmentCards assignments={assignments ?? []} groups={groups} showTeacherStatus/>
          ) : (
            <AssignmentsList>
              {assignments?.map(assignment => (
                <AssignmentCard key={assignment.id}>
                  <AssignmentHeader>
                    <AssignmentTitle><Link to={`/assignments/${assignment.id}`}>{assignment.title}</Link></AssignmentTitle>
                    <DueDate>Строк: {new Date(assignment.dueDate).toLocaleDateString()}</DueDate>
                  </AssignmentHeader>
                  <AssignmentDescription>{assignment.description}</AssignmentDescription>
                  {teacher && <small>{(groups ?? []).filter(g => assignmentGroupIds(assignment).includes(g.id)).map(g => g.name).join(', ')}</small>}
                </AssignmentCard>
              ))}
            </AssignmentsList>
          )}
        </MainContent>
      </ContentGrid>
    </CourseContainer>
  );
}
