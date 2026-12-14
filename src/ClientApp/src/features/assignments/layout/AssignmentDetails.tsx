import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import AssignmentDescription from "../sub/AssignmentDescription.tsx";
import StudentAssignmentSubmission from "../student/StudentAssignmentSubmission.tsx";
import {useAssignments} from "../../../hooks/useAssignments.ts";
import {ErrorMessage, LoadingSpinner} from '../../../components/shared/StyledComponents.ts';
import {Link, useParams} from "react-router-dom";
import {AtomicRubricStatus} from "../setup/AtomicRubricStatus.tsx";
import {AssignmentPage, AssignmentPageHeader, Action} from "../setup/SetupStyles.ts";

const AssignmentDetails = () => {
  const {assignmentId} = useParams<{ assignmentId: string }>();
  const {user} = useAuthContext();
  const isStudent = user.data?.role.toLowerCase() === 'student';
  const {getAssignmentByIdQuery} = useAssignments({assignmentId});
  const {data: assignment, isLoading, isError} = getAssignmentByIdQuery;

  if (isLoading) {
    return (
      <AssignmentPage>
        <LoadingSpinner/>
      </AssignmentPage>
    );
  }

  if (isError || !assignment) {
    return (
      <AssignmentPage>
        <ErrorMessage>Помилка завантаження завдання</ErrorMessage>
      </AssignmentPage>
    );
  }

  return (
    <AssignmentPage>
      <AssignmentPageHeader>
        <h2>{assignment.title}</h2>
        {!isStudent && (
          <Action as={Link} to={`/assignments/${assignment.id}/update`}>
            Редагувати завдання
          </Action>
        )}
      </AssignmentPageHeader>
      <AssignmentDescription assignment={assignment}/>
      {!isStudent && <AtomicRubricStatus assignmentId={assignment.id}/>}
      {isStudent && (
        <StudentAssignmentSubmission
          assignmentId={assignment.id}
          userId={user.data?.id}
        />
      )}
    </AssignmentPage>
  );
};

export default AssignmentDetails;
