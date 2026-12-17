import test from 'node:test';
import assert from 'node:assert/strict';
import {latestByAssignment, latestPublishedByAssignment, publishedGrade, publishedGradeBand, selectedSubmission, sortSubmissions, publishedAssessment, resultMatches, isProcessing} from '../src/features/assignments/student/studentSubmissionState.ts';

const submission = (overrides={}) => ({id:'d1',assignmentId:'a1',fileName:'work.pdf',uploadedAt:'2026-12-01T10:00:00Z',status:'submitted',publishedGrade:null,...overrides});
const approved = (s, score=s.publishedGrade) => ({submission:s,assessment:{kind:'atomic',approvedScore:score,maxScore:100,publishedGrade:score,publishedAtUtc:'2026-12-02T00:00:00Z',rubricVersionId:'v1',rubricPublishedAtUtc:'2026-12-01T00:00:00Z',criteria:[]}});

test('an approved zero is distinct from pending',()=>{
  assert.equal(publishedGrade(submission({status:'published',publishedGrade:0})),0);
  assert.equal(publishedGrade(submission()),null);
});
test('published grade colors change at 60 and 90',()=>{
  assert.deepEqual([0, 59, 60, 89, 90, 100].map(publishedGradeBand),
    ['red', 'red', 'yellow', 'yellow', 'green', 'green']);
});
test('never expose provisional or malformed grades',()=>{
  for (const status of ['submitted','processing','review','unfinished','unavailable']) assert.equal(publishedGrade(submission({status,publishedGrade:90})),null);
  for (const grade of [null,undefined,NaN,Infinity,-1,101,'80']) assert.equal(publishedGrade(submission({status:'published',publishedGrade:grade})),null);
});
test('latest submission never inherits an older grade',()=>{
  const older=submission({status:'published',publishedGrade:80});
  const newer=submission({id:'d2',uploadedAt:'2026-12-03T00:00:00Z',status:'review'});
  const latest=latestByAssignment([older,newer]);
  assert.equal(latest.get('a1').id,'d2');
  assert.equal(publishedGrade(latest.get('a1')),null);
  assert.equal(selectedSubmission([newer,older],'d1').publishedGrade,80);
});
test('student history retains attempts but only opens the latest and published results',()=>{
  const reviewed = submission({status:'published',publishedGrade:0});
  const replaced = submission({id:'d2',uploadedAt:'2026-12-02T10:00:00Z',status:'review'});
  const latest = submission({id:'d3',uploadedAt:'2026-12-03T10:00:00Z'});
  const history = [replaced, reviewed, latest];

  assert.deepEqual(sortSubmissions(history).map(attempt=>attempt.id), ['d3','d2','d1']);
  assert.equal(selectedSubmission(history,null),reviewed);
  assert.equal(selectedSubmission(history,'d1'),reviewed);
  assert.equal(selectedSubmission(history,'d2'),undefined);
});
test('sorting is stable and does not mutate query data',()=>{
  const input=[submission({id:'b'}),submission({id:'a'})];
  assert.deepEqual(sortSubmissions(input).map(s=>s.id),['a','b']);
  assert.deepEqual(input.map(s=>s.id),['b','a']);
});
test('explicit selection cannot fall back to a different document',()=>{
  assert.equal(selectedSubmission([submission()],'foreign'),undefined);
  assert.equal(selectedSubmission([submission()],null).id,'d1');
  assert.equal(selectedSubmission([],null),undefined);
});
test('reject mismatched result IDs or assignment IDs',()=>{
  const s=submission({status:'published',publishedGrade:80});
  for(const other of [{id:'d2'},{assignmentId:'a2'}]) {
    const result=approved({...s,...other});
    assert.equal(resultMatches(result,s),false);
    assert.equal(publishedAssessment(result,s),null);
  }
});
test('an approved weighted result preserves zero',()=>{
  const s=submission({status:'published',publishedGrade:0});
  assert.equal(publishedAssessment(approved(s),s).approvedScore,0);
});
test('a stale or inconsistent result does not become visible',()=>{
  const s=submission({status:'published',publishedGrade:80});
  assert.equal(publishedAssessment(approved({...s,status:'review'}),s),null);
  assert.equal(publishedAssessment(approved(s,90),s),null);
  assert.equal(publishedAssessment(approved(s),{...s,status:'review'}),null);
  assert.equal(publishedAssessment({...approved(s),assessment:null},s),null);
});
test('only active processing enables frequent polling',()=>{
  for(const status of ['submitted','review','published','unfinished','unavailable']) assert.equal(isProcessing(submission({status})),false);
  assert.equal(isProcessing(submission({status:'processing'})),true);
});

test('assignment grade follows teacher publication order across attempts',()=>{
  const lastPublished = submission({status:'published',publishedGrade:0,publishedAtUtc:'2026-12-06T00:00:00Z'});
  const newerUpload = submission({id:'d2',uploadedAt:'2026-12-02T00:00:00Z',status:'published',
    publishedGrade:90,publishedAtUtc:'2026-12-05T00:00:00Z'});
  const pending = submission({id:'d3',uploadedAt:'2026-12-07T00:00:00Z',status:'review'});
  const attempts = [pending,newerUpload,lastPublished];

  assert.equal(latestByAssignment(attempts).get('a1'),pending);
  assert.equal(latestPublishedByAssignment(attempts).get('a1'),lastPublished);
  assert.equal(selectedSubmission(attempts,null),lastPublished);
});
