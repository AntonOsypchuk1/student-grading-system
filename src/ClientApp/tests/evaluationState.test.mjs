import {test} from 'node:test';
import assert from 'node:assert/strict';
import {addVisibleSelection, buildSubmissionRows, canCancelBatch, completedJobs, isEligible, isOutdated,
  isSavedLaunch, matchesStatus, publishedLegacyGrade, rowStatus, selectedDocumentIds} from '../src/features/assignments/evaluation/evaluationState.ts';
const document = (id,userId,extra={})=>({id,userId,assignmentId:'a',filePath:'',uploadedAt:'2026-12-14T10:00:00Z',grade:null,isFinalized:null,...extra});
const groups=[{id:'g1',name:'Група 1',students:[{id:'profile1',userId:'user1',fullName:'Андрій'},{id:'profile2',userId:'user2',fullName:'Богдан'}]}];
const job=(status,rubricVersionId='r1')=>({id:'j1',documentId:'d1',status,rubricVersionId});
const row = buildSubmissionRows(groups,[document('d1','user1')]).find(r=>r.document);

test('joins documents by user ID rather than student profile ID, keeps only the latest attempt and retains missing submissions',()=>{
  const older = document('d1','user1');
  const latest = document('d2','user1',{uploadedAt:'2026-12-14T10:00:00.000001Z'});
  const rows=buildSubmissionRows(groups,[latest,older,document('d3','unknown')]);
  assert.equal(rows.length,3);
  assert.deepEqual(rows.filter(r=>r.studentId==='profile1').map(r=>r.document.id), ['d2']);
  assert.equal(rows.find(r=>r.studentId==='profile2').document,undefined);
  assert.equal(rows.find(r=>r.key==='d3').identifiable,false);
});
test('missing user identity does not silently match the profile ID',()=>{
  const rows=buildSubmissionRows([{id:'g',name:'G',students:[{id:'u',fullName:'Student'}]}],[document('d','u')]);
  assert.equal(rows.length,2);assert.ok(rows.every(r=>!r.identifiable));
  assert.equal(rowStatus(rows.find(r=>!r.document),undefined,false),'Unknown');
});
test('unknown status is not eligible; active and terminal jobs never automatically regrade',()=>{
  assert.equal(rowStatus(row,undefined,false),'Unknown');
  assert.equal(rowStatus(row,null,true),'Unknown');
  assert.equal(rowStatus(row,null,false),'None');
  for(const status of ['Queued','Running','CancellationRequested','ReviewRequired','Finalized','NoScore','Failed','Cancelled','Interrupted']){
    assert.equal(rowStatus(row,job(status),false),status);assert.equal(isEligible(row,status,true),false);
  }
  assert.equal(isEligible(row,'None',false),false);
  assert.equal(isEligible(row,'None',true,'Conflict'),false);
  assert.equal(isEligible(row,'None',true,'NotFound'),false);
  assert.equal(isEligible(row,'None',true,'Full'),true);
});
test('zero is a valid approved legacy grade; candidates and atomic grades are not legacy grades',()=>{
  const legacy={...row,document:{...row.document,grade:0,isFinalized:true}};
  assert.equal(rowStatus(legacy,null,false),'Legacy');assert.equal(publishedLegacyGrade(legacy,null),0);
  assert.equal(publishedLegacyGrade({...legacy,document:{...legacy.document,isFinalized:false}},null),null);
  assert.equal(publishedLegacyGrade(legacy,job('Finalized')),null);
  assert.equal(publishedLegacyGrade(legacy,undefined),null);
});
test('filter selection preserves hidden selections and respects 50-document cap',()=>{
  let selection=addVisibleSelection(new Set(['hidden']),Array.from({length:60},(_,i)=>`d${i}`),true);
  assert.equal(selection.size,50);assert.ok(selection.has('hidden'));
  selection=addVisibleSelection(selection,['d0','d1'],false);assert.equal(selection.size,48);
  assert.deepEqual(selectedDocumentIds(new Set(['d1','d2','hidden']),['d2','hidden']),['d2','hidden']);
});
test('status filters distinguish active, unsuccessful, and missing',()=>{
  assert.equal(matchesStatus('CancellationRequested','active'),true);
  assert.equal(matchesStatus('NoScore','unsuccessful'),true);
  assert.equal(matchesStatus('Unknown','unsuccessful'),false);
  assert.equal(matchesStatus('Missing','Missing'),true);
});
test('version drift is informational, not permission to regrade',()=>{
  assert.equal(isOutdated(job('Finalized'),'r2'),true);assert.equal(isOutdated(job('ReviewRequired'),'r1'),false);
  assert.equal(isEligible(row,'Finalized',true),false);
});
test('batch progress does not include missing jobs or rejected rows; cancellation excludes reused jobs',()=>{
  const receipt={reviewRequired:2,finalized:1,unsuccessful:1,missingJobs:1,rejected:2,entries:[{admission:'Existing',job:job('Running')},{admission:'Accepted',job:job('Finalized')}]};
  assert.equal(completedJobs(receipt),4);assert.equal(canCancelBatch(receipt),false);
  receipt.entries.push({admission:'Accepted',job:job('Queued')});assert.equal(canCancelBatch(receipt),true);
});
test('persisted request is scoped, unique and replayable in original order',()=>{
  const id=n=>`00000000-0000-4000-8000-${String(n).padStart(12,'0')}`;
  const request={command:{batchId:id(1),assignmentId:id(2),rubricVersionId:id(3),documentIds:[id(5),id(4)]},confirmed:false};
  assert.equal(isSavedLaunch(JSON.parse(JSON.stringify(request)),id(2)),true);
  assert.equal(isSavedLaunch(request,id(9)),false);
  assert.equal(isSavedLaunch({...request,command:{...request.command,documentIds:[id(4),id(4)]}},id(2)),false);
  assert.equal(isSavedLaunch({...request,command:{...request.command,documentIds:[]}},id(2)),false);
  assert.deepEqual(JSON.parse(JSON.stringify(request)).command.documentIds,[id(5),id(4)]);
});
