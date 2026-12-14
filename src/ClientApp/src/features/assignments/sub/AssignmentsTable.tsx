import {Table, Td, Th, Tr} from '../../../components/shared/Table';
import type {AssignmentDto} from '../../../types/AssignmentTypes.ts';
import type {StudentSubmission} from '../../../types/StudentSubmissionTypes.ts';
import {Link} from 'react-router-dom';
import {latestByAssignment} from '../student/studentSubmissionState.ts';
import {StudentGrade,StudentStatus} from '../student/StudentSubmissionDisplay.tsx';

interface AssignmentsTableProps {
  assignments: AssignmentDto[];
  submissions?: StudentSubmission[];
  showGrade?: boolean;
}
export function AssignmentsTable({assignments,submissions=[],showGrade=false}:AssignmentsTableProps){
  const latest=latestByAssignment(submissions);
  return <Table>
    <thead><tr><Th>Завдання</Th><Th>Строк подачі</Th><Th>Статус</Th>{showGrade&&<Th>Оцінка</Th>}<Th>Дії</Th></tr></thead>
    <tbody>{assignments.map(assignment=>{
      const submission=latest.get(assignment.id);
      return <Tr key={assignment.id}>
        <Td><Link to={`/assignments/${assignment.id}`}>{assignment.title}</Link></Td>
        <Td>{new Date(assignment.dueDate).toLocaleDateString('uk-UA')}</Td>
        <Td><StudentStatus submission={submission} pastDue={Date.parse(assignment.dueDate)<Date.now()}/></Td>
        {showGrade&&<Td><StudentGrade submission={submission}/></Td>}
        <Td><Link to={`/assignments/${assignment.id}${submission?`/submission?document=${submission.id}`:''}`}>{submission?'Переглянути подання':'Здати роботу'}</Link></Td>
      </Tr>;
    })}</tbody>
  </Table>;
}
