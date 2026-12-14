import {useEffect, useRef, useState} from 'react';
import {Action, ErrorText, Field, Hint, Panel, Row} from './SetupStyles.ts';
import {cents, criterionTotal, DraftCriterion, DraftItem, newCriterion, newItem, RubricDraft, rubricTotal, validCriterion} from './rubricDraft.ts';
import {AtomicRubricDefinition} from '../../../types/AtomicRubricTypes.ts';
import {MarkdownPreview} from './MarkdownPreview.tsx';
import styled from 'styled-components';
const Dialog = styled.dialog`
  position: fixed; inset: 0; margin: auto; width: min(680px, 94vw); max-height: 85vh; overflow: auto;
  border: 1px solid ${p => p.theme.colors.gray[300]}; border-radius: 8px; padding: 1.25rem; background: white;
  &::backdrop { background: #11182766; }
`;
const points = (value: number) => (value/100).toLocaleString('uk-UA',{maximumFractionDigits:2});
export function RubricEditor({draft, onChange}: {draft: RubricDraft; onChange:(d: RubricDraft)=>void}) {
  const [editing,setEditing] = useState<DraftCriterion|null>(null);
  const count = draft.criteria.reduce((n,c)=>n+c.items.length,0);
  const max = cents(draft.maxScore), total = rubricTotal(draft);
  const originalCount = draft.criteria.find(c=>c.id===editing?.id)?.items.length ?? 0;
  return <>
    <Panel><Field>Максимальна оцінка<input inputMode="decimal" value={draft.maxScore} onChange={e=>onChange({...draft,maxScore:e.target.value})}/></Field>
      <Row><strong>Розподілено: {points(total)} / {Number.isFinite(max)?points(max):'—'}</strong></Row>
      {total!==max ? <ErrorText>{!Number.isFinite(max)?'Вкажіть додатний бал (до двох десяткових знаків).':total>max?`Перевищення на ${points(total-max)} б.`:`Залишилося ${points(max-total)} б.`}</ErrorText>:<Hint>Усі бали розподілено.</Hint>}
    </Panel>
    <Row><h3>Критерії</h3><Action type="button" disabled={draft.criteria.length>=50||count>=100} onClick={()=>setEditing(newCriterion())}>+ Додати критерій</Action></Row>
    {draft.criteria.map(c=><Panel key={c.id}><Row><strong style={{flex:1}}>{c.title}</strong><strong>{points(criterionTotal(c))} б.</strong></Row>
      {c.items.map(i=><Row key={i.id}><span style={{flex:1}}>{i.requirement}</span><b>{i.points} б.</b></Row>)}
      <Row><Action type="button" $secondary onClick={()=>setEditing({...c,items:c.items.map(i=>({...i}))})}>Редагувати</Action><Action type="button" $secondary onClick={()=>onChange({...draft,criteria:draft.criteria.filter(x=>x.id!==c.id)})}>Видалити</Action></Row>
    </Panel>)}
    <Hint>Кожна вимога оцінюється усіма її балами або нулем. Вага критерію розраховується автоматично.</Hint>
    {editing && <CriterionDialog initial={editing} maxItems={100-count+originalCount} onCancel={()=>setEditing(null)} onSave={c=>{onChange({...draft,criteria:draft.criteria.some(x=>x.id===c.id)?draft.criteria.map(x=>x.id===c.id?c:x):[...draft.criteria,c]});setEditing(null);}}/>}
  </>;
}
function CriterionDialog({initial,maxItems,onSave,onCancel}: {initial:DraftCriterion;maxItems:number;onSave:(c:DraftCriterion)=>void;onCancel:()=>void}) {
  const ref=useRef<HTMLDialogElement>(null); const [c,setC]=useState(initial);
  useEffect(()=>{const dialog=ref.current;dialog?.showModal();return ()=>dialog?.close();},[]);
  const item=(id:string,patch:Partial<DraftItem>)=>setC(old=>({...old,items:old.items.map(i=>i.id===id?{...i,...patch}:i)}));
  return <Dialog ref={ref} onCancel={e=>{e.preventDefault();onCancel();}} aria-labelledby="criterion-dialog-title">
    <h2 id="criterion-dialog-title">Критерій оцінювання</h2>
    <Field>Назва<input maxLength={200} value={c.title} onChange={e=>setC({...c,title:e.target.value})}/></Field>
    {c.items.map((i,index)=><Panel key={i.id} style={{marginTop:12}}><Row><strong style={{flex:1}}>Вимога {index+1}</strong><Action type="button" $secondary disabled={c.items.length===1} onClick={()=>setC({...c,items:c.items.filter(x=>x.id!==i.id)})}>Видалити</Action></Row>
      <Field>Що має виконати студент?<textarea maxLength={4000} rows={2} value={i.requirement} onChange={e=>item(i.id,{requirement:e.target.value})}/></Field>
      <Field>Умова зарахування<textarea maxLength={4000} rows={2} value={i.evidenceRule} onChange={e=>item(i.id,{evidenceRule:e.target.value})}/></Field>
      <Field>Бали<input inputMode="decimal" value={i.points} onChange={e=>item(i.id,{points:e.target.value})}/></Field>
      <details><summary>Розширені налаштування</summary><label><input type="checkbox" checked={i.critical} onChange={e=>item(i.id,{critical:e.target.checked})}/> Підвищений пріоритет перевірки</label><Hint>Невизначена критична вимога підвищує пріоритет перевірки, а не змінює бали.</Hint><Field>Група незалежних доказів<input maxLength={128} value={i.distinctEvidenceGroup} onChange={e=>item(i.id,{distinctEvidenceGroup:e.target.value})}/></Field></details>
    </Panel>)}
    <Row style={{marginTop:12}}><Action type="button" $secondary disabled={c.items.length>=maxItems} onClick={()=>setC({...c,items:[...c.items,newItem()]})}>+ Додати вимогу</Action><b>{points(criterionTotal(c))} б.</b></Row>
    <Row style={{marginTop:16}}><Action type="button" $secondary onClick={onCancel}>Скасувати</Action><Action type="button" disabled={!validCriterion(c)||c.items.length>maxItems} onClick={()=>onSave(c)}>Зберегти критерій</Action></Row>
  </Dialog>;
}
export function RubricReadOnly({definition, showQuestion=false}:{definition:AtomicRubricDefinition;showQuestion?:boolean}) {
  return <Panel><h3>Рубрика · {definition.maxScore} б.</h3>{showQuestion&&<MarkdownPreview text={definition.question}/>}
    {definition.criteria.map(c=><Panel key={c.id}><strong>{c.title} · {(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</strong>{c.items.map(i=><div key={i.id}><Row><span style={{flex:1}}>{i.requirement}</span><b>{(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)*i.points/c.maxScore).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</b></Row><Hint>{i.evidenceRule}{i.critical?' · Підвищений пріоритет перевірки':''}</Hint></div>)}</Panel>)}
  </Panel>;
}
