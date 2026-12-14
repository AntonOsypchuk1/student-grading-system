import type {AtomicRubricDefinition} from '../../../types/AtomicRubricTypes.ts';
export interface DraftItem { id: string; points: string; requirement: string; evidenceRule: string; critical: boolean; distinctEvidenceGroup: string }
export interface DraftCriterion { id: string; title: string; items: DraftItem[] }
export interface RubricDraft { maxScore: string; criteria: DraftCriterion[] }
export const emptyRubric = (): RubricDraft => ({maxScore: '100', criteria: []});
export const newItem = (): DraftItem => ({id: crypto.randomUUID(), points: '', requirement: '', evidenceRule: '', critical: false, distinctEvidenceGroup: ''});
export const newCriterion = (): DraftCriterion => ({id: crypto.randomUUID(), title: '', items: [newItem()]});
export function cents(value: string): number {
  if (!/^\d+(?:\.\d{1,2})?$/.test(value)) return NaN;
  const [whole, fraction = ''] = value.split('.');
  const result = Number(whole) * 100 + Number(fraction.padEnd(2, '0'));
  return Number.isSafeInteger(result) && result > 0 ? result : NaN;
}
export const criterionTotal = (c: DraftCriterion) => c.items.reduce((n, item) => n + (cents(item.points) || 0), 0);
export const rubricTotal = (d: RubricDraft) => d.criteria.reduce((n,c) => n + criterionTotal(c), 0);
const validText = (text: string, max: number) => !!text.trim() && text.length <= max && !text.includes('\0');
export function validCriterion(c: DraftCriterion) {
  return validText(c.title, 200) && c.items.length > 0 && c.items.every(i => Number.isFinite(cents(i.points)) && validText(i.requirement,4000) && validText(i.evidenceRule,4000) && (!i.distinctEvidenceGroup || validText(i.distinctEvidenceGroup,128)));
}
export function buildRubric(question: string, d: RubricDraft): AtomicRubricDefinition | null {
  const max = cents(d.maxScore), items = d.criteria.flatMap(c => c.items);
  if (!validText(question,10000) || !Number.isFinite(max) || !d.criteria.length || d.criteria.length > 50 || items.length > 100 || rubricTotal(d) !== max || !d.criteria.every(validCriterion) || new Set(items.map(i=>i.id)).size !== items.length || new Set(d.criteria.map(c=>c.id)).size !== d.criteria.length) return null;
  const definition: AtomicRubricDefinition = {question, maxScore: max/100, criteria: d.criteria.map(c => ({
    id: c.id, title: c.title.trim(), maxScore: criterionTotal(c)/100, weight: criterionTotal(c)/100,
    items: c.items.map(i => ({id: i.id, points: cents(i.points)/100, requirement: i.requirement.trim(), evidenceRule: i.evidenceRule.trim(), critical: i.critical, ...(i.distinctEvidenceGroup.trim() ? {distinctEvidenceGroup:i.distinctEvidenceGroup.trim()} : {})}))
  }))};
  // Conservative client size guard; the backend still validates serialized size.
  return new TextEncoder().encode(JSON.stringify(definition)).length <= 256*1024 ? definition : null;
}
