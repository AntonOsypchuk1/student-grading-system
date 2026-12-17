import {useAuth} from "../../../hooks/useAuth.ts";
import {useCoursesByStudent} from "../../../hooks/useCourses.ts";
import {useState} from "react";
import {useAssignments} from "../../../hooks/useAssignments.ts";
import {useGroups} from "../../../hooks/useGroups.ts";
import {Calendar} from "../sub/Calendar.tsx";
import {useStudentSubmissions} from "../../../hooks/useStudentSubmissions.ts";
import {latestByAssignment,latestPublishedByAssignment} from "../../assignments/student/studentSubmissionState.ts";
import {AssignmentsList} from "../../assignments/sub/AssignmentsList.tsx";
import {
  DashboardContainer,
  DashboardContent,
  DashboardHeader,
  LeftPanel,
  MainPanel,
  StatItem,
  StatLabel,
  StatNumber,
  Stats,
  Title,
  Widget,
  WidgetTitle
} from "../styles.tsx";

export default function StudentDashboard() {
  const {user} = useAuth();
  const {data: courses, isLoading: coursesLoading} = useCoursesByStudent(user?.id);
  const {getGroupByCurrentStudentQuery} = useGroups({});
  const {getAssignmentsByGroupQuery} = useAssignments({groupId: getGroupByCurrentStudentQuery.data?.id});
  const {data: assignments, isLoading: assignmentsLoading} = getAssignmentsByGroupQuery;

  const submissions = useStudentSubmissions(user?.id);
  const [selectedDate, setSelectedDate] = useState(new Date());

  if (coursesLoading || assignmentsLoading || getGroupByCurrentStudentQuery.isLoading || submissions.isPending)
    return <div>Завантаження...</div>;
  if (submissions.isError || getGroupByCurrentStudentQuery.isError || getAssignmentsByGroupQuery.isError)
    return <div role="alert">Не вдалося завантажити стан завдань. <button onClick={()=>{void submissions.refetch();void getGroupByCurrentStudentQuery.refetch();void getAssignmentsByGroupQuery.refetch();}}>Оновити</button></div>;

  const submittedAssignmentsMap = latestByAssignment(submissions.data ?? []);
  const pendingAssignments = assignments?.filter(
    assignment => !submittedAssignmentsMap.has(assignment.id)
  ) || [];

  const published = latestPublishedByAssignment(submissions.data ?? []);
  const gradedAssignments = assignments?.filter(
    assignment => published.has(assignment.id)
  ) || [];

  const now = Date.now();
  const upcomingDeadlineIds = new Set(pendingAssignments
    .filter(assignment => Date.parse(assignment.dueDate) > now)
    .sort((a, b) => Date.parse(a.dueDate) - Date.parse(b.dueDate))
    .slice(0, 5)
    .map(assignment => assignment.id));
  const student = {
    latest: submittedAssignmentsMap,
    published,
    courseTitles: new Map(courses?.map(course => [course.id, course.title])),
    upcomingDeadlineIds,
  };

  return (
    <DashboardContainer>
      <DashboardHeader>
        <Title>Інформаційна панель</Title>
        <Stats>
          <StatItem>
            <StatNumber>{courses?.length || 0}</StatNumber>
            <StatLabel>Курси</StatLabel>
          </StatItem>
          <StatItem>
            <StatNumber>{pendingAssignments.length}</StatNumber>
            <StatLabel>Не подано</StatLabel>
          </StatItem>
          <StatItem>
            <StatNumber>{gradedAssignments.length}</StatNumber>
            <StatLabel>Оцінено</StatLabel>
          </StatItem>
        </Stats>
      </DashboardHeader>

      <DashboardContent>
        <LeftPanel>
          <Widget>
            <WidgetTitle>Календар</WidgetTitle>
            <Calendar
              assignments={assignments || []}
              selectedDate={selectedDate}
              onDateSelect={setSelectedDate}
            />
          </Widget>
        </LeftPanel>

        <MainPanel>
          <Widget>
            <WidgetTitle>Всі завдання</WidgetTitle>
            <AssignmentsList assignments={assignments || []} student={student}/>
          </Widget>
        </MainPanel>
      </DashboardContent>
    </DashboardContainer>
  );
}