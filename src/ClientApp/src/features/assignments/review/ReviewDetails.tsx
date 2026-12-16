import styled from 'styled-components';
import {Action, Field, Hint, Panel, Row} from '../setup/SetupStyles.ts';
import type {AtomicEvaluationResult, AtomicJudgment} from '../../../types/AtomicReviewTypes.ts';
import {emptyDecision, enteredPoints, evidenceReferences, needsNote, physicalPages, stateLabel, supported,
  type Decision, type ReviewItem, type ReviewModel} from './reviewState.ts';

export const Score = styled.strong`font-size: 1.375rem; color: ${p=>p.theme.colors.gray[800]}; font-variant-numeric: tabular-nums;`;
export const formatPoints = (value: number) => new Intl.NumberFormat('uk-UA',{maximumFractionDigits:8}).format(value);
const numberOrDash = (value: number|null|undefined) => value == null ? '—' : formatPoints(value);
const Excerpt = styled.blockquote`
  margin: 0; padding: .6rem .75rem; border-inline-start: 3px solid ${p=>p.theme.colors.gray[300]};
  background: ${p=>p.theme.colors.gray[50]}; white-space: pre-wrap; overflow-wrap: anywhere;
  max-height: 11rem; overflow: auto; font-size: .875rem;
`;
const ItemPanel = styled(Panel)`gap: .75rem; overflow-wrap: anywhere;`;
const RequirementHeading = styled.h4`margin: 0; font-size: 1rem; line-height: 1.4; font-weight: 600;`;
const ResultLine = styled(Row)`
  gap: .4rem .65rem; padding: .5rem .65rem; border-radius: 4px;
  background: ${p=>p.theme.colors.gray[50]}; font-size: .875rem;
`;
const JudgmentState = styled.span<{$state: string}>`
  padding: .125rem .4rem; border-radius: 4px; border: 1px solid currentColor;
  color: ${p=>supported(p.$state) ? p.theme.colors.successHover :
    p.$state.toLowerCase()==='contradicted' ? p.theme.colors.dangerHover : p.theme.colors.gray[700]};
`;
const InlineText = styled.p`margin: 0; white-space: pre-wrap; overflow-wrap: anywhere;`;
const Details = styled.details`
  min-width: 0; font-size: .875rem; overflow-wrap: anywhere;
  summary { cursor: pointer; color: ${p=>p.theme.colors.primary}; font-weight: 500; }
  &[open] > summary { margin-bottom: .65rem; }
`;
const EvidenceLink = styled.button`
  border: 1px solid ${p=>p.theme.colors.gray[300]}; background: ${p=>p.theme.colors.white};
  border-radius: 4px; padding: .15rem .45rem; color: ${p=>p.theme.colors.primary};
  font: inherit; cursor: pointer;
  &:hover { text-decoration: underline; }
`;
const EvidenceSection = styled.section`
  display: grid; gap: .35rem; border-inline-start: 3px solid ${p=>p.theme.colors.primary};
  padding-inline-start: .65rem; font-size: .875rem;
  ${Row} { gap: .35rem; }
`;
const EvidenceList = styled.ul`
  list-style: none; display: grid; gap: .55rem;
  li { display: grid; gap: .2rem; }
`;
const Reasoning = styled.div`
  display: grid; gap: .6rem;
  > * + * { border-top: 1px solid ${p=>p.theme.colors.gray[100]}; padding-top: .45rem; }
`;
const ReasoningStage = styled.div`display: grid; gap: .35rem;`;
const TeacherFields = styled.div`
  display: grid; gap: .75rem;
  padding-top: .7rem; border-top: 1px solid ${p=>p.theme.colors.gray[100]};
  font-size: .875rem;
  ${Field} { min-width: 0; gap: .25rem; }
`;
const TeacherScoreField = styled(Field)`
  flex-flow: row wrap;
  align-items: center;

  > span { display: inline-flex; align-items: center; gap: .35rem; margin-inline-start: auto; }
  input {
    width: 5.5rem;
    padding-block: .2rem;
    line-height: 1.25;
    font-variant-numeric: tabular-nums;
  }
`;

function PdfPageLinks({pages,onPage}: {pages: number[]; onPage: (page: number)=>void}) {
  return <>{pages.map(page=><EvidenceLink key={page} type="button" onClick={()=>onPage(page)}>Сторінка {page} ↗</EvidenceLink>)}</>;
}

function Evidence({judgment, stage, model, pageCount, onPage}: {
  judgment: AtomicJudgment; stage: string; model: ReviewModel; pageCount: number; onPage: (page:number)=>void;
}) {
  const refs = evidenceReferences(judgment,model.evidence);
  const {distinctProof} = judgment;
  const linked = refs.flatMap(({id,fragment})=>fragment ? [{id,fragment,pages:physicalPages(fragment,pageCount)}] : []);
  const missing = refs.length - linked.length;
  const unlocated = linked.filter(ref=>!ref.pages.length).length;
  return <EvidenceSection>
    <strong>Джерела в PDF · {stage}</strong>
    {!refs.length && !distinctProof && <Hint>Джерела для цієї вимоги відсутні.</Hint>}
    {missing>0 && <Hint>Непідтверджені посилання: {missing}</Hint>}
    {unlocated>0 && <Hint>Фрагменти без номера сторінки: {unlocated}</Hint>}
    {(refs.length>0 || distinctProof) && <Details>
      <summary>Цитовані фрагменти{refs.length>0 && ` (${refs.length})`}</summary>
      <EvidenceList>
        {linked.map(({id,fragment,pages: fragmentPages})=><li key={id}>
          <Row><Hint as="span">{id}</Hint>
            {fragmentPages.length ? <PdfPageLinks pages={fragmentPages} onPage={onPage}/> : <Hint as="span">Сторінка невідома</Hint>}
          </Row>
          <Excerpt>{fragment.text}</Excerpt>
        </li>)}
        {refs.filter(ref=>!ref.fragment).map(({id})=><li key={id}><Hint>Посилання {id} не вдалося підтвердити.</Hint></li>)}
        {distinctProof && <li>
          <strong>Окреме підтвердження вимоги</strong>
          <Excerpt>{distinctProof.text}</Excerpt>
          <Hint>{distinctProof.evidenceId} · {distinctProof.referenceResolved?'Джерело знайдено':'Посилання не підтверджено'}</Hint>
        </li>}
      </EvidenceList>
    </Details>}
  </EvidenceSection>;
}

export function RequirementReview({item,model,pageCount,decision=emptyDecision,readOnly,disabled,onChange,onPage}: {
  item: ReviewItem; model: ReviewModel; pageCount: number; decision?: Decision; readOnly: boolean; disabled: boolean;
  onChange: (decision:Decision)=>void; onPage: (page:number)=>void;
}) {
  const {definition,verified,initial,verifier,credit} = item;
  const suggested=supported(verified?.effectiveState ?? '')?credit:0;
  const points=enteredPoints(decision.points,credit);
  const invalidPoints=decision.points.trim()!=='' && points===null;
  const maximumLabel=String(credit).replace('.', ',');
  const mandatoryNote=needsNote(item,points);
  return <ItemPanel id={`requirement-${definition.id}`}>
    <RequirementHeading>{definition.requirement}</RequirementHeading>
    {initial && verified && <>
    <ResultLine>
      <strong>Рекомендація ШІ · E2 {formatPoints(suggested)} / {formatPoints(credit)} б.</strong>
      <JudgmentState $state={verified.effectiveState}>{stateLabel(verified.effectiveState)}</JudgmentState>
    </ResultLine>
    {item.disputed && <Hint>Розбіжність між E1 і додатковою перевіркою.</Hint>}
    {verified.issue && <Hint>Є зауваження до доказів. Деталі в поясненні ШІ.</Hint>}
    <Details><summary>Пояснення ШІ та порівняння E1 / E2</summary>
      <Reasoning>
        <ReasoningStage>
          <strong>E2 · {stateLabel(verified.effectiveState)}</strong>
          <InlineText>{verified.judgment.explanation}</InlineText>
          {verified.issue && <Hint>Код проблеми: {verified.issue}</Hint>}
          <Hint>Стан судження: {verified.judgment.state} · Невизначеність: {numberOrDash(verified.uncertainty)} · Семантична: {numberOrDash(verified.semanticUncertainty)} · Вилучення: {numberOrDash(verified.extractionUncertainty)}</Hint>
          {verified.factors.length>0 && <Hint>Фактори: {verified.factors.join(', ')}</Hint>}
          <Evidence judgment={verified.judgment} stage="E2" model={model} pageCount={pageCount} onPage={onPage}/>
        </ReasoningStage>
        <ReasoningStage>
          <strong>E1 · {stateLabel(initial.effectiveState)}</strong>
          <InlineText>{initial.judgment.explanation}</InlineText>
          <Evidence judgment={initial.judgment} stage="E1" model={model} pageCount={pageCount} onPage={onPage}/>
        </ReasoningStage>
        {verifier ? <Details><summary>Додаткова перевірка · {stateLabel(verifier.state)}</summary>
          <InlineText>{verifier.explanation}</InlineText>
          <Evidence judgment={verifier} stage="додаткова перевірка" model={model} pageCount={pageCount} onPage={onPage}/>
        </Details> : <Hint>Окремий висновок додаткової перевірки відсутній.</Hint>}
      </Reasoning>
    </Details>
    </>}
    <Details><summary>Умова зарахування</summary>
      <InlineText>{definition.evidenceRule}</InlineText>
      {definition.points!==credit && <Hint>Бали в критерії: {formatPoints(definition.points)}. У загальній оцінці враховано вагу критерію.</Hint>}
      {definition.critical && <Hint>Критична вимога</Hint>}
    </Details>
    {readOnly ? <div><strong>Бали викладача: {numberOrDash(points)} / {formatPoints(credit)}</strong>
      {decision.note && <InlineText>{decision.note}</InlineText>}</div> : <TeacherFields>
      <div>
        <TeacherScoreField>Бали викладача
          <span>
            <input type="number" inputMode="decimal" min={0} max={credit} step="any"
              disabled={disabled} value={decision.points}
              aria-invalid={invalidPoints} aria-describedby={invalidPoints ? `points-error-${definition.id}` : undefined}
              onChange={e=>onChange({...decision,points:e.target.value})}/>
            <span aria-hidden="true">/ {maximumLabel}</span>
          </span>
        </TeacherScoreField>
        {invalidPoints && <Hint id={`points-error-${definition.id}`}>Введіть число від 0 до {maximumLabel}.</Hint>}
      </div>
      <div>
        <Field>Обґрунтування {mandatoryNote?'(обов’язково)':'(необов’язково)'}
          <textarea rows={2} maxLength={1000} disabled={disabled} value={decision.note} onChange={e=>onChange({...decision,note:e.target.value})}/>
        </Field>
        {points!==null && mandatoryNote && !decision.note.trim() && <Hint>Додайте обґрунтування, щоб завершити перевірку вимоги.</Hint>}
      </div>
    </TeacherFields>}
  </ItemPanel>;
}

const ExtractionNotice = styled(Panel)<{$failed: boolean}>`
  gap: .55rem;
  background: ${p=>p.$failed ? '#fef2f2' : '#fffbeb'};
  border-color: ${p=>p.$failed ? '#fecaca' : '#fcd34d'};
  border-inline-start: 4px solid ${p=>p.$failed ? p.theme.colors.danger : '#b45309'};
  color: ${p=>p.$failed ? '#7f1d1d' : '#78350f'};

  h3 { margin: 0; font-size: 1rem; }
  p, ul { margin: 0; font-size: .875rem; }
  ul { padding-inline-start: 1.25rem; }
  li + li { margin-top: .25rem; }
  ${Details} > summary { color: inherit; }
`;
const extractionWarningTypes = [
  {label:'Зображення або діаграми потребують перевірки',
    pattern:/^PDF page (\d+) contains images that were not interpreted\.$/},
  {label:'Текст сторінки недоступний для вилучення',
    pattern:/^PDF page (\d+) (?:contains no extractable text;|has no usable text after removing repeated page furniture;)/},
  {label:'Під час вилучення не вдалося повністю відтворити таблиці',
    pattern:/^PDF(?: page (\d+))?: table reconstruction incomplete \(/},
];

export function ExtractionWarnings({result,onPage}: {result: AtomicEvaluationResult; onPage?: (page: number)=>void}) {
  const extraction = result.extraction;
  if (!extraction) return null;
  const status = extraction.status.toLowerCase();
  const failed = extraction.hasFailure || status==='unreadable';
  const warnings = [...new Set(extraction.warnings)];
  if (!failed && status==='complete' && !warnings.length) return null;

  const issues = extractionWarningTypes.flatMap(({label,pattern})=>{
    const matches = warnings.map(warning=>pattern.exec(warning)).filter(match=>match!==null);
    if (!matches.length) return [];
    const pages = [...new Set(matches.map(match=>Number(match[1]))
      .filter(page=>Number.isSafeInteger(page) && page>0 && page<=extraction.pageCount))].sort((a,b)=>a-b);
    return [{label,pages}];
  });
  const title = failed ? 'Не вдалося вилучити вміст PDF' :
    status==='partial' ? 'Вміст PDF вилучено частково' : 'Зауваження до вилучення PDF';

  return <ExtractionNotice $failed={failed} as="aside" aria-label={title}>
    <h3>{title}</h3>
    <p>{failed ? 'Перегляньте оригінал PDF, щоб перевірити роботу вручну.' :
      'Частина матеріалів могла не потрапити до доказів ШІ. Якщо від них залежить бал, перевірте оригінал PDF.'}</p>
    {issues.length>0 && <ul>{issues.map(({label,pages})=><li key={label}>
      <Row><strong>{label}</strong>
        {pages.length>0 && (onPage ? <PdfPageLinks pages={pages} onPage={onPage}/> :
          <span>· Сторінки: {pages.join(', ')}</span>)}
      </Row>
    </li>)}</ul>}
    {warnings.length>0 && <Details>
      <summary>Технічні повідомлення ({warnings.length})</summary>
      <ul>{warnings.map(warning=><li key={warning}>{warning}</li>)}</ul>
    </Details>}
  </ExtractionNotice>;
}
const Diagnostics = styled(Details)`
  container-type: inline-size;
  font-size: 1rem;
  line-height: 1.5;
  > summary { color: ${p=>p.theme.colors.gray[800]}; font-size: 1.125rem; font-weight: 600; }
  h3 { margin: 1rem 0 .5rem; font-size: 1rem; }
`;
const DiagnosticNote = styled.p`
  max-width: 72ch;
  color: ${p=>p.theme.colors.gray[700]};
  font-size: .9375rem;
  line-height: 1.55;
`;
const ScoreSummary = styled.div`
  margin: .75rem 0 1rem;

  > strong { display: block; margin-bottom: .25rem; font-weight: 600; }
`;
const DiagnosticsTable = styled.table`
  width: 100%; border-collapse: collapse; text-align: start;
  font-size: inherit; line-height: inherit;
  th, td {
    padding: .55rem .65rem;
    border-bottom: 1px solid ${p=>p.theme.colors.gray[100]};
    text-align: start; vertical-align: top;
  }
  th { background: ${p=>p.theme.colors.gray[50]}; font-weight: 500; }
  thead th:first-child { min-width: 6rem; }
`;
const ResultTable = styled(DiagnosticsTable)`
  table-layout: fixed;

  col:first-child { width: 10rem; }
  th, td { padding: .85rem 1rem; }
  tbody th {
    font-weight: 600;
    overflow-wrap: normal;
  }

  @container (max-width: 30rem) {
    colgroup { display: none; }
    &, tbody, tr, th, td { display: block; }
    th, td { padding: .65rem .5rem; }
    tbody th { width: auto; overflow-wrap: anywhere; }
  }
`;
const DiagnosticMetrics = styled.dl`
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 8rem), 1fr));
  gap: .45rem .85rem;
  max-width: 52rem;
  margin: 0;
  font-variant-numeric: tabular-nums;

  dt { color: ${p=>p.theme.colors.gray[700]}; font-size: .875rem; }
  dd { margin: 0; font-weight: 500; }
`;
const TableScroll = styled.div`overflow-x: auto; & > table { min-width: 33rem; }`;
const seconds = (milliseconds: number | null) => milliseconds === null ? '—' : `${formatPoints(milliseconds / 1000)} с`;
const DiagnosticList = styled.ul`
  list-style: none;
  margin: .35rem 0 0;
  padding: 0;

  > li { padding: .65rem 0; }
  > li + li { border-top: 1px solid ${p=>p.theme.colors.gray[100]}; }
  > li:last-child { padding-bottom: 0; }
  strong { display: block; max-width: 72ch; font-weight: 600; }
  dl { margin-top: .3rem; }
`;
const TraceDetails = styled(Details)`
  margin-top: .5rem;
  font-size: inherit;
  > summary { font-weight: 500; }
  dl { margin: .65rem 0 0; }
  dt { font-size: .9375rem; font-weight: 600; }
  dd { margin: .15rem 0 .65rem; color: ${p=>p.theme.colors.gray[700]}; overflow-wrap: anywhere; }
`;
const selectionReasons = new Map([
  ['credit_weighted', 'Відібрано з урахуванням балів і невизначеності'],
  ['critical_conflict', 'Потрібно уточнити критичну вимогу'],
  ['distinct_group_repair', 'Потрібно перевірити окремі докази для пов’язаних вимог'],
  ['supported_audit', 'Вибіркова перевірка вже підтвердженої вимоги'],
]);

export function ReviewDiagnostics({result}: {result: AtomicEvaluationResult}) {
  const {initial,verified,verification,extraction,modelCalls,job,rubric}=result;
  const plan = verified?.reviewPlan;
  const criteria = rubric?.definition.criteria ?? [];
  const requirements = new Map(criteria.flatMap(c=>c.items.map(i=>[i.id,i.requirement] as const)));
  const initialCredits = new Map(initial?.criteria.flatMap(c=>c.items.map(i=>[i.judgment.itemId,i.effectiveCredit] as const)));
  return <Panel>
    <Diagnostics>
      <summary>Технічні деталі оцінювання</summary>
      {initial && verified && <ScoreSummary>
        <strong>Первинний результат E1: {formatPoints(initial.candidateScore)}/{formatPoints(initial.maxScore)} · після перевірки E2: {formatPoints(verified.candidateScore)}/{formatPoints(verified.maxScore)}.</strong>
        <DiagnosticNote>Невизначені бали: {formatPoints(verified.unresolvedCredit)}. Умовна верхня межа: {formatPoints(verified.conditionalUpperScore)}. Індикатор ризику — евристика, не ймовірність помилки.</DiagnosticNote>
      </ScoreSummary>}
      <ResultTable aria-label="Деталі результату">
        <colgroup><col/><col/></colgroup>
        <tbody>
          {!modelCalls.length && <tr><th scope="row">Модель</th><td>{job.model} · {job.provider}</td></tr>}
          <tr><th scope="row">Вилучення</th><td>{extraction
            ? <>{extraction.mode.toUpperCase()} · {extraction.status} · {extraction.pageCount} стор. · {extraction.evidenceFormat}</>
            : '—'}</td></tr>
          <tr><th scope="row">Перевірка</th><td>{verification
            ? <>{verification.status} · виклики: {verification.invocations} · контекст: {verification.contextMode || '—'} · розбіжності: {verification.disputedItemIds.length} · не перевірено повторно: {verification.unselectedItemIds.length}</>
            : '—'}</td></tr>
          {plan && <tr><th scope="row">План перевірки</th><td>
            Бюджет: {plan.requestedBudget} · рекомендовано: {plan.recommendedCount} · обов’язкових: {plan.mandatoryCount}
            {plan.budgetExceeded && ' · бюджет перевищено'}
          </td></tr>}
          {verification && <tr><th scope="row">Вибрані вимоги</th><td>{verification.selectedItems.length ? <>
            <DiagnosticNote>Пріоритет відбору після E1 дорівнює максимальним балам вимоги в загальній оцінці, помноженим на невизначеність до перевірки.</DiagnosticNote>
            <DiagnosticList>{verification.selectedItems.map(item=>{
              const credit = initialCredits.get(item.itemId);
              return <li key={item.itemId}>
                <strong>{requirements.get(item.itemId) ?? item.itemId}</strong>
                <DiagnosticNote>{selectionReasons.get(item.reason) ?? 'Причина відбору не уточнена'}</DiagnosticNote>
                <DiagnosticMetrics>
                  {credit !== undefined && <div><dt>Максимум у загальній оцінці</dt><dd>{formatPoints(credit)} б.</dd></div>}
                  <div><dt>Пріоритет відбору</dt><dd>{formatPoints(item.priority)}</dd></div>
                </DiagnosticMetrics>
              </li>;
            })}</DiagnosticList>
          </> : 'Вимог для додаткової перевірки не відібрано.'}</td></tr>}
          {verified && <tr><th scope="row">Критерії</th><td>
            <DiagnosticNote>Бали E2 наведено за шкалою кожного критерію. Індекс від 0 до 1 враховує вагу вимог усередині критерію. Вищий індекс означає більшу невизначеність.</DiagnosticNote>
            <DiagnosticList>{verified.criteria.map(c=><li key={c.id}>
              <strong>{criteria.find(definition=>definition.id===c.id)?.title ?? c.id}</strong>
              <DiagnosticMetrics>
                <div><dt>Підтверджено E2</dt><dd>{formatPoints(c.confirmedPoints)} / {formatPoints(c.maxScore)} б.</dd></div>
                <div><dt>Невизначені бали</dt><dd>{formatPoints(c.unresolvedPoints)}</dd></div>
                <div><dt>Індекс невизначеності</dt><dd>{numberOrDash(c.risk?.indicator)}</dd></div>
              </DiagnosticMetrics>
            </li>)}</DiagnosticList>
          </td></tr>}
          <tr><th scope="row">Рубрика / контекст</th><td>
            <DiagnosticNote>Запис оцінювання посилається на конкретну опубліковану версію рубрики. Контекст — текст, підготовлений із документа для оцінювання.</DiagnosticNote>
            <TraceDetails>
              <summary>Ідентифікатори та контрольні суми</summary>
              <DiagnosticNote>Контрольні суми SHA-256 дають змогу перевірити, чи збігаються збережені дані з даними цього запуску.</DiagnosticNote>
              <dl>
                <dt>Ідентифікатор опублікованої версії рубрики</dt><dd>{rubric?.id ?? job.rubricVersionId}</dd>
                {rubric && <><dt>Збережене визначення рубрики, включно з питанням і назвами критеріїв · SHA-256</dt><dd>{rubric.definitionSha256}</dd></>}
                {result.semanticRubricSha256 && <><dt>Рубрика у форматі сервісу оцінювання · SHA-256</dt><dd>{result.semanticRubricSha256}</dd></>}
                {extraction && <>
                  <dt>Ідентифікатор збереженого результату вилучення</dt><dd>{extraction.snapshotId}</dd>
                  <dt>Вихідний PDF · SHA-256</dt><dd>{extraction.sourceSha256}</dd>
                  <dt>Текст, переданий на оцінювання · SHA-256</dt><dd>{extraction.contextSha256 ?? '—'}</dd>
                </>}
              </dl>
            </TraceDetails>
          </td></tr>
        </tbody>
      </ResultTable>
      <h3>Виклики моделей</h3>
      <TableScroll>
        <DiagnosticsTable aria-label="Виклики моделей">
          <thead><tr><th scope="col">Етап</th><th scope="col">Модель</th><th scope="col">Токени</th><th scope="col">Вартість</th><th scope="col">Час</th></tr></thead>
          <tbody>
            {modelCalls.map((call,index)=><tr key={index}>
              <td>{call.prompt==='EvaluateAtomicRubric' ? 'E1' : 'Верифікатор'}</td>
              <td>{call.model || call.requestedModel || '—'}{call.provider && <Hint>{call.provider}</Hint>}</td>
              <td>{numberOrDash(call.totalTokens)}</td>
              <td>{call.costUsd===null ? '—' : `${formatPoints(call.costUsd)} USD`}</td>
              <td>{seconds(call.latencyMs)}</td>
            </tr>)}
            {modelCalls.length===0 && <tr><td colSpan={5}>Дані про виклики відсутні.</td></tr>}
          </tbody>
        </DiagnosticsTable>
      </TableScroll>
    </Diagnostics>
  </Panel>;
}

export function PdfPageControls({page,pageCount,onPage}: {page:number;pageCount:number;onPage:(page:number)=>void}) {
  return <Row style={{justifyContent:'space-between'}}>
    <Action type="button" $secondary disabled={page<=1} onClick={()=>onPage(page-1)}>←</Action>
    <Hint as="span">Сторінка {page}{pageCount>0?` / ${pageCount}`:''}</Hint>
    <Action type="button" $secondary disabled={pageCount<=0||page>=pageCount} onClick={()=>onPage(page+1)}>→</Action>
  </Row>;
}
