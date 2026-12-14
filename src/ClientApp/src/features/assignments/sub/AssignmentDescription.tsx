import {AssignmentDto} from "../../../types/AssignmentTypes.ts";
import {MarkdownPreview} from "../../../components/shared/MarkdownPreview.tsx";
import {Panel} from "../setup/SetupStyles.ts";

interface AssignmentDescriptionProps {
  assignment: AssignmentDto;
}

const AssignmentDescription = ({assignment}: AssignmentDescriptionProps) => {
  return (
    <Panel>
      <MarkdownPreview text={assignment.description}/>
      <div>
        <p><strong>Крайня дата:</strong> {new Date(assignment.dueDate).toLocaleDateString()}</p>
        {assignment.maxAttempts && <p><strong>Макс. спроб:</strong> {assignment.maxAttempts}</p>}
      </div>
    </Panel>
  );
};

export default AssignmentDescription;
