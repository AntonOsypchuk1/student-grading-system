import api from "../api.ts";
import {CourseGradingDto, GradingResultDto} from "../../types/AnalysisTypes.ts";

export const getGradingResultsByAssignment = async (assignmentId: string): Promise<GradingResultDto[]> => {
  const response = await api.get<GradingResultDto[]>(`/grading/assignments/${assignmentId}`);
  return response.data;
};

export const getCourseGradebook = async (courseId: string, groupId?: string): Promise<CourseGradingDto> => {
  const response = await api.get<CourseGradingDto>(`/grading/course/${courseId}`, {params: {groupId}});
  return response.data;
};
