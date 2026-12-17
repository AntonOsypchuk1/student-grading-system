import demoExample from './demoExample.json';
import type {RubricDraft} from './rubricDraft.ts';

export function createExampleRubric(): RubricDraft {
  return {
    maxScore: String(demoExample.rubric.maxScore),
    criteria: demoExample.rubric.criteria.map(criterion => ({
      id: criterion.id,
      title: criterion.title,
      items: criterion.items.map(item => ({
        ...item,
        points: String(item.points),
        critical: false,
        distinctEvidenceGroup: 'distinctEvidenceGroup' in item ? item.distinctEvidenceGroup : '',
      })),
    })),
  };
}
