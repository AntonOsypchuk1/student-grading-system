import {queryOptions, useQueries, useQuery, useQueryClient} from '@tanstack/react-query';
import {getApprovedGrade, getAtomicBatch, getDocumentEvaluation, listAtomicBatches} from '../api/apiEndpoints/AtomicEvaluationApi.ts';
import type {AtomicBatchReceipt, AtomicEvaluationJob} from '../types/AtomicEvaluationTypes.ts';
import {isActiveJob} from '../features/assignments/evaluation/evaluationState.ts';

export function useAtomicEvaluation(teacherId: string, assignmentId: string, documentIds: string[], localBatchId?: string, busy = false) {
  const cache = useQueryClient();
  const scope = ['atomicEvaluationJobs', teacherId, assignmentId] as const;
  const jobKey = (documentId: string) => [...scope, documentId];
  const receiptKey = (batchId?: string) => ['atomicEvaluationBatch', teacherId, assignmentId, batchId] as const;
  const historyKey = ['atomicEvaluationBatchList', teacherId, assignmentId] as const;
  const jobs = useQueries({queries: documentIds.map(documentId => queryOptions({
    queryKey: jobKey(documentId), queryFn: ({signal}) => getDocumentEvaluation(documentId, signal),
    retry: false, staleTime: 0,
    refetchInterval: query => isActiveJob(query.state.data?.status) ? 3000 : false,
    refetchIntervalInBackground: false,
  }))});
  const reviews = useQueries({queries: jobs.map((job, index) => queryOptions({
    queryKey: ['atomicApprovedGrade', teacherId, assignmentId, documentIds[index], job.data?.id],
    queryFn: ({signal}) => getApprovedGrade(job.data!.id, signal),
    enabled: !job.isError && job.data?.status === 'Finalized', retry: false,
  }))});
  // Read the most recent durable receipt only when the browser has no saved launch; no history UI.
  const history = useQuery({queryKey: historyKey, queryFn: ({signal}) => listAtomicBatches(assignmentId, signal),
    enabled: !localBatchId, retry: false});
  const batchId = localBatchId ?? history.data?.[0]?.id;
  const receipt = useQuery({queryKey: receiptKey(batchId), queryFn: ({signal}) => getAtomicBatch(batchId!, signal),
    enabled: !!batchId && !busy, retry: false,
    refetchInterval: query => query.state.data && query.state.data.active > 0 ? 3000 : false,
    refetchIntervalInBackground: false});

  async function acceptReceipt(value: AtomicBatchReceipt) {
    await cache.cancelQueries({queryKey: receiptKey(value.id), exact: true});
    cache.setQueryData(receiptKey(value.id), value);
    // Avoid a stale pre-admission "no job" response overwriting an accepted job.
    await cache.cancelQueries({queryKey: scope});
    for (const entry of value.entries) if (entry.job) cache.setQueryData(jobKey(entry.documentId), entry.job);
    await Promise.all([cache.invalidateQueries({queryKey: scope}), cache.invalidateQueries({queryKey: historyKey})]);
  }
  async function acceptJob(value: AtomicEvaluationJob) {
    await cache.cancelQueries({queryKey: jobKey(value.documentId), exact: true});
    cache.setQueryData(jobKey(value.documentId), value);
    await Promise.all([cache.invalidateQueries({queryKey: jobKey(value.documentId), exact: true}),
      cache.invalidateQueries({queryKey: ['atomicEvaluationBatch', teacherId, assignmentId]})]);
  }
  async function refresh() {
    await Promise.all([cache.invalidateQueries({queryKey: scope}),
      cache.invalidateQueries({queryKey: ['atomicApprovedGrade', teacherId, assignmentId]}),
      cache.invalidateQueries({queryKey: ['atomicEvaluationBatch', teacherId, assignmentId]}),
      cache.invalidateQueries({queryKey: historyKey}),
      cache.invalidateQueries({queryKey: ['documentsByAssignment', assignmentId]}),
      cache.invalidateQueries({queryKey: ['atomicRubrics', assignmentId]})]);
  }
  return {jobs, reviews, receipt, history, batchId, acceptReceipt, acceptJob, refresh};
}
