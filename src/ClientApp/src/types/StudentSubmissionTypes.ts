export type StudentSubmissionStatus = 'submitted' | 'processing' | 'review' | 'published' | 'unfinished' | 'unavailable';

export interface StudentSubmission {
  id: string;
  assignmentId: string;
  fileName: string;
  uploadedAt: string;
  status: StudentSubmissionStatus;
  publishedGrade: number | null;
  publishedAtUtc?: string | null;
}
export interface StudentRequirementResult {
  id: string;
  requirement: string;
  approvedPoints: number;
  maxPoints: number;
  teacherComment?: string | null;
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
  teacherComment?: string | null;
}
export interface StudentSubmissionResult {
  submission: StudentSubmission;
  assessment: StudentPublishedAssessment | null;
}
