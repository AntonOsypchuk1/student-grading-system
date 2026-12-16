import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {buildReviewModel, buildReviewCommand, decisionComplete, evidenceReferences, physicalPages,
  needsNote, publishedDecisions, reviewProgress} from '../src/features/assignments/review/reviewState.ts';

// Actual experimental rubric definitions; the judgments below are synthetic,
// never presented as archived model outputs and never sent to a provider.
const dataset = JSON.parse(readFileSync(new URL('../../Experiments/SGS.Experiments.Cli/experiments/datasets/exhaust-atomic-v1.json', import.meta.url),'utf8'));
const definition = {
  question:'Example', maxScore:100, criteria:[
    {id:'a',title:'A',maxScore:10,weight:1,items:[{id:'a1',points:4,requirement:'R1',evidenceRule:'E1',critical:false},{id:'a2',points:6,requirement:'R2',evidenceRule:'E2',critical:false}]},
    {id:'b',title:'B',maxScore:20,weight:3,items:[{id:'b1',points:20,requirement:'R3',evidenceRule:'E3',critical:false}]},
  ],
};
function fixture(rubricDefinition=definition) {
  const weight=rubricDefinition.criteria.reduce((s,c)=>s+c.weight,0);
  const criteria=rubricDefinition.criteria.map(c=>({id:c.id,maxScore:c.maxScore,confirmedPoints:c.maxScore,unresolvedPoints:0,risk:null,
    items:c.items.map(i=>({judgment:{itemId:i.id,state:'Supported',explanation:'Synthetic explanation',evidenceIds:['E0001'],unresolvedEvidenceIds:[],distinctProof:null},
      effectiveState:'Supported',effectiveCredit:rubricDefinition.maxScore*c.weight/weight*i.points/c.maxScore,issue:'',uncertainty:0.25,semanticUncertainty:0.25,extractionUncertainty:0,factors:[]}))}));
  const pass={methodVersion:'fixture',candidateScore:rubricDefinition.maxScore,maxScore:rubricDefinition.maxScore,unresolvedCredit:0,conditionalUpperScore:rubricDefinition.maxScore,riskIndicator:0.25,evidenceRiskIndicator:null,requiresTeacherReview:true,latencyMs:10,criteria,reviewPlan:null};
  return {job:{id:'job',documentId:'doc',assignmentId:'assignment',rubricVersionId:'version',status:'ReviewRequired'},availability:'available',
    rubric:{id:'version',assignmentId:'assignment',definition:rubricDefinition},initial:structuredClone(pass),verified:structuredClone(pass),verification:null,
    evidence:[{id:'E0001',text:'Synthetic fragment',startOffset:0,pageNumbers:[1,2]}],modelCalls:[]};
}
const allItems=m=>m.criteria.flatMap(c=>c.items);
const decide=(m,awardCredit=true,note='')=>Object.fromEntries(allItems(m).map(i=>[i.definition.id,{points:String(awardCredit?i.credit:0),note}]));
for (const entry of dataset) test(`${entry.assignmentId}: render every experimental criterion and requirement by ID`,()=>{
  const d={question:'Synthetic review test',maxScore:entry.maxScore,criteria:entry.criteria.map(c=>({...c,title:c.id}))};
  const r=fixture(d);
  r.verified.criteria.reverse();r.verified.criteria.forEach(c=>c.items.reverse());
  const m=buildReviewModel(r);assert.ok(m);
  assert.equal(m.criteria.length,d.criteria.length);
  assert.deepEqual(allItems(m).map(i=>i.definition.id),d.criteria.flatMap(c=>c.items.map(i=>i.id)));
  const decisions=decide(m);assert.equal(reviewProgress(m,decisions).complete,allItems(m).length);
  assert.ok(Math.abs(reviewProgress(m,decisions).score-d.maxScore)<1e-8);
  assert.equal(buildReviewCommand(m,decisions,'').decisions.length,allItems(m).length);
});
test('manual grading uses rubric weights and requires explicit scores and notes', () => {
  const result = {...fixture(), availability:'manual', initial:null, verified:null};
  const model = buildReviewModel(result);
  assert.ok(model?.manual);
  assert.ok(allItems(model).every(item => !item.verified && !item.initial));
  assert.equal(buildReviewCommand(model, decide(model, false), ''), null);
  const command = buildReviewCommand(model, decide(model, false, 'Reviewed the PDF.'), '');
  assert.equal(command.manual, true);
  assert.ok(command.decisions.every(decision => decision.points === 0));
});
test('non-equal rubric weights, explicit zero and incomplete selection',()=>{
  const m=buildReviewModel(fixture());assert.deepEqual(allItems(m).map(i=>i.credit),[10,15,75]);
  assert.equal(buildReviewCommand(m,{},''),null);
  const decisions=decide(m,false,'Teacher checked the original.');
  assert.equal(reviewProgress(m,decisions).score,0);assert.equal(reviewProgress(m,decisions).complete,3);
  assert.ok(buildReviewCommand(m,decisions,'').decisions.every(d=>d.points===0));
});
test('typed partial points accept decimal commas and round-trip through the published review',()=>{
  const m=buildReviewModel(fixture());
  const decisions=decide(m);
  decisions.a1={points:'4,25',note:''};
  assert.equal(buildReviewCommand(m,decisions,''),null);
  decisions.a1.note='Partial evidence in the PDF.';
  assert.equal(buildReviewCommand(m,decisions,'').decisions[0].points,4.25);
  assert.equal(reviewProgress(m,decisions).score,94.25);
  const review={jobId:'job',maxScore:100,approvedScore:94.25,publishedGrade:94,
    decisions:m.criteria.flatMap(c=>c.items.map(i=>({criterionId:c.definition.id,itemId:i.definition.id,
      awardCredit:true,approvedWeightedCredit:Number(decisions[i.definition.id].points.replace(',','.'))})))};
  assert.equal(publishedDecisions(m,review,'job').a1.points,'4.25');
  for (const input of ['','-1','10.01','Infinity','0x4']) {
    decisions.a1.points=input;
    assert.equal(buildReviewCommand(m,decisions,''),null);
  }
});
test('uncertainty, changed decisions, disputes, issues, unresolved references and distinct proof require notes',()=>{
  const edits=[
    r=>{r.verified.criteria[0].items[0].effectiveState='InsufficientEvidence';},
    r=>{r.verified.criteria[0].items[0].effectiveState='Unknown';},
    r=>{r.verified.criteria[0].items[0].issue='shared_distinct_evidence';},
    r=>{r.verified.criteria[0].items[0].judgment.unresolvedEvidenceIds=['missing'];},
    r=>{r.verified.criteria[0].items[0].judgment.distinctProof={evidenceId:'missing',text:'proof',referenceResolved:false};},
    r=>{r.verification={disputedItemIds:['a1'],verifierJudgments:[]};},
  ];
  for(const edit of edits){const r=fixture();edit(r);const m=buildReviewModel(r),i=allItems(m)[0];assert.ok(needsNote(i,i.credit));assert.equal(decisionComplete(i,{points:String(i.credit),note:'  '}),false);assert.equal(decisionComplete(i,{points:String(i.credit),note:'Reason'}),true);}
  const m=buildReviewModel(fixture());assert.ok(needsNote(allItems(m)[0],0));assert.equal(needsNote(allItems(m)[0],10),false);
  const r=fixture();r.verified.criteria[0].items[0].effectiveState='Contradicted';assert.equal(needsNote(allItems(buildReviewModel(r))[0],0),false);
});
test('evidence resolves once; unknown and cross-page references stay explicit',()=>{
  const r=fixture();const j=r.verified.criteria[0].items[0].judgment;j.evidenceIds=['E0001','missing','E0001'];j.unresolvedEvidenceIds=['missing'];
  const m=buildReviewModel(r);const references=evidenceReferences(j,m.evidence);assert.deepEqual(references.map(e=>e.id),['E0001','missing']);assert.equal(references[1].fragment,undefined);
  assert.deepEqual(physicalPages({...references[0].fragment,pageNumbers:[0,2,2,1,4,1.5]},2),[1,2]);
  assert.deepEqual(physicalPages({...references[0].fragment,pageNumbers:[]},2),[]);
});
test('pending, unavailable, integrity errors and inconsistent IDs never produce review models',()=>{
  for(const availability of ['pending','unavailable','integrity_error'])assert.equal(buildReviewModel({...fixture(),availability}),null);
  const r=fixture();r.rubric.id='newer';assert.equal(buildReviewModel(r),null);
  const x=fixture();x.verified.criteria[0].items.pop();assert.equal(buildReviewModel(x),null);
  const y=fixture();y.verified.criteria[0].items[0].effectiveCredit=999;assert.equal(buildReviewModel(y),null);
});
test('zero-point finalized audit is authoritative; inconsistent or missing decisions fail closed',()=>{
  const m=buildReviewModel(fixture());const review={jobId:'job',maxScore:100,approvedScore:0,publishedGrade:0,decisions:m.criteria.flatMap(c=>c.items.map(i=>({criterionId:c.definition.id,itemId:i.definition.id,awardCredit:false,approvedWeightedCredit:0,note:'Reason'})))};
  assert.equal(reviewProgress(m,publishedDecisions(m,review,'job')).score,0);assert.equal(publishedDecisions(m,{...review,approvedScore:1},'job'),null);
  assert.equal(publishedDecisions(m,{...review,decisions:review.decisions.slice(1)},'job'),null);
});
test('note limits and NUL validation match finalization contract',()=>{
  const m=buildReviewModel(fixture());const decisions=decide(m);assert.equal(buildReviewCommand(m,decisions,'x'.repeat(2001)),null);
  decisions.a1.note='\0';assert.equal(buildReviewCommand(m,decisions,''),null);decisions.a1.note='x'.repeat(1001);assert.equal(buildReviewCommand(m,decisions,''),null);
});
