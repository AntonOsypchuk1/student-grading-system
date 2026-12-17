import {useQuery} from "@tanstack/react-query";
import * as gradingApi from "../api/apiEndpoints/GradingAndAnalysisApi";

interface UseGradingProps {
  assignmentId?: string;
  courseId?: string;
  groupId?: string;
}

export const useGrading = (props: UseGradingProps) => {
  const getGradingResultsByAssignmentQuery = useQuery({
    queryKey: ["assignmentGrades", props.assignmentId],
    queryFn: async () => {
      if (!props?.assignmentId) {
        throw new Error("Assignment ID is required.");
      }
      return await gradingApi.getGradingResultsByAssignment(props.assignmentId!)
    },
    enabled: !!props?.assignmentId
  });

  const getCourseGradebookQuery = useQuery({
    queryKey: ["grades", props.courseId, props.groupId],
    queryFn: async () => {
      if (!props.courseId) throw new Error("Course ID is required.");
      return gradingApi.getCourseGradebook(props.courseId, props.groupId);
    },
    enabled: !!props.courseId,
  });

  return {
    getCourseGradebookQuery,
    getGradingResultsByAssignmentQuery,
  };
};
