import type {AtomicBatchReceipt, AtomicEvaluationJob, AtomicJobStatus, StartAtomicBatch} from '../../../types/AtomicEvaluationTypes.ts';
import type {DocumentDto} from '../../../types/DocumentTypes.ts';
import type {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {sortSubmissions} from '../student/studentSubmissionState.ts';

export const maxBatchSize = 50;
export const isActiveJob = (status?: AtomicJobStatus) =>
  status === 'Queued' || status === 'Running' || status === 'CancellationRequested';
export const canCancelJob = (status?: AtomicJobStatus) => status === 'Queued' || status === 'Running';
export const jobStatuses: Record<AtomicJobStatus, string> = {
  Queued: 'У черзі', Running: 'Оцінювання', CancellationRequested: 'Скасування…',
  ReviewRequired: 'Потребує перевірки', Finalized: 'Оцінку виставлено',
  NoScore: 'Без оцінки', Failed: 'Помилка', Cancelled: 'Скасовано', Interrupted: 'Перервано',
};
export type RowStatus = AtomicJobStatus | 'None' | 'Missing' | 'Unknown' | 'Legacy';
export const statusLabels: Record<RowStatus, string> = {
  ...jobStatuses, None: 'Не оцінено', Missing: 'Без подання', Unknown: 'Статус недоступний', Legacy: 'Попереднє оцінювання',
};
export const admissionLabels = {Accepted: 'Прийнято', Existing: 'Існуюче оцінювання', Conflict: 'Конфлікт', NotFound: 'Недоступне подання', Full: 'Черга заповнена'} as const;
export interface SubmissionRow {
  key: string;
  studentId?: string;
  name: string;
  groupId?: string;
  groupName: string;
  document?: DocumentDto;
  identifiable: boolean;
}

export function buildSubmissionRows(groups: StudentsGroupDto[], documents: DocumentDto[]): SubmissionRow[] {
  const rows: SubmissionRow[] = [];
  const seenStudents = new Set<string>();
  const latestByUser = new Map<string, DocumentDto>();
  for (const document of sortSubmissions(documents)) {
    if (!latestByUser.has(document.userId)) latestByUser.set(document.userId, document);
  }
  for (const group of groups) {
    for (const student of group.students ?? []) {
      if (seenStudents.has(student.id)) continue;
      seenStudents.add(student.id);
      const userId = student.userId;
      const common = {studentId: student.id, name: student.fullName, groupId: group.id, groupName: group.name, identifiable: !!userId};
      const document = userId ? latestByUser.get(userId) : undefined;
      if (document) latestByUser.delete(document.userId);
      rows.push({...common, key: document?.id ?? `student:${student.id}`, document});
    }
  }
  // Former group members / inconsistent roster: retain the visible document but block admission.
  for (const document of latestByUser.values()) {
    rows.push({key: document.id, document, name: 'Студент поза поточним списком', groupName: '—', identifiable: false});
  }
  return rows.sort((a,b) => a.name.localeCompare(b.name, 'uk') ||
    (b.document?.uploadedAt ?? '').localeCompare(a.document?.uploadedAt ?? '') || a.key.localeCompare(b.key));
}

export function rowStatus(row: SubmissionRow, job: AtomicEvaluationJob | null | undefined, statusFailed: boolean): RowStatus {
  if (!row.document) return row.identifiable ? 'Missing' : 'Unknown';
  if (statusFailed || job === undefined) return 'Unknown';
  if (job) return job.status in jobStatuses ? job.status : 'Unknown';
  if (row.document.grade != null || row.document.isFinalized === true) return 'Legacy';
  return row.identifiable ? 'None' : 'Unknown';
}

export function isEligible(row: SubmissionRow, status: RowStatus, hasRubric: boolean, admission?: string): boolean {
  return !!row.document && row.identifiable && hasRubric && status === 'None' && (!admission || admission === 'Full');
}
export function matchesStatus(status: RowStatus, filter: string): boolean {
  return filter === 'all' || status === filter || (filter === 'active' && isActiveJob(status as AtomicJobStatus)) ||
    (filter === 'unsuccessful' && ['NoScore','Failed','Cancelled','Interrupted'].includes(status));
}
export function selectedDocumentIds(selected: ReadonlySet<string>, eligibleIds: string[]): string[] {
  return eligibleIds.filter(id => selected.has(id)).slice(0, maxBatchSize);
}
export function addVisibleSelection(selected: ReadonlySet<string>, visibleIds: string[], checked: boolean): Set<string> {
  const result = new Set(selected);
  for (const id of visibleIds) {
    if (!checked) result.delete(id);
    else if (result.size < maxBatchSize) result.add(id);
  }
  return result;
}
export function isOutdated(job: AtomicEvaluationJob | null | undefined, latestId?: string): boolean {
  return !!job && !!latestId && job.rubricVersionId !== latestId;
}
export function publishedLegacyGrade(row: SubmissionRow, job: AtomicEvaluationJob | null | undefined): number | null {
  const document = row.document;
  return job === null && document?.isFinalized === true && typeof document.grade === 'number' && Number.isFinite(document.grade) ? document.grade : null;
}
export const completedJobs = (receipt: AtomicBatchReceipt) => receipt.reviewRequired + receipt.finalized + receipt.unsuccessful;
export const canCancelBatch = (receipt: AtomicBatchReceipt) => receipt.entries.some(e => e.admission === 'Accepted' && canCancelJob(e.job?.status));

export interface SavedLaunch { command: StartAtomicBatch; confirmed: boolean }
const uuid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value);
export function isSavedLaunch(value: unknown, assignmentId: string): value is SavedLaunch {
  if (!value || typeof value !== 'object') return false;
  const candidate = value as Partial<SavedLaunch>;
  const command = candidate.command;
  return typeof candidate.confirmed === 'boolean' && !!command && uuid(command.batchId) && command.assignmentId === assignmentId && uuid(command.rubricVersionId) &&
    Array.isArray(command.documentIds) && command.documentIds.length >= 1 && command.documentIds.length <= maxBatchSize && command.documentIds.every(uuid) &&
    new Set(command.documentIds.map(id => id.toLowerCase())).size === command.documentIds.length;
}
export const launchStorageKey = (teacherId: string, assignmentId: string) => `sgs:evaluation-launch:v1:${teacherId}:${assignmentId}`;
