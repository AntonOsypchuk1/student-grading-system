import {Link,useParams} from 'react-router-dom';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useCoursesByStudent} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {useStudentSubmissions} from '../../../hooks/useStudentSubmissions.ts';
import {Table,Td,Th,Tr} from '../../../components/shared/Table.tsx';
import {Action,AssignmentPage,AssignmentPageHeader,ErrorText,Hint,Panel} from '../../assignments/setup/SetupStyles.ts';
import {StudentGrade,StudentStatus} from '../../assignments/student/StudentSubmissionDisplay.tsx';
import {latestByAssignment,publishedGrade} from '../../assignments/student/studentSubmissionState.ts';

export default function StudentCourseGrades(){
  const {courseId=''}=useParams();
  const {user:{data:user}}=useAuthContext();
  const studentId=user?.role.toLowerCase()==='student'?user.id:undefined;
  const courses=useCoursesByStudent(studentId);
  const {getGroupByCurrentStudentQuery:group}=useGroups({});
  const allowed=!!studentId&&courses.isSuccess&&!!courses.data?.some(c=>c.id===courseId);
  const {getAssignmentsByGroupAndCourseQuery:assignments}=useAssignments({courseId:allowed&&group.data?.id?courseId:undefined,groupId:group.data?.id});
  const submissions=useStudentSubmissions(allowed?studentId:undefined);
  if(!studentId)return <AssignmentPage>Доступно лише студентам.</AssignmentPage>;
  if(courses.isPending||group.isPending)return <AssignmentPage>Завантаження курсу…</AssignmentPage>;
  if(!allowed||group.isError||!group.data?.id)return <AssignmentPage><ErrorText>Курс недоступний.</ErrorText></AssignmentPage>;
  if(assignments.isPending||submissions.isPending)return <AssignmentPage>Завантаження оцінок…</AssignmentPage>;
  if(assignments.isError||submissions.isError)return <AssignmentPage><ErrorText>Не вдалося завантажити оцінки.</ErrorText><Action $secondary onClick={()=>{void assignments.refetch();void submissions.refetch();}}>Оновити</Action></AssignmentPage>;
  const latest=latestByAssignment(submissions.data??[]);
  const rows=(assignments.data??[]).filter(a=>a.courseId===courseId);
  const grades=rows.flatMap(a=>{const grade=publishedGrade(latest.get(a.id));return grade===null?[]:[grade];});
  return <AssignmentPage>
    <AssignmentPageHeader><div><h2>Мої оцінки</h2><Hint>{courses.data?.find(c=>c.id===courseId)?.title} · Середнє: {grades.length?(grades.reduce((a,b)=>a+b,0)/grades.length).toFixed(2):'—'}</Hint></div><Action $secondary onClick={()=>void submissions.refetch()}>Оновити</Action></AssignmentPageHeader>
    <Panel>{rows.length?<div style={{overflowX:'auto'}}><Table><thead><tr><Th>Завдання</Th><Th>Статус</Th><Th>Оцінка</Th><Th>Дії</Th></tr></thead><tbody>{rows.map(a=>{
      const submission=latest.get(a.id);
      return <Tr key={a.id}><Td><Link to={`/assignments/${a.id}`}>{a.title}</Link></Td><Td><StudentStatus submission={submission} pastDue={Date.parse(a.dueDate)<Date.now()}/></Td><Td><StudentGrade submission={submission}/></Td><Td><Link to={`/assignments/${a.id}${submission?`/submission?document=${submission.id}`:''}`}>{submission?'Переглянути':'До завдання'}</Link></Td></Tr>;
    })}</tbody></Table></div>:<Hint>Завдань не знайдено.</Hint>}
    <Hint>Показано оцінку останнього подання. Попередні оцінки доступні в історії подань.</Hint></Panel>
  </AssignmentPage>;
}
