import type {StudentSubmission, StudentSubmissionResult, StudentSubmissionStatus} from '../../../types/StudentSubmissionTypes.ts';

export const studentStatusLabels: Record<StudentSubmissionStatus, string> = {
  submitted: 'Подано', processing: 'Оцінювання', review: 'Перевірка викладачем',
  published: 'Оцінку виставлено', unfinished: 'Оцінювання не завершено', unavailable: 'Результат недоступний',
};
export const isProcessing = (submission: StudentSubmission) => submission.status === 'processing';
export const publishedGrade = (submission?: StudentSubmission): number | null =>
  submission?.status === 'published' && typeof submission.publishedGrade === 'number' &&
  Number.isFinite(submission.publishedGrade) && submission.publishedGrade >= 0 && submission.publishedGrade <= 100
    ? submission.publishedGrade : null;

export function sortSubmissions(submissions: readonly StudentSubmission[]): StudentSubmission[] {
  return [...submissions].sort((a,b) => Date.parse(b.uploadedAt)-Date.parse(a.uploadedAt) || a.id.localeCompare(b.id));
}
export function latestByAssignment(submissions: readonly StudentSubmission[]): Map<string, StudentSubmission> {
  const result = new Map<string, StudentSubmission>();
  for (const submission of sortSubmissions(submissions)) {
    if (!result.has(submission.assignmentId)) result.set(submission.assignmentId, submission);
  }
  return result;
}
export function selectedSubmission(submissions: readonly StudentSubmission[], requestedId: string | null): StudentSubmission | undefined {
  return requestedId === null ? sortSubmissions(submissions)[0] : submissions.find(s => s.id === requestedId);
}
export function resultMatches(result: StudentSubmissionResult | undefined, selected: StudentSubmission): boolean {
  return !!result && result.submission.id === selected.id && result.submission.assignmentId === selected.assignmentId;
}
export function publishedAssessment(result: StudentSubmissionResult | undefined, selected: StudentSubmission) {
  if (!resultMatches(result, selected) || !result || selected.status !== 'published' || result.submission.status !== 'published') return null;
  const grade = publishedGrade(selected), actual = publishedGrade(result.submission), assessment = result.assessment;
  return grade !== null && grade === actual && assessment && assessment.publishedGrade === grade &&
    Number.isFinite(assessment.approvedScore) && Number.isFinite(assessment.maxScore) && assessment.maxScore > 0 &&
    assessment.approvedScore >= 0 && assessment.approvedScore <= assessment.maxScore ? assessment : null;
}
