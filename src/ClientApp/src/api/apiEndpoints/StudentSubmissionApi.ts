import api from '../api.ts';
import type {StudentSubmission, StudentSubmissionResult} from '../../types/StudentSubmissionTypes.ts';

export const listStudentSubmissions = async (assignmentId?: string, signal?: AbortSignal) =>
  (await api.get<StudentSubmission[]>(assignmentId ? `/student/assignments/${assignmentId}/submissions` : '/student/submissions', {signal})).data;
export const getStudentSubmissionResult = async (documentId: string, signal?: AbortSignal) =>
  (await api.get<StudentSubmissionResult>(`/student/submissions/${documentId}/result`, {signal})).data;
