import axios from 'axios';
import api from '../api.ts';
import type {AtomicApprovedGrade, AtomicBatchReceipt, AtomicBatchSummary, AtomicEvaluationJob, StartAtomicBatch} from '../../types/AtomicEvaluationTypes.ts';
import type {AtomicEvaluationResult, AtomicPublishedReview, FinalizeAtomicReviewCommand} from "../../types/AtomicReviewTypes.ts";

const base = '/atomic-evaluations';

// A 404 on the document status route also covers inaccessible jobs. Only the
// owned-assignment workspace consumes this as "no visible job". Admission rechecks access.
export async function getDocumentEvaluation(documentId: string, signal?: AbortSignal): Promise<AtomicEvaluationJob | null> {
  try {
    return (await api.get<AtomicEvaluationJob>(`${base}/documents/${documentId}`, {signal})).data;
  } catch (error) {
    if (axios.isAxiosError(error) && error.response?.status === 404) return null;
    throw error;
  }
}
export const getApprovedGrade = async (jobId: string, signal?: AbortSignal) =>
  (await api.get<AtomicApprovedGrade>(`${base}/${jobId}/review`, {signal})).data;
export const startAtomicBatch = async (command: StartAtomicBatch) =>
  (await api.post<AtomicBatchReceipt>(`${base}/batches`, command)).data;
export const getAtomicBatch = async (batchId: string, signal?: AbortSignal) =>
  (await api.get<AtomicBatchReceipt>(`${base}/batches/${batchId}`, {signal})).data;
export const listAtomicBatches = async (assignmentId: string, signal?: AbortSignal) =>
  (await api.get<AtomicBatchSummary[]>(`${base}/batches`, {params: {assignmentId}, signal})).data;
export const cancelAtomicBatch = async (batchId: string) =>
  (await api.post<AtomicBatchReceipt>(`${base}/batches/${batchId}/cancel`)).data;
export const cancelAtomicJob = async (jobId: string) =>
  (await api.post<AtomicEvaluationJob>(`${base}/${jobId}/cancel`)).data;

// Review uses persisted projections only; it never invokes SemanticAnalysis directly.
export const getAtomicResult = async (jobId: string, signal?: AbortSignal) =>
  (await api.get<AtomicEvaluationResult>(`${base}/${jobId}/result`, {signal})).data;
export const getAtomicReview = async (jobId: string, signal?: AbortSignal) =>
  (await api.get<AtomicPublishedReview>(`${base}/${jobId}/review`, {signal})).data;
export const finalizeAtomicReview = async (jobId: string, command: FinalizeAtomicReviewCommand) =>
  (await api.post<AtomicPublishedReview>(`${base}/${jobId}/finalize`, command)).data;
export const startAtomicEvaluation = async (documentId: string, rubricVersionId: string) =>
  (await api.post<AtomicEvaluationJob>(`${base}/documents/${documentId}`, {rubricVersionId})).data;
export const rerunAtomicEvaluation = async (jobId: string) =>
  (await api.post<AtomicEvaluationJob>(`${base}/${jobId}/rerun`)).data;
