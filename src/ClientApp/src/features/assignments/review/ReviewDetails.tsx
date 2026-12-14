import styled from 'styled-components';
import {Action, Field, Hint, Panel, Row} from '../setup/SetupStyles.ts';
import type {AtomicEvaluationResult, AtomicJudgment} from '../../../types/AtomicReviewTypes.ts';
import {emptyDecision, evidenceReferences, needsNote, physicalPages, stateLabel, supported,
  type Decision, type ReviewItem, type ReviewModel} from './reviewState.ts';

export const Score = styled.strong`font-size: 1.375rem; color: ${p=>p.theme.colors.gray[800]}; font-variant-numeric: tabular-nums;`;
export const formatPoints = (value: number) => new Intl.NumberFormat('uk-UA',{maximumFractionDigits:8}).format(value);
const numberOrDash = (value: number|null|undefined) => value == null ? '—' : formatPoints(value);
const Excerpt = styled.blockquote`
  margin: 0; padding: .65rem .75rem; border-left: 3px solid ${p=>p.theme.colors.gray[300]};
  background: ${p=>p.theme.colors.gray[50]}; white-space: pre-wrap; overflow-wrap: anywhere;
  max-height: 14rem; overflow: auto; font-size: .875rem;
`;
const ItemPanel = styled(Panel)`gap: .75rem; overflow-wrap: anywhere;`;
const Suggestion = styled.div`
  background: ${p=>p.theme.colors.gray[50]}; padding: .75rem; border-radius: 4px; display: flex;
  flex-direction: column; gap: .4rem; white-space: pre-wrap;
`;
const InlineText = styled.p`margin: 0; white-space: pre-wrap; overflow-wrap: anywhere;`;
const Details = styled.details`
  min-width: 0; font-size: .875rem; overflow-wrap: anywhere;
  summary { cursor: pointer; color: ${p=>p.theme.colors.primary}; font-weight: 500; }
  &[open] > summary { margin-bottom: .65rem; }
`;
const EvidenceLink = styled.button`
  border: 0; background: none; padding: .2rem .25rem; color: ${p=>p.theme.colors.primary};
  font: inherit; cursor: pointer; text-decoration: underline;
`;

function Evidence({judgment, model, pageCount, onPage}: {judgment: AtomicJudgment; model: ReviewModel; pageCount: number; onPage: (page:number)=>void}) {
  const refs = evidenceReferences(judgment,model.evidence);
  return <div style={{display:'flex',flexDirection:'column',gap:'.5rem'}}>
    {refs.length===0 && <Hint>ШІ не навів фрагментів для цієї вимоги. Перевірте оригінал документа.</Hint>}
    {refs.map(({id,fragment})=>fragment ? <div key={id}>
      <Excerpt>{fragment.text}</Excerpt>
      <Row>
        <Hint as="span">{id} · витяг із документа</Hint>
        {physicalPages(fragment,pageCount).length ? physicalPages(fragment,pageCount).map(page=><EvidenceLink key={page} type="button" onClick={()=>onPage(page)}>Сторінка {page} ↗</EvidenceLink>) : <Hint as="span">Сторінка невідома</Hint>}
      </Row>
    </div> : <Hint key={id}>Посилання {id} не вдалося підтвердити. Перегляньте оригінал.</Hint>)}
    {judgment.distinctProof && <Details><summary>Окреме підтвердження вимоги</summary>
      <Excerpt>{judgment.distinctProof.text}</Excerpt>
      <Hint>{judgment.distinctProof.evidenceId} · {judgment.distinctProof.referenceResolved?'Посилання знайдено (не гарантує правильності)':'Посилання не підтверджено'}</Hint>
    </Details>}
  </div>;
}
export function RequirementReview({item,model,pageCount,decision=emptyDecision,readOnly,disabled,onChange,onPage}: {
  item: ReviewItem; model: ReviewModel; pageCount: number; decision?: Decision; readOnly: boolean; disabled: boolean;
  onChange: (decision:Decision)=>void; onPage: (page:number)=>void;
}) {
  const {definition,verified,initial,verifier,credit} = item;
  const suggested=supported(verified.effectiveState)?credit:0;
  const mandatoryNote=needsNote(item,decision.awardCredit);
  return <ItemPanel id={`requirement-${definition.id}`}>
    <Row style={{justifyContent:'space-between',alignItems:'start'}}>
      <strong style={{flex:'1 1 14rem'}}>{definition.requirement}</strong><strong>{formatPoints(credit)} б.</strong>
    </Row>
    <Details><summary>Умова зарахування</summary><InlineText>{definition.evidenceRule}</InlineText>
      {definition.points!==credit && <Hint>Бали в критерії: {formatPoints(definition.points)}. У загальній оцінці враховано вагу критерію.</Hint>}
      {definition.critical && <Hint>Критична вимога</Hint>}
    </Details>
    <Suggestion>
      <Row><strong>Оцінка ШІ: {formatPoints(suggested)} / {formatPoints(credit)}</strong><Hint as="span">{stateLabel(verified.effectiveState)}</Hint></Row>
      <InlineText>{verified.judgment.explanation}</InlineText>
      {item.disputed && <Hint>Первинний висновок і додаткова перевірка не дали узгодженого підтвердження. Потрібне рішення викладача.</Hint>}
      {verified.issue && <Hint>Виявлено проблему з підтвердженням вимоги. Деталі наведено нижче.</Hint>}
    </Suggestion>
    <strong>Фрагменти, на які посилається ШІ</strong>
    <Evidence judgment={verified.judgment} model={model} pageCount={pageCount} onPage={onPage}/>
    <Details><summary>Деталі оцінювання E1 / E2</summary>
      <Panel>
        <strong>E1 · {stateLabel(initial.effectiveState)}</strong>
        <InlineText>{initial.judgment.explanation}</InlineText>
        <Evidence judgment={initial.judgment} model={model} pageCount={pageCount} onPage={onPage}/>
        {verifier ? <><strong>Додаткова перевірка · {stateLabel(verifier.state)}</strong><InlineText>{verifier.explanation}</InlineText>
          <Evidence judgment={verifier} model={model} pageCount={pageCount} onPage={onPage}/></> : <Hint>Окремий висновок перевірки для цієї вимоги відсутній.</Hint>}
        <strong>E2 · {stateLabel(verified.effectiveState)}</strong>
        <Hint>Стан вихідного судження: {verified.judgment.state} · ефективний стан: {verified.effectiveState}</Hint>
        {verified.issue && <Hint>Код проблеми: {verified.issue}</Hint>}
        <Hint>Невизначеність: {numberOrDash(verified.uncertainty)} · семантична: {numberOrDash(verified.semanticUncertainty)} · вилучення: {numberOrDash(verified.extractionUncertainty)}</Hint>
        {verified.factors.length>0 && <Hint>Фактори: {verified.factors.join(', ')}</Hint>}
      </Panel>
    </Details>
    {readOnly ? <div><strong>Бали викладача: {decision.awardCredit===null?'—':formatPoints(decision.awardCredit?credit:0)} / {formatPoints(credit)}</strong>
      {decision.note && <InlineText>{decision.note}</InlineText>}</div> : <>
      <Field>Бали викладача
        <select disabled={disabled} value={decision.awardCredit===null?'':decision.awardCredit?'full':'zero'}
          onChange={e=>onChange({...decision,awardCredit:e.target.value===''?null:e.target.value==='full'})}>
          <option value="">Оберіть бали</option><option value="zero">0 / {formatPoints(credit)}</option><option value="full">{formatPoints(credit)} / {formatPoints(credit)}</option>
        </select>
      </Field>
      <Field>Обґрунтування {mandatoryNote?'(обов’язково)':'(необов’язково)'}
        <textarea rows={2} maxLength={1000} disabled={disabled} value={decision.note} onChange={e=>onChange({...decision,note:e.target.value})}/>
      </Field>
      {decision.awardCredit!==null && mandatoryNote && !decision.note.trim() && <Hint>Додайте обґрунтування, щоб завершити перевірку вимоги.</Hint>}
    </>}
  </ItemPanel>;
}

export function ExtractionWarnings({result}: {result: AtomicEvaluationResult}) {
  const extraction=result.extraction;
  if (!extraction || (!extraction.warnings.length && !extraction.hasFailure && extraction.status.toLowerCase()==='complete')) return null;
  return <Panel><strong>Зауваження до вилучення документа</strong><Hint>Стан: {extraction.status}. Витяги можуть не відображати весь зміст оригіналу.</Hint>
    {extraction.warnings.map((warning,index)=><InlineText key={index}>{warning}</InlineText>)}
  </Panel>;
}
export function ReviewDiagnostics({result}: {result: AtomicEvaluationResult}) {
  const {initial,verified,verification,extraction,modelCalls,job,rubric}=result;
  return <Panel><Details><summary>Технічні деталі оцінювання</summary>
    <Hint>Індикатори ризику — евристичні, не ймовірності помилки. E2 — об’єднаний результат, а не окреме повторне оцінювання всієї роботи.</Hint>
    <p><strong>Виконання</strong></p><Hint>Модель: {job.model} · провайдер: {job.provider} · ліміт токенів: {job.maxTokens} · бюджет рекомендацій: {job.reviewBudget}</Hint>
    {[initial,verified].map((pass,index)=>pass && <div key={index}>
      <p><strong>{index===0?'E1':'E2'} · {pass.methodVersion}</strong></p>
      <Hint>Ризик: {numberOrDash(pass.riskIndicator)} · ризик доказів: {numberOrDash(pass.evidenceRiskIndicator)} · невизначені бали: {numberOrDash(pass.unresolvedCredit)} · умовна верхня межа: {numberOrDash(pass.conditionalUpperScore)} · {numberOrDash(pass.latencyMs)} мс</Hint>
      {pass.criteria.map(c=><Details key={c.id}><summary>{rubric?.definition.criteria.find(d=>d.id===c.id)?.title??c.id}</summary>
        <Hint>Бали критерію: {formatPoints(c.confirmedPoints)} / {formatPoints(c.maxScore)} · невизначено: {formatPoints(c.unresolvedPoints)}</Hint>
        {c.risk && <Hint>Індикатор: {numberOrDash(c.risk.indicator)} · внесок: {numberOrDash(c.risk.contribution)} · невизначений зважений кредит: {numberOrDash(c.risk.unresolvedCredit)} · критичний конфлікт: {c.risk.hasCriticalConflict?'так':'ні'} · фактори: {c.risk.factors.join(', ')}</Hint>}
      </Details>)}
      {pass.reviewPlan && <Details><summary>Рекомендації перевірки · {pass.reviewPlan.policyVersion}</summary>
        <Hint>Бюджет: {pass.reviewPlan.requestedBudget} · рекомендовано: {pass.reviewPlan.recommendedCount} · обов’язкових: {pass.reviewPlan.mandatoryCount} · перевищення бюджету: {pass.reviewPlan.budgetExceeded?'так':'ні'}</Hint>
        {pass.reviewPlan.decisions.map(d=><Hint key={d.criterionId}>{rubric?.definition.criteria.find(c=>c.id===d.criterionId)?.title??d.criterionId}: {d.reason} · {numberOrDash(d.priority)}</Hint>)}
      </Details>}
    </div>)}
    {verification && <Details><summary>Додаткова перевірка · {verification.status}</summary>
      <Hint>Виклики: {verification.invocations} · контекст: {verification.contextMode} ({verification.contextReason}) · {numberOrDash(verification.latencyMs)} мс · вичерпано бюджет: {verification.budgetExhausted?'так':'ні'}</Hint>
      <Hint>Узгоджено: {verification.agreedItemIds.length} · розбіжності: {verification.disputedItemIds.length} · не вибрано: {verification.unselectedItemIds.length}</Hint>
      {verification.selectedItems.map(s=><Hint key={s.itemId}>{rubric?.definition.criteria.flatMap(c=>c.items).find(i=>i.id===s.itemId)?.requirement??s.itemId}: {s.reason} · {numberOrDash(s.priority)}</Hint>)}
      <Hint>Фрагменти контексту: {verification.contextFragmentIds.join(', ')||'—'}</Hint>
    </Details>}
    {extraction && <Details><summary>Вилучення та походження доказів</summary>
      <Hint>{extraction.extractionProfile} · {extraction.evidenceFormat} · {extraction.mode} · {extraction.format} · {extraction.status} · {extraction.pageCount} стор.</Hint>
      <Hint>Snapshot: {extraction.snapshotId}</Hint><Hint>Source SHA-256: {extraction.sourceSha256}</Hint><Hint>Context SHA-256: {extraction.contextSha256??'—'}</Hint>
    </Details>}
    {modelCalls.length>0 && <Details><summary>Модельні виклики ({modelCalls.length})</summary>
      {modelCalls.map((call,index)=><Panel key={index}><strong>{call.prompt}</strong><Hint>{call.model} · {call.provider} · запитано: {call.requestedModel}</Hint>
        <Hint>Запити: {call.requests} · HTTP: {call.httpStatus} · завершення: {call.finishReason} · токени: {numberOrDash(call.promptTokens)} + {numberOrDash(call.completionTokens)} (усього {numberOrDash(call.totalTokens)}) · вартість USD: {numberOrDash(call.costUsd)} · затримка: {numberOrDash(call.latencyMs)} мс</Hint>
        <Hint>Порівнюваний транспорт: {call.transportComparable?'так':'ні'} · SHA-256: {call.promptSha256}</Hint></Panel>)}
    </Details>}
    <Hint>Рубрика SHA-256: {rubric?.definitionSha256??'—'} · semantic SHA-256: {result.semanticRubricSha256??'—'}</Hint>
  </Details></Panel>;
}

export function PdfPageControls({page,pageCount,onPage}: {page:number;pageCount:number;onPage:(page:number)=>void}) {
  return <Row style={{justifyContent:'space-between'}}>
    <Action type="button" $secondary disabled={page<=1} onClick={()=>onPage(page-1)}>←</Action>
    <Hint as="span">Сторінка {page}{pageCount>0?` / ${pageCount}`:''}</Hint>
    <Action type="button" $secondary disabled={pageCount<=0||page>=pageCount} onClick={()=>onPage(page+1)}>→</Action>
  </Row>;
}
