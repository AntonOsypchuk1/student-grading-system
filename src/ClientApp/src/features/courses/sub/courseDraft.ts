import type {CreateCourseCommand} from '../../../types/CourseTypes.ts';

export function isCourseDraft(value: unknown): value is CreateCourseCommand {
  return typeof value === 'object' && value !== null &&
    'title' in value && typeof value.title === 'string' &&
    'description' in value && typeof value.description === 'string';
}

export function validCourseFields({title, description}: CreateCourseCommand) {
  const titleLength = title.trim().length;
  const descriptionLength = description.trim().length;
  return titleLength >= 3 && titleLength <= 100 && descriptionLength >= 10 && descriptionLength <= 500;
}
