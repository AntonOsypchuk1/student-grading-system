import type {AtomicRubricDefinition} from '../../../types/AtomicRubricTypes.ts';
import {draftFromRubric} from './rubricDraft.ts';

export type RubricPublication = {
  id: string;
  definition: AtomicRubricDefinition;
};

export const rubricPublicationKey = (draftKey: string) => `${draftKey}:publication`;

export function isRubricPublication(value: unknown): value is RubricPublication {
  return typeof value === 'object' && value !== null &&
    'id' in value && typeof value.id === 'string' &&
    /^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i.test(value.id) &&
    'definition' in value && !!draftFromRubric(value.definition as AtomicRubricDefinition);
}
