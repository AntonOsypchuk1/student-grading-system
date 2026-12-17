export interface CourseGradingDto {
  courseId: string;
  courseName: string;
  groupId: string;
  groupName: string;
  students?: {id: string; fullName: string}[];
  assignmentResults: AssignmentResultsDto[];
}

export interface AssignmentResultsDto {
  id: string;
  title: string;
  results: GradingResultDto[];
}

export interface GradingResultDto {
  id: string;
  assignmentId: string;
  studentId: string;
  documentId: string;
  studentName: string;
  generatedGrade?: number | null;
  editedGrade?: number | null;
  isFinalized?: boolean;
  submissionDate?: Date;
}
