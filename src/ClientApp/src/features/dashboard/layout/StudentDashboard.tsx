import {useAuth} from "../../../hooks/useAuth.ts";
import {useCoursesByStudent} from "../../../hooks/useCourses.ts";
import {useState} from "react";
import {useAssignments} from "../../../hooks/useAssignments.ts";
import {useGroups} from "../../../hooks/useGroups.ts";
import {Calendar} from "../sub/Calendar.tsx";
import {useStudentSubmissions} from "../../../hooks/useStudentSubmissions.ts";
import {latestByAssignment,publishedGrade} from "../../assignments/student/studentSubmissionState.ts";
import {AssignmentsTable} from "../../assignments/sub/AssignmentsTable.tsx";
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

  const gradedAssignments = assignments?.filter(
    assignment => publishedGrade(submittedAssignmentsMap.get(assignment.id)) !== null
  ) || [];

  const upcomingDeadlines = pendingAssignments
    .filter(assignment => new Date(assignment.dueDate) > new Date())
    .sort((a, b) => new Date(a.dueDate).getTime() - new Date(b.dueDate).getTime())
    .slice(0, 5);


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
            <AssignmentsTable
              assignments={assignments || []}
              submissions={submissions.data}
              showGrade={true}
            />
          </Widget>
          <Widget>
            <WidgetTitle>Найближчі дедлайни</WidgetTitle>
            <AssignmentsList
              assignments={upcomingDeadlines}
            />
          </Widget>
        </MainPanel>
      </DashboardContent>
    </DashboardContainer>
  );
}