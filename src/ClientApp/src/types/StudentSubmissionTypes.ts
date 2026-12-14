export type StudentSubmissionStatus = 'submitted' | 'processing' | 'review' | 'published' | 'unfinished' | 'unavailable';

export interface StudentSubmission {
  id: string;
  assignmentId: string;
  fileName: string;
  uploadedAt: string;
  status: StudentSubmissionStatus;
  publishedGrade: number | null;
}
export interface StudentRequirementResult {
  id: string;
  requirement: string;
  approvedPoints: number;
  maxPoints: number;
}
export interface StudentCriterionResult {
  id: string;
  title: string;
  approvedPoints: number;
  maxPoints: number;
  requirements: StudentRequirementResult[];
}
export interface StudentPublishedAssessment {
  kind: 'atomic' | 'legacy';
  approvedScore: number;
  maxScore: number;
  publishedGrade: number;
  publishedAtUtc: string | null;
  rubricVersionId: string | null;
  rubricPublishedAtUtc: string | null;
  criteria: StudentCriterionResult[];
}
export interface StudentSubmissionResult {
  submission: StudentSubmission;
  assessment: StudentPublishedAssessment | null;
}
