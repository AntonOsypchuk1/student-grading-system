export interface CreateAssignmentCommand {
  groupId?: string;
  groupIds?: string[];
  courseId: string;
  title: string;
  description: string;
  maxAttempts: number;
  dueDate: string;
}

export interface AssignmentDto {
  id: string;
  title: string;
  description: string;
  maxAttempts: number;
  dueDate: string;
  groupId: string | null;
  groupIds?: string[];
  courseId: string;
}

export interface UpdateAssignmentCommand {
  id: string;
  groupId?: string;
  groupIds?: string[];
  title: string;
  description: string;
  maxAttempts: number;
  dueDate: string;
}

export const assignmentGroupIds = (assignment: AssignmentDto): string[] =>
  assignment.groupIds ?? (assignment.groupId ? [assignment.groupId] : []);
