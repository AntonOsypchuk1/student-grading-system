import {Link} from 'react-router-dom';
import {useStudentSubmissions} from '../../../hooks/useStudentSubmissions.ts';
import {Action, ErrorText, Hint, Panel, Row} from '../setup/SetupStyles.ts';
import AssignmentSubmission from '../sub/AssignmentSubmission.tsx';
import {formatSubmissionDate,StudentGrade,StudentStatus} from './StudentSubmissionDisplay.tsx';
import {latestPublishedByAssignment,sortSubmissions} from './studentSubmissionState.ts';

export default function StudentAssignmentSubmission({assignmentId,userId}:{assignmentId:string;userId?:string}) {
  const submissions=useStudentSubmissions(userId,assignmentId);
  const latest=sortSubmissions(submissions.data??[])[0];
  const graded=latestPublishedByAssignment(submissions.data??[]).get(assignmentId);
  return <>
    <Panel>
      <Row style={{justifyContent:'space-between'}}><h3>Мої подання</h3><Action as={Link} $secondary to={`/assignments/${assignmentId}/submission`}>Переглянути подання</Action></Row>
      {submissions.isPending?<Hint>Завантаження…</Hint>:submissions.isError?<ErrorText>Не вдалося завантажити подання.</ErrorText>:
        latest?<><strong>{latest.fileName}</strong><Hint>{formatSubmissionDate(latest.uploadedAt)} · Подань: {submissions.data?.length}</Hint><Row><StudentStatus submission={latest}/><StudentGrade submission={graded}/></Row></>:<Hint>Ви ще не подавали роботу.</Hint>}
    </Panel>
    {!submissions.isPending&&!submissions.isError&&<AssignmentSubmission assignmentId={assignmentId} userId={userId}/>}
  </>;
}
