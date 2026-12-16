import {Link,useParams,useSearchParams} from 'react-router-dom';
import styled from 'styled-components';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useStudentSubmissions,useStudentSubmissionResult} from '../../../hooks/useStudentSubmissions.ts';
import {Table,Td,Th,Tr} from '../../../components/shared/Table.tsx';
import {Action,AssignmentPage,AssignmentPageHeader,ErrorText,Hint,Panel} from '../setup/SetupStyles.ts';
import {PdfPreview} from '../sub/PdfPreview.tsx';
import {formatSubmissionDate,StudentAssessment,StudentGrade,StudentStatus} from '../student/StudentSubmissionDisplay.tsx';
import {canOpenSubmission,publishedAssessment,resultMatches,selectedSubmission,sortSubmissions} from '../student/studentSubmissionState.ts';
import type {StudentSubmission} from '../../../types/StudentSubmissionTypes.ts';

const TableScroll = styled.div`
  min-width: 0;
  overflow-x: auto;
`;

const SubmissionTable = styled(Table)`
  min-width: 38rem;

  th, td {
    padding: .75rem;
    vertical-align: middle;
  }

  td:first-child {
    min-width: 9rem;
    overflow-wrap: anywhere;
  }

  td:nth-child(3) {
    min-width: 10rem;
  }

  td:nth-child(2), td:nth-child(4), th:last-child, td:last-child {
    white-space: nowrap;
  }

  th:last-child, td:last-child {
    text-align: right;
  }
`;

const SelectedRow = styled(Tr)<{$selected: boolean}>`
  background: ${p => p.$selected ? p.theme.colors.gray[100] : p.theme.colors.white};
`;
const Split=styled.div`
  display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:1rem;align-items:start;
  @media(max-width:1000px){grid-template-columns:minmax(0,1fr);}
`;
const Preview=styled(Panel)`min-width:0;position:sticky;top:0;@media(max-width:1000px){position:static;}`;

export default function AssignmentAnalysis(){
  const {assignmentId=''}=useParams();
  const {user:{data:user}}=useAuthContext();
  if(user?.role.toLowerCase()!=='student')return <AssignmentPage>Доступно лише студентам.</AssignmentPage>;
  return <StudentWorkspace key={`${user.id}:${assignmentId}`} studentId={user.id} assignmentId={assignmentId}/>;
}
function StudentWorkspace({studentId,assignmentId}:{studentId:string;assignmentId:string}){
  const [params,setParams]=useSearchParams();
  const submissions=useStudentSubmissions(studentId,assignmentId);
  // Fetch assignment details only after server confirms access to its own-submission collection.
  const {getAssignmentByIdQuery:assignment}=useAssignments({assignmentId:submissions.isSuccess?assignmentId:undefined});
  const sorted=sortSubmissions(submissions.data??[]);
  const requested=params.get('document');
  const selected=selectedSubmission(sorted,requested);
  const superseded = !selected && sorted.some(submission => submission.id === requested);
  const choose=(id:string)=>setParams({document:id});
  const refresh=()=>void submissions.refetch();
  return <AssignmentPage>
    <AssignmentPageHeader><div><h2>Мої подання</h2><Hint>{assignment.data?.title??'Завдання'}</Hint></div>
      {submissions.isSuccess&&<Action as={Link} $secondary to={`/assignments/${assignmentId}`}>До завдання</Action>}
    </AssignmentPageHeader>
    {submissions.isPending?<Panel><Hint>Завантаження подань…</Hint></Panel>:
      submissions.isError?<Panel><ErrorText>Подання недоступні або не вдалося перевірити доступ.</ErrorText><Action $secondary onClick={refresh}>Оновити</Action></Panel>:
      !sorted.length?<Panel><h3>Ви ще не подали роботу</h3><Hint>Завантажте PDF на сторінці завдання. Оцінювання запускає викладач.</Hint><Action as={Link} to={`/assignments/${assignmentId}`}>До завдання</Action></Panel>:<>
        <Panel>
          <Hint>Подань: {sorted.length}</Hint>
          <TableScroll tabIndex={0} role="region" aria-label="Історія подань"><SubmissionTable><thead><tr><Th>Документ</Th><Th>Дата</Th><Th>Статус</Th><Th>Оцінка</Th><Th>Дії</Th></tr></thead><tbody>
          {sorted.map((submission, index) => {
            const available = canOpenSubmission(submission, sorted[0].id);
            const active = submission.id === selected?.id;
            return (
              <SelectedRow key={submission.id} $selected={active}>
                <Td>{submission.fileName}{index === 0 && <Hint>Останнє подання</Hint>}</Td>
                <Td>{formatSubmissionDate(submission.uploadedAt)}</Td>
                <Td>
                  {available ? <StudentStatus submission={submission}/> : (
                    <><strong>Замінено</strong><Hint>Є новіше подання. Це залишилося без оцінки.</Hint></>
                  )}
                </Td>
                <Td><StudentGrade submission={submission}/></Td>
                <Td>
                  <Action $secondary disabled={!available || active} onClick={() => choose(submission.id)}>
                    {active ? 'Вибрано' : available ? 'Переглянути' : 'Недоступно'}
                  </Action>
                </Td>
              </SelectedRow>
            );
          })}</tbody></SubmissionTable></TableScroll>
        </Panel>
        {selected?<SelectedSubmission key={selected.id} studentId={studentId} submission={selected} onRefresh={refresh}/>:<Panel><ErrorText>{superseded ? 'Є новіше подання. Це залишилося без оцінки.' : 'Вибране подання недоступне.'}</ErrorText><Action $secondary onClick={()=>choose(sorted[0].id)}>Останнє подання</Action></Panel>}
      </>}
  </AssignmentPage>;
}
function SelectedSubmission({studentId,submission,onRefresh}:{studentId:string;submission:StudentSubmission;onRefresh:()=>void}){
  const result=useStudentSubmissionResult(studentId,submission.assignmentId,submission.id,submission.status);
  const assessment=publishedAssessment(result.data,submission);
  const matches=resultMatches(result.data,submission);
  return <Split>
    <Preview><strong>{submission.fileName}</strong><PdfPreview documentId={submission.id} page={1}/></Preview>
    {result.isPending?<Panel><Hint>Завантаження результату…</Hint></Panel>:
      result.isError||!matches||result.data?.submission.status==='unavailable'?<Panel><ErrorText>Результат недоступний.</ErrorText><Action $secondary onClick={()=>{onRefresh();void result.refetch();}}>Оновити</Action></Panel>:
      assessment?<StudentAssessment assessment={assessment}/>:
      submission.status==='published'?<Panel><ErrorText>Не вдалося підтвердити затверджену оцінку.</ErrorText><Action $secondary onClick={()=>{onRefresh();void result.refetch();}}>Оновити</Action></Panel>:
      <Panel><h3>Результат оцінювання</h3><StudentStatus submission={submission}/><Hint>{submission.status==='submitted'?'Роботу подано. Очікуйте запуску оцінювання викладачем.':
        submission.status==='processing'?'Робота обробляється. Оцінка з’явиться після перевірки викладачем.':
        submission.status==='review'?'Результат очікує перевірки викладачем.':
        submission.status==='unfinished'?'Оцінювання не завершено. Зверніться до викладача.':'Оцінка поки недоступна.'}</Hint>
        <Action $secondary onClick={()=>{onRefresh();void result.refetch();}}>Оновити стан</Action></Panel>}
  </Split>;
}
