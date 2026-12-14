export type AtomicJobStatus = 'Queued' | 'Running' | 'CancellationRequested' | 'ReviewRequired' |
  'NoScore' | 'Failed' | 'Cancelled' | 'Interrupted' | 'Finalized';

export interface AtomicEvaluationJob {
  id: string;
  documentId: string;
  assignmentId: string;
  rubricVersionId: string;
  status: AtomicJobStatus;
  model: string;
  provider: string;
  maxTokens: number;
  reviewBudget: number;
  createdAtUtc: string;
  startedAtUtc: string | null;
  finishedAtUtc: string | null;
  extractionSnapshotId: string | null;
  failureCode: string | null;
}

export interface StartAtomicBatch {
  batchId: string;
  assignmentId: string;
  rubricVersionId: string;
  documentIds: string[];
}

export type BatchAdmission = 'Accepted' | 'Existing' | 'Conflict' | 'NotFound' | 'Full';
export interface AtomicBatchEntry {
  documentId: string;
  admission: BatchAdmission;
  job: AtomicEvaluationJob | null;
}
export interface AtomicBatchReceipt {
  id: string;
  assignmentId: string;
  rubricVersionId: string;
  createdAtUtc: string;
  accepted: number;
  existing: number;
  rejected: number;
  active: number;
  reviewRequired: number;
  finalized: number;
  unsuccessful: number;
  missingJobs: number;
  maximumNewModelRequests: number;
  entries: AtomicBatchEntry[];
}
export interface AtomicBatchSummary {
  id: string;
  rubricVersionId: string;
  createdAtUtc: string;
}
// Only the fields required for the grade column are consumed; review editing is Story 3.
export interface AtomicApprovedGrade {
  jobId: string;
  approvedScore: number;
  maxScore: number;
  publishedGrade: number;
}
