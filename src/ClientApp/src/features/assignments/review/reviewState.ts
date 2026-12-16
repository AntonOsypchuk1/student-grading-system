import type {AtomicCriterionDefinition, AtomicItemDefinition} from '../../../types/AtomicRubricTypes.ts';
import type {AtomicEvaluationResult, AtomicEvaluationPass, AtomicItemEvaluation, AtomicJudgment,
  AtomicEvidenceFragment, AtomicPublishedReview, FinalizeAtomicReviewCommand} from '../../../types/AtomicReviewTypes.ts';

export interface ReviewItem {
  definition: AtomicItemDefinition;
  initial?: AtomicItemEvaluation;
  verified?: AtomicItemEvaluation;
  verifier: AtomicJudgment | undefined;
  credit: number;
  requiresNote: boolean;
  disputed: boolean;
}
export interface ReviewCriterion {
  definition: AtomicCriterionDefinition;
  items: ReviewItem[];
  recommended: boolean;
  mandatory: boolean;
}
export interface ReviewModel {criteria: ReviewCriterion[]; maxScore: number; manual?: boolean; evidence: Map<string, AtomicEvidenceFragment>}
export interface Decision {points: string; note: string}
export type Decisions = Record<string, Decision | undefined>;
export const emptyDecision: Decision = {points: '', note: ''};
const positive = (n: number) => Number.isFinite(n) && n > 0;
const same = (a: number,b: number) => Number.isFinite(a) && Number.isFinite(b) && Math.abs(a-b) <= 1e-8*Math.max(Math.abs(a),Math.abs(b),Number.MIN_VALUE);
export const supported = (state: string) => state.toLowerCase() === 'supported';
export const contradicted = (state: string) => state.toLowerCase() === 'contradicted';
export const uncertain = (state: string) => !supported(state) && !contradicted(state);
export const stateLabel = (state: string) => supported(state) ? 'Підтверджено' : contradicted(state) ? 'Спростовано' : 'Потребує уточнення';
export const validNote = (value: string, limit: number) => value.length <= limit && !value.includes('\0');

// Same condition as AtomicGradeReviewService.Resolve. A changed decision or
// uncertain/invalid evidence must have an explicit explanation, including 0 points.
export function needsNote(item: ReviewItem, points: number | null): boolean {
  const suggested = supported(item.verified?.effectiveState ?? '') ? item.credit : 0;
  return item.requiresNote || (points !== null && !same(points,suggested));
}
export function enteredPoints(value: string, maximum: number): number | null {
  const text = value.trim().replace(',', '.');
  if (!/^\+?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i.test(text)) return null;
  const points = Number(text);
  return Number.isFinite(points) && (points <= maximum || same(points,maximum)) ? Math.min(points,maximum) : null;
}
function passItems(pass: AtomicEvaluationPass, definitions: AtomicCriterionDefinition[]): Map<string, AtomicItemEvaluation> | null {
  const result = new Map<string, AtomicItemEvaluation>();
  if (pass.criteria.length !== definitions.length) return null;
  for (const criterion of definitions) {
    const matches = pass.criteria.filter(c => c.id === criterion.id);
    if (matches.length !== 1 || matches[0].items.length !== criterion.items.length) return null;
    for (const item of criterion.items) {
      const found = matches[0].items.filter(i => i.judgment.itemId === item.id);
      if (found.length !== 1 || result.has(item.id)) return null;
      result.set(item.id,found[0]);
    }
  }
  return result;
}

// Join by stable IDs, not array positions or a particular experiment's titles.
// Fail closed on inconsistent projections; no approximate/synthetic grades.
export function buildReviewModel(result: AtomicEvaluationResult): ReviewModel | null {
  const {rubric, initial, verified, job} = result;
  const manual = result.availability === 'manual';
  if (!rubric || (!manual && (result.availability !== 'available' || !initial || !verified)) ||
      (manual && (initial || verified)) || rubric.id !== job.rubricVersionId ||
      rubric.assignmentId !== job.assignmentId) return null;
  const {criteria,maxScore} = rubric.definition;
  if (!positive(maxScore) || (initial && !same(initial.maxScore,maxScore)) ||
      (verified && !same(verified.maxScore,maxScore)) || !criteria.length || criteria.length > 50 || new Set(criteria.map(c=>c.id)).size !== criteria.length) return null;
  const totalWeight = criteria.reduce((sum,c)=>sum+c.weight,0);
  if (!positive(totalWeight)) return null;
  const first = initial && passItems(initial,criteria), last = verified && passItems(verified,criteria);
  const itemIds = criteria.flatMap(criterion => criterion.items.map(item => item.id));
  if ((!manual && (!first || !last)) || !itemIds.length || itemIds.length > 100 ||
      new Set(itemIds).size !== itemIds.length) return null;
  const evidence = new Map(result.evidence.map(fragment=>[fragment.id,fragment]));
  if (evidence.size !== result.evidence.length) return null;
  const verifier = new Map((result.verification?.verifierJudgments ?? []).map(j=>[j.itemId,j]));
  const disputes = new Set(result.verification?.disputedItemIds ?? []);
  const plan = new Map((verified?.reviewPlan?.decisions ?? []).map(d=>[d.criterionId,d]));
  const joined: ReviewCriterion[] = [];
  for (const criterion of criteria) {
    if (!positive(criterion.maxScore) || !positive(criterion.weight) || !criterion.items.length ||
        !same(criterion.items.reduce((sum,item)=>sum+item.points,0),criterion.maxScore)) return null;
    const items: ReviewItem[] = [];
    for (const definition of criterion.items) {
      const e1 = first?.get(definition.id), e2 = last?.get(definition.id);
      const credit = maxScore*(criterion.weight/totalWeight)*(definition.points/criterion.maxScore);
      if (!positive(definition.points) || !positive(credit) || (e2 && !same(e2.effectiveCredit,credit))) return null;
      const disputed = disputes.has(definition.id);
      const requiresNote = !e2 || uncertain(e2.effectiveState) || !!e2.issue || e2.judgment.unresolvedEvidenceIds.length > 0 ||
        e2.judgment.distinctProof?.referenceResolved === false || disputed;
      items.push({definition, initial:e1, verified:e2, verifier:verifier.get(definition.id), credit, disputed, requiresNote});
    }
    joined.push({definition:criterion,items,recommended:plan.get(criterion.id)?.recommended === true,
      mandatory:plan.get(criterion.id)?.mandatory === true});
  }
  return {criteria:joined,maxScore,evidence,manual};
}

export function evidenceReferences(judgment: AtomicJudgment, evidence: ReadonlyMap<string, AtomicEvidenceFragment>) {
  const ids = [...new Set([...judgment.evidenceIds,...judgment.unresolvedEvidenceIds])];
  return ids.map(id=>({id,fragment:judgment.unresolvedEvidenceIds.includes(id)?undefined:evidence.get(id)}));
}
export const physicalPages = (fragment: AtomicEvidenceFragment, pageCount: number) =>
  [...new Set(fragment.pageNumbers.filter(p=>Number.isInteger(p) && p>0 && p<=pageCount))].sort((a,b)=>a-b);
export function decisionComplete(item: ReviewItem, decision?: Decision): boolean {
  if (!decision) return false;
  const points = enteredPoints(decision.points,item.credit);
  return points !== null && validNote(decision.note,1000) && (!needsNote(item,points) || !!decision.note.trim());
}
export function reviewProgress(model: ReviewModel, decisions: Decisions) {
  const items = model.criteria.flatMap(c=>c.items);
  const points = items.map(item=>enteredPoints(decisions[item.definition.id]?.points ?? '',item.credit));
  const score = points.reduce<number>((sum,value)=>sum+(value??0),0);
  return {total:items.length,selected:points.filter(value=>value!==null).length,complete:items.filter(item=>decisionComplete(item,decisions[item.definition.id])).length,
    score:Math.min(score,model.maxScore)};
}
export function buildReviewCommand(model: ReviewModel, decisions: Decisions, note: string): FinalizeAtomicReviewCommand | null {
  const items = model.criteria.flatMap(c=>c.items);
  if (!validNote(note,2000) || !items.every(item=>decisionComplete(item,decisions[item.definition.id]))) return null;
  return {...(model.manual ? {manual: true} : {}),decisions:items.map(item=>{const d=decisions[item.definition.id]!;return {itemId:item.definition.id,points:enteredPoints(d.points,item.credit)!,...(d.note.trim()?{note:d.note.trim()}:{})};}),...(note.trim()?{note:note.trim()}:{})};
}
export function publishedDecisions(model: ReviewModel, review: AtomicPublishedReview, jobId: string): Decisions | null {
  if (review.jobId !== jobId || !same(review.maxScore,model.maxScore) || !Number.isFinite(review.approvedScore) ||
      review.approvedScore<0 || review.approvedScore>model.maxScore || !Number.isInteger(review.publishedGrade) ||
      review.publishedGrade<0 || review.publishedGrade>100) return null;
  const items = model.criteria.flatMap(c=>c.items);
  if (review.decisions.length!==items.length || new Set(review.decisions.map(d=>d.itemId)).size!==items.length) return null;
  const decisions: Decisions = Object.create(null);
  for (const criterion of model.criteria) for (const item of criterion.items) {
    const d=review.decisions.find(d=>d.itemId===item.definition.id && d.criterionId===criterion.definition.id);
    if (!d || !Number.isFinite(d.approvedWeightedCredit) || d.approvedWeightedCredit<0 ||
        (d.approvedWeightedCredit>item.credit && !same(d.approvedWeightedCredit,item.credit)) ||
        d.awardCredit!==(d.approvedWeightedCredit>0)) return null;
    decisions[item.definition.id]={points:String(d.approvedWeightedCredit),note:d.note??''};
  }
  return same(reviewProgress(model,decisions).score,review.approvedScore) ? decisions : null;
}
