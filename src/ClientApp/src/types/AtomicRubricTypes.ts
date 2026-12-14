export interface AtomicItemDefinition {
  id: string; points: number; requirement: string; evidenceRule: string; critical: boolean;
  distinctEvidenceGroup?: string; deterministicCheck?: string;
}
export interface AtomicCriterionDefinition {
  id: string; title: string; maxScore: number; weight: number; items: AtomicItemDefinition[];
}
export interface AtomicRubricDefinition { question: string; maxScore: number; criteria: AtomicCriterionDefinition[] }
export interface AtomicRubricVersionSummary {
  id: string; assignmentId: string; publishedByUserId: string; publishedAtUtc: string;
  definitionFormat: string; definitionSha256: string;
}
export interface AtomicRubricVersion extends AtomicRubricVersionSummary { definition: AtomicRubricDefinition }
