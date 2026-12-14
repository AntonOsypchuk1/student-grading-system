import {useQuery} from '@tanstack/react-query';
import {getStudentSubmissionResult, listStudentSubmissions} from '../api/apiEndpoints/StudentSubmissionApi.ts';
import {isProcessing} from '../features/assignments/student/studentSubmissionState.ts';

export const studentSubmissionKey = (studentId?: string) => ['studentSubmissions', studentId] as const;

export function useStudentSubmissions(studentId?: string, assignmentId?: string) {
  return useQuery({
    queryKey: [...studentSubmissionKey(studentId), 'list', assignmentId ?? 'all'],
    queryFn: ({signal}) => listStudentSubmissions(assignmentId, signal),
    enabled: !!studentId,
    retry: false,
    refetchInterval: query => query.state.data?.some(isProcessing) ? 3000 : false,
    refetchIntervalInBackground: false,
    refetchOnWindowFocus: true,
  });
}

export function useStudentSubmissionResult(studentId?: string, assignmentId?: string, documentId?: string,
                                           status?: string) {
  // A transition to published creates a fresh result query, never reusing the pending payload.
  return useQuery({
    queryKey: [...studentSubmissionKey(studentId), 'result', assignmentId, documentId, status],
    queryFn: ({signal}) => getStudentSubmissionResult(documentId!, signal),
    enabled: !!studentId && !!assignmentId && !!documentId,
    retry: false,
    refetchInterval: query => query.state.data?.submission.status === 'processing' ? 3000 : false,
    refetchIntervalInBackground: false,
    refetchOnWindowFocus: true,
  });
}
