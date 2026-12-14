import {test} from 'node:test';
import assert from 'node:assert/strict';
import {buildRubric,cents,criterionTotal} from '../src/features/assignments/setup/rubricDraft.ts';

const item = (id, points) => ({id,points,requirement:'Requirement',evidenceRule:'Evidence',critical:false,distinctEvidenceGroup:''});
const criterion = (id, items) => ({id,title:'Criterion',items});
const valid = () => ({maxScore:'100',criteria:[criterion('c1',[item('i1','30.25'),item('i2','29.75')]),criterion('c2',[item('i3','40')])]});

test('positive decimal points are represented in exact hundredths',()=>{
  assert.equal(cents('0.01'),1);assert.equal(cents('30.25'),3025);
  for(const bad of ['0','-1','1.001','1e2','NaN','Infinity',''])assert.ok(Number.isNaN(cents(bad)),bad);
});
test('weights and criterion maxima preserve direct item points in backend aggregation',()=>{
  const d=valid();assert.equal(criterionTotal(d.criteria[0]),6000);
  const r=buildRubric('Task description',d);assert.ok(r);assert.equal(r.maxScore,100);
  const totalWeight=r.criteria.reduce((sum,c)=>sum+c.weight,0);
  for(const c of r.criteria){assert.equal(c.maxScore,c.items.reduce((sum,i)=>sum+i.points,0));assert.equal(c.weight,c.maxScore);for(const i of c.items)assert.ok(Math.abs(r.maxScore*c.weight/totalWeight*i.points/c.maxScore-i.points)<1e-10);}
});
test('rejects under/over allocation, missing evidence, duplicate IDs, invalid text and empty rubric',()=>{
  for(const score of ['99','101','0'])assert.equal(buildRubric('Task description',{...valid(),maxScore:score}),null);
  let d=valid();d.criteria[0].items[0].evidenceRule=' ';assert.equal(buildRubric('Task description',d),null);
  d=valid();d.criteria[1].items[0].id='i1';assert.equal(buildRubric('Task description',d),null);
  assert.equal(buildRubric('\0',valid()),null);assert.equal(buildRubric('Task description',{maxScore:'100',criteria:[]}),null);
});
test('rejects contract count and text limits',()=>{
  let d=valid();d.criteria[0].items[0].requirement='x'.repeat(4001);assert.equal(buildRubric('Task description',d),null);
  d={maxScore:'101',criteria:[criterion('c1',Array.from({length:101},(_,i)=>item('i'+i,'1')))]};assert.equal(buildRubric('Task description',d),null);
  d={maxScore:'51',criteria:Array.from({length:51},(_,i)=>criterion('c'+i,[item('i'+i,'1')]))};assert.equal(buildRubric('Task description',d),null);
  assert.equal(buildRubric('x'.repeat(10001),valid()),null);
});
