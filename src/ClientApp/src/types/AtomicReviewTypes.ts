import type {AtomicApprovedGrade, AtomicEvaluationJob} from './AtomicEvaluationTypes.ts';
import type {AtomicRubricVersion} from './AtomicRubricTypes.ts';

export interface AtomicExtractionSummary {
  snapshotId: string; sourceSha256: string; contextSha256: string | null;
  extractionProfile: string; evidenceFormat: string; mode: string; format: string;
  status: string; pageCount: number; hasFailure: boolean; warnings: string[];
}
export interface AtomicEvidenceFragment {
  id: string; text: string; startOffset: number; pageNumbers: number[];
}
export interface AtomicJudgment {
  itemId: string; state: string; explanation: string; evidenceIds: string[];
  unresolvedEvidenceIds: string[];
  distinctProof: {evidenceId: string; text: string; referenceResolved: boolean} | null;
}
export interface AtomicItemEvaluation {
  judgment: AtomicJudgment; effectiveState: string; effectiveCredit: number;
  issue: string; uncertainty: number; semanticUncertainty: number; extractionUncertainty: number;
  factors: string[];
}
export interface AtomicCriterionRisk {
  indicator: number; contribution: number; effectiveCredit: number; unresolvedCredit: number;
  maximumItemUncertainty: number; hasCriticalConflict: boolean; distinctProofGapFraction: number | null;
  evidenceRiskIndicator: number | null; evidenceRiskContribution: number | null; factors: string[];
}
export interface AtomicCriterionEvaluation {
  id: string; maxScore: number; confirmedPoints: number; unresolvedPoints: number;
  risk: AtomicCriterionRisk | null; items: AtomicItemEvaluation[];
}
export interface AtomicReviewPlan {
  policyVersion: string; requestedBudget: number; recommendedCount: number; mandatoryCount: number;
  budgetExceeded: boolean;
  decisions: {criterionId: string; priority: number; recommended: boolean; mandatory: boolean; reason: string}[];
}
export interface AtomicEvaluationPass {
  methodVersion: string; candidateScore: number; maxScore: number; unresolvedCredit: number;
  conditionalUpperScore: number; riskIndicator: number; evidenceRiskIndicator: number | null;
  requiresTeacherReview: boolean; latencyMs: number; criteria: AtomicCriterionEvaluation[];
  reviewPlan: AtomicReviewPlan | null;
}
export interface AtomicVerification {
  status: string; budgetExhausted: boolean; invocations: number; latencyMs: number;
  contextMode: string; contextReason: string; contextFragmentIds: string[];
  selectedItems: {itemId: string; priority: number; reason: string}[];
  agreedItemIds: string[]; disputedItemIds: string[]; unselectedItemIds: string[];
  initialJudgments: AtomicJudgment[]; verifierJudgments: AtomicJudgment[];
}
export interface AtomicModelCall {
  prompt: string; promptSha256: string; requestedModel: string; model: string; provider: string;
  finishReason: string; requests: number; httpStatus: number; transportComparable: boolean;
  promptTokens: number | null; completionTokens: number | null; totalTokens: number | null;
  costUsd: number | null; latencyMs: number | null;
}
export interface AtomicEvaluationResult {
  job: AtomicEvaluationJob;
  availability: 'pending' | 'available' | 'manual' | 'unavailable' | 'integrity_error';
  integrityFailureCode: string | null; extraction: AtomicExtractionSummary | null;
  rubric: AtomicRubricVersion | null; semanticRubricSha256: string | null;
  initial: AtomicEvaluationPass | null; verified: AtomicEvaluationPass | null;
  verification: AtomicVerification | null; evidence: AtomicEvidenceFragment[]; modelCalls: AtomicModelCall[];
}
export interface AtomicReviewItemCommand {itemId: string; points: number; note?: string}
export interface FinalizeAtomicReviewCommand {decisions: AtomicReviewItemCommand[]; note?: string; manual?: boolean}
export interface AtomicReviewedItem {
  criterionId: string; itemId: string; aiEffectiveState: string | null; awardCredit: boolean;
  itemPoints: number; approvedWeightedCredit: number; note: string | null;
}
export interface AtomicPublishedReview extends AtomicApprovedGrade {
  id: string; gradeId: string; reviewedByUserId: string; publishedAtUtc: string;
  candidateScore: number | null; decisions: AtomicReviewedItem[]; note: string | null;
}
