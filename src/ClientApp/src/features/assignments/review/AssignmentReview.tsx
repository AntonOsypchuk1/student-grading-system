import {useRef,useState,type ReactNode} from 'react';
import {Link,useParams} from 'react-router-dom';
import {useQuery,useQueryClient} from '@tanstack/react-query';
import axios from 'axios';
import styled from 'styled-components';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useCoursesByTeacher} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {useDocuments} from '../../../hooks/useDocuments.ts';
import {getDocumentEvaluation,getAtomicResult,getAtomicReview,finalizeAtomicReview,startAtomicEvaluation,rerunAtomicEvaluation,cancelAtomicJob} from '../../../api/apiEndpoints/AtomicEvaluationApi.ts';
import {listRubrics} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {Modal} from '../../../components/shared/Modal.tsx';
import {AssignmentPage,AssignmentPageHeader,Action,Panel,Row,Field,Hint,ErrorText} from '../setup/SetupStyles.ts';
import {PdfPreview} from '../sub/PdfPreview.tsx';
import {assignmentGroupIds,type AssignmentDto} from '../../../types/AssignmentTypes.ts';
import type {AtomicEvaluationJob} from '../../../types/AtomicEvaluationTypes.ts';
import type {AtomicEvaluationResult,AtomicPublishedReview} from '../../../types/AtomicReviewTypes.ts';
import {buildSubmissionRows,isActiveJob,canCancelJob,jobStatuses,publishedLegacyGrade,rowStatus,type SubmissionRow} from '../evaluation/evaluationState.ts';
import {buildReviewModel,buildReviewCommand,decisionComplete,emptyDecision,publishedDecisions,reviewProgress,
  type Decisions,type ReviewModel} from './reviewState.ts';
import {ExtractionWarnings,formatPoints,PdfPageControls,RequirementReview,ReviewDiagnostics,Score} from './ReviewDetails.tsx';

const Split = styled.div`
  display: grid; grid-template-columns: minmax(0,1fr) minmax(0,1fr); align-items:start; gap:1rem;
  @media(max-width:1000px){grid-template-columns:minmax(0,1fr);}
`;
const DocumentPane = styled(Panel)`position:sticky; top:0; min-width:0; @media(max-width:1000px){position:static;}`;
const ReviewPane = styled.div`min-width:0; display:flex; flex-direction:column; gap:.75rem;`;
const ScoreGrid = styled.div`display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,9rem),1fr));gap:.75rem;`;
const CriterionNav = styled.div`display:flex;gap:.5rem;flex-wrap:wrap;`;
const CriterionButton = styled(Action)<{$active:boolean}>`
  border-color:${p=>p.$active?p.theme.colors.primary:p.theme.colors.gray[300]};
  color:${p=>p.$active?p.theme.colors.primary:p.theme.colors.gray[800]};
  text-align:start; max-width:100%; overflow-wrap:anywhere;
`;
const Progress = styled.progress`width:100%;height:.5rem;accent-color:${p=>p.theme.colors.primary};`;
const date = (value:string) => new Date(value).toLocaleString('uk-UA');
const isJobFor = (job:AtomicEvaluationJob,assignmentId:string,documentId:string) => job.assignmentId===assignmentId&&job.documentId===documentId;

function SubmissionPanels({documentId,result,children}: {
  documentId: string; result?: AtomicEvaluationResult; children: (onPage: (page: number)=>void)=>ReactNode;
}) {
  const [location,setLocation]=useState({page:1,navigationToken:0});
  const documentPane=useRef<HTMLDivElement>(null);
  const pageCount=result?.extraction?.pageCount??0;
  function goToPage(page: number) {
    if (!Number.isInteger(page)||page<1||page>pageCount) return;
    setLocation(previous=>({page,navigationToken:previous.navigationToken+1}));
    documentPane.current?.scrollIntoView({block:'nearest',behavior:'smooth'});
  }

  return <>
    {result&&<ExtractionWarnings result={result} onPage={goToPage}/>}
    <Split>
      <DocumentPane ref={documentPane}>
        {pageCount>0&&<PdfPageControls page={location.page} pageCount={pageCount} onPage={goToPage}/>}
        <PdfPreview documentId={documentId} page={pageCount>0?location.page:undefined} navigationToken={location.navigationToken}/>
        {pageCount>0&&<Hint>Посилання ведуть на сторінку оригіналу, а не на точні координати фрагмента. Якщо PDF-переглядач не перейшов до сторінки, скористайтеся його навігацією.</Hint>}
      </DocumentPane>
      <ReviewPane>{children(goToPage)}</ReviewPane>
    </Split>
  </>;
}

export default function AssignmentReview(){
  const {assignmentId='',documentId=''}=useParams();
  const {user:{data:user}}=useAuthContext();
  if(user?.role.toLowerCase()!=='teacher') return <AssignmentPage>Доступно лише викладачам.</AssignmentPage>;
  return <OwnedReview key={`${user.id}:${assignmentId}:${documentId}`} teacherId={user.id} assignmentId={assignmentId} documentId={documentId}/>;
}
function OwnedReview({teacherId,assignmentId,documentId}:{teacherId:string;assignmentId:string;documentId:string}){
  const {getAssignmentByIdQuery:assignment}=useAssignments({assignmentId});
  const courses=useCoursesByTeacher(teacherId);
  if(assignment.isPending||courses.isPending)return <AssignmentPage>Завантаження завдання…</AssignmentPage>;
  if(assignment.isError||courses.isError||!assignment.data||!courses.data?.some(c=>c.id===assignment.data.courseId))
    return <AssignmentPage>Завдання недоступне або не вдалося підтвердити доступ.</AssignmentPage>;
  return <SubmissionData teacherId={teacherId} assignment={assignment.data} documentId={documentId}/>;
}
function SubmissionData({teacherId,assignment,documentId}:{teacherId:string;assignment:AssignmentDto;documentId:string}){
  const {getGroupsByCourseIdQuery:groups}=useGroups({courseId:assignment.courseId});
  const {getDocumentsByAssignmentIdQuery:documents}=useDocuments({assignmentId:assignment.id});
  if(groups.isPending||documents.isPending)return <AssignmentPage>Завантаження подання…</AssignmentPage>;
  if(groups.isError||documents.isError)return <AssignmentPage><ErrorText>Не вдалося завантажити подання.</ErrorText><Action $secondary onClick={()=>{void groups.refetch();void documents.refetch();}}>Оновити стан</Action></AssignmentPage>;
  const assigned=assignmentGroupIds(assignment);
  const assignedGroups=(groups.data??[]).filter(g=>assigned.includes(g.id));
  if(!assigned.length||assignedGroups.length!==assigned.length)return <AssignmentPage>Не вдалося підтвердити групи завдання.</AssignmentPage>;
  const row=buildSubmissionRows(assignedGroups,documents.data??[]).find(r=>r.document?.id===documentId&&r.document.assignmentId===assignment.id);
  if(!row?.document)return <AssignmentPage>Подання недоступне.</AssignmentPage>;
  return <ReviewRoute teacherId={teacherId} assignment={assignment} row={row}/>;
}
function ReviewRoute({teacherId,assignment,row}:{teacherId:string;assignment:AssignmentDto;row:SubmissionRow}){
  const document=row.document!;
  const cache=useQueryClient();
  const jobKey=['atomicEvaluationJobs',teacherId,assignment.id,document.id] as const;
  const job=useQuery({queryKey:jobKey,queryFn:({signal})=>getDocumentEvaluation(document.id,signal),retry:false,staleTime:0,
    refetchInterval:q=>isActiveJob(q.state.data?.status)?3000:false,refetchIntervalInBackground:false});
  const currentJob=job.data&&isJobFor(job.data,assignment.id,document.id)?job.data:undefined;
  const result=useQuery({queryKey:['atomicEvaluationResult',teacherId,assignment.id,document.id,currentJob?.id,currentJob?.status],
    queryFn:({signal})=>getAtomicResult(currentJob!.id,signal),enabled:!!currentJob&&!job.isError&&!isActiveJob(currentJob.status),retry:false,gcTime:0});
  const reviewKey=['atomicApprovedGrade',teacherId,assignment.id,document.id,currentJob?.id] as const;
  const review=useQuery({queryKey:reviewKey,queryFn:({signal})=>getAtomicReview(currentJob!.id,signal),
    enabled:currentJob?.status==='Finalized'&&!job.isError,retry:false,gcTime:0});
  const versions=useQuery({queryKey:['atomicRubrics',assignment.id],queryFn:()=>listRubrics(assignment.id),retry:false});
  const latest=versions.isSuccess?versions.data[0]:undefined;
  const [confirmation,setConfirmation]=useState<{kind:'start';rubricId:string}|{kind:'cancel'|'rerun';jobId:string}|null>(null);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [uncertainWrite,setUncertainWrite]=useState(false);
  const gate=useRef(false);
  const status=rowStatus(row,job.data,job.isError||!!job.data&&!currentJob);

  async function refresh(){
    const value=await job.refetch();
    await versions.refetch();
    if(value.isSuccess)setUncertainWrite(false);
    if(value.isSuccess&&value.data&&value.data.id===currentJob?.id){
      if(!isActiveJob(value.data.status)&&value.data.status===currentJob?.status)await result.refetch();
      if(value.data.status==='Finalized')await review.refetch();
    }
  }
  async function updateJob(value:AtomicEvaluationJob){
    if(!isJobFor(value,assignment.id,document.id))throw new Error('Unexpected job identity');
    await cache.cancelQueries({queryKey:jobKey,exact:true});
    cache.setQueryData(jobKey,value);
    await Promise.all([cache.invalidateQueries({queryKey:jobKey,exact:true}),
      cache.invalidateQueries({queryKey:['atomicEvaluationBatch',teacherId,assignment.id]}),
      cache.invalidateQueries({queryKey:['atomicEvaluationBatchList',teacherId,assignment.id]})]);
  }
  async function confirmAction(){
    if(!confirmation||gate.current||uncertainWrite)return;
    gate.current=true;setBusy(true);setConfirmation(null);setError('');
    try{
      if(confirmation.kind==='start'){
        const [freshJob,freshVersions]=await Promise.all([job.refetch(),versions.refetch()]);
        if(!freshJob.isSuccess||freshJob.data!==null||!freshVersions.isSuccess||freshVersions.data[0]?.id!==confirmation.rubricId||!row.identifiable||document.grade!=null||document.isFinalized===true){
          setError('Стан подання або рубрики змінився. Перевірте дані та підтвердьте запуск знову.');return;
        }
        await updateJob(await startAtomicEvaluation(document.id,confirmation.rubricId));
      }else if(confirmation.kind==='rerun'){
        if(currentJob?.id!==confirmation.jobId||!canRerun)return;
        await updateJob(await rerunAtomicEvaluation(confirmation.jobId));
        await versions.refetch();
      }else{
        if(currentJob?.id!==confirmation.jobId||!canCancelJob(currentJob.status))return;
        await updateJob(await cancelAtomicJob(confirmation.jobId));
      }
    }catch(cause){
      const code=axios.isAxiosError(cause)?cause.response?.status:undefined;
      setUncertainWrite(true);
      setError(code===429?'Черга заповнена. Оновіть стан перед новим запуском.':code===503?'Оцінювання тимчасово вимкнено.':code===409?'Запит конфліктує з поточним станом. Оновіть його.':'Дію не підтверджено. Оновіть стан перед повторною дією.');
    }finally{gate.current=false;setBusy(false);}
  }
  const canStart=status==='None'&&!!latest&&!versions.isFetching&&!job.isFetching&&!uncertainWrite&&!busy;
  const canRerun = !!currentJob && !!latest && row.identifiable && status !== 'Unknown' &&
    currentJob.status !== 'Finalized' && !isActiveJob(currentJob.status) &&
    document.grade == null && document.isFinalized !== true && !versions.isFetching && !job.isFetching;
  const envelope=result.data;
  const validEnvelope=!!envelope&&!!currentJob&&isJobFor(envelope.job,assignment.id,document.id)&&envelope.job.id===currentJob.id&&envelope.job.rubricVersionId===currentJob.rubricVersionId&&envelope.job.status===currentJob.status;
  const model=validEnvelope?buildReviewModel(envelope):null;
  const isFinalized=currentJob?.status==='Finalized';
  const stored=isFinalized&&review.isSuccess?review.data:undefined;
  const storedValid=!!stored&&!!model&&!!currentJob&&!!publishedDecisions(model,stored,currentJob.id);
  const editable=!!model&&(model.manual?!isFinalized:currentJob?.status==='ReviewRequired')&&
    !result.isError&&!job.isError&&!uncertainWrite&&!busy;
  const legacy=publishedLegacyGrade(row,job.data);

  return <AssignmentPage>
    <AssignmentPageHeader><div><h2>Перевірка роботи</h2><Hint>{assignment.title} · {row.name} · {row.groupName}</Hint><Hint>{document.fileName||'PDF'} · {date(document.uploadedAt)}</Hint></div>
    </AssignmentPageHeader>
    {error&&<ErrorText role="alert">{error}</ErrorText>}
    {currentJob&&latest&&currentJob.rubricVersionId!==latest.id&&<Panel><strong>Є новіша версія рубрики</strong><Hint>Цей запуск використовує попередню версію.</Hint></Panel>}
    {job.isPending ? <Panel><Hint>Завантаження стану…</Hint></Panel> :
      job.isError||status==='Unknown'||result.isError||isFinalized&&review.isError||uncertainWrite ? <Panel>
      <Hint>Не вдалося підтвердити поточний стан або результат.</Hint>
      <Action $secondary disabled={busy||job.isFetching} onClick={()=>void refresh()}>Оновити стан</Action>
    </Panel>:null}
    {!job.isError&&currentJob&&<Row><strong>{jobStatuses[currentJob.status]??currentJob.status}</strong><Hint as="span">Версія рубрики: {currentJob.rubricVersionId.slice(0,8)}</Hint>
      {canCancelJob(currentJob.status)&&<Action $secondary disabled={busy||uncertainWrite} onClick={()=>setConfirmation({kind:'cancel',jobId:currentJob.id})}>Скасувати</Action>}
      {canRerun && <Action $secondary disabled={busy || uncertainWrite}
        onClick={() => setConfirmation({kind: 'rerun', jobId: currentJob.id})}>Повторити оцінювання</Action>}
    </Row>}
    {!job.isError&&!result.isError&&validEnvelope&&model&&(!isFinalized||storedValid)?
      <ReviewWorkspace key={currentJob!.id} teacherId={teacherId} assignmentId={assignment.id} documentId={document.id}
        result={envelope} model={model} published={storedValid?stored:undefined} editable={editable} onRefresh={refresh}/>
      : <><SubmissionPanels documentId={document.id} result={validEnvelope?envelope:undefined}>{()=> <>
        {status==='None'&&<Panel><strong>Роботу ще не оцінено</strong>
          <Hint>{latest?`Поточна рубрика · ${date(latest.publishedAtUtc)}`:versions.isPending?'Завантаження рубрики…':versions.isError?'Рубрика недоступна':'Опублікуйте рубрику перед оцінюванням.'}</Hint>
          <Action as={Link} $secondary to={`/assignments/${assignment.id}/rubric`}>Переглянути рубрику</Action>
          <Action disabled={!canStart} onClick={()=>latest&&setConfirmation({kind:'start',rubricId:latest.id})}>Запустити оцінювання ШІ</Action></Panel>}
        {status==='Legacy'&&<Panel><strong>Попереднє оцінювання</strong><Hint>{legacy!==null?`Затверджено: ${formatPoints(legacy)} / 100`:'Затверджена оцінка недоступна.'} Атомарні докази відсутні.</Hint></Panel>}
        {currentJob&&isActiveJob(currentJob.status)&&<Panel><strong>{jobStatuses[currentJob.status]}</strong><Hint>Оцінку буде доступно після завершення обробки. Сторінка оновлює стан автоматично.</Hint></Panel>}
        {currentJob&&!isActiveJob(currentJob.status)&&!validEnvelope&&!result.isError&&<Panel><Hint>Завантаження або перевірка результату…</Hint></Panel>}
        {validEnvelope&&!model&&<Panel><strong>Результат недоступний для перевірки</strong><Hint>{envelope.availability==='integrity_error'?'Не вдалося перевірити цілісність збереженого результату.':envelope.availability==='available'?'Результат не відповідає збереженій рубриці.':'Не отримано придатного результату оцінювання.'} Оцінка не виставляється.</Hint>
          {currentJob?.failureCode&&<Hint>Код: {currentJob.failureCode}</Hint>}</Panel>}
        {isFinalized&&model&&!storedValid&&<Panel><strong>Затверджена перевірка недоступна</strong><Hint>Не можна відобразити або змінити оцінку без збереженого запису перевірки.</Hint></Panel>}
      </>}</SubmissionPanels>
        {validEnvelope&&<ReviewDiagnostics result={envelope}/>}
      </>}
    {confirmation&&<Modal title={confirmation.kind === 'rerun' ? 'Повторити оцінювання?'
      : confirmation.kind === 'start' ? 'Запустити оцінювання ШІ?' : 'Скасувати оцінювання?'} onCancel={()=>setConfirmation(null)}>
      <Panel>
        <Hint>{confirmation.kind==='start'
          ?'ШІ оцінить роботу за поточною опублікованою рубрикою. Для цього може знадобитися до двох запитів до моделі. Підсумкові бали затверджує викладач.'
          : confirmation.kind === 'rerun'
            ? 'ШІ повторно оцінить подання за найновішою опублікованою рубрикою. Рішення, які ви ще не зберегли, буде втрачено. Новий запуск може потребувати до двох запитів до моделі.'
            : 'Скасування не повертає витрати вже виконаних модельних запитів.'}</Hint>
        <Row>
          <Action $secondary onClick={()=>setConfirmation(null)}>Назад</Action>
          <Action disabled={busy} onClick={()=>void confirmAction()}>{confirmation.kind==='start'?'Запустити':'Підтвердити'}</Action>
        </Row>
      </Panel>
    </Modal>}
  </AssignmentPage>;
}

function manualReviewReason(result: AtomicEvaluationResult): string {
  const http = result.modelCalls.find(call => call.httpStatus >= 400)?.httpStatus;
  if (http === 404) return 'Провайдер моделі повернув HTTP 404. Перевірте доступність вибраної моделі та маршруту.';
  if (http === 401 || http === 403) return `Провайдер відхилив доступ до моделі (HTTP ${http}).`;
  if (http === 402) return 'Провайдер моделі відхилив запит через оплату (HTTP 402).';
  if (http === 429) return 'Провайдер моделі обмежив кількість запитів (HTTP 429).';
  if (http) return `Запит до провайдера моделі завершився помилкою HTTP ${http}.`;
  if (result.job.failureCode === 'extraction_unavailable') return 'Не вдалося вилучити текст із PDF для оцінювання ШІ.';
  if (result.job.failureCode === 'context_too_large') return 'Текст документа перевищив ліміт для оцінювання ШІ.';
  return 'ШІ не сформував придатної оцінки для цього подання.';
}

function ReviewWorkspace({teacherId,assignmentId,documentId,result,model,published,editable,onRefresh}:{teacherId:string;assignmentId:string;documentId:string;result:AtomicEvaluationResult;model:ReviewModel;published?:AtomicPublishedReview;editable:boolean;onRefresh:()=>Promise<void>}){
  const [decisions,setDecisions]=useState<Decisions>(()=>Object.create(null));
  const [note,setNote]=useState('');
  const [criterionId,setCriterionId]=useState(()=>model.criteria.find(c=>c.mandatory)?.definition.id??model.criteria.find(c=>c.recommended)?.definition.id??model.criteria[0].definition.id);
  const [confirm,setConfirm]=useState(false);
  const [busy,setBusy]=useState(false);
  const [blocked,setBlocked]=useState(false);
  const [error,setError]=useState('');
  const [localPublished,setLocalPublished]=useState<AtomicPublishedReview>();
  const gate=useRef(false);
  const cache=useQueryClient();
  const actual=published??localPublished;
  const recorded=actual?publishedDecisions(model,actual,result.job.id):null;
  const readOnly=!!actual||result.job.status==='Finalized';
  const activeDecisions=recorded??decisions;
  const progress=reviewProgress(model,activeDecisions);
  const command=buildReviewCommand(model,decisions,confirm?note:'');
  const criterion=model.criteria.find(c=>c.definition.id===criterionId)??model.criteria[0];
  const pageCount=result.extraction?.pageCount??0;
  const disabled=!editable||busy||blocked||readOnly;
  async function publish(){
    if(gate.current||disabled||!command||!confirm)return;
    gate.current=true;setBusy(true);setConfirm(false);setError('');
    const jobId=result.job.id;
    try{
      const approved=await finalizeAtomicReview(jobId,command);
      if(!publishedDecisions(model,approved,jobId))throw new Error('Unexpected publication response');
      setLocalPublished(approved);
      const jobKey=['atomicEvaluationJobs',teacherId,assignmentId,documentId] as const;
      await cache.cancelQueries({queryKey:jobKey,exact:true});
      cache.setQueryData(['atomicApprovedGrade',teacherId,assignmentId,documentId,jobId],approved);
      cache.setQueryData(jobKey,{...result.job,status:'Finalized'});
      await Promise.all([
        cache.invalidateQueries({queryKey:jobKey,exact:true}),
        cache.invalidateQueries({queryKey:['atomicApprovedGrade',teacherId,assignmentId]}),
        cache.invalidateQueries({queryKey:['atomicEvaluationBatch',teacherId,assignmentId]}),
        cache.invalidateQueries({queryKey:['documentsByAssignment',assignmentId]}),
        cache.invalidateQueries({queryKey:['documents']}),cache.invalidateQueries({queryKey:['document',documentId]}),
        cache.invalidateQueries({queryKey:['documentByUser']}),cache.invalidateQueries({queryKey:['grades']}),
        cache.invalidateQueries({queryKey:['assignmentGrades',assignmentId]})]);
    }catch(cause){
      setBlocked(true);
      const code=axios.isAxiosError(cause)?cause.response?.status:undefined;
      setError(code===400?'Сервер відхилив рішення. Перевірте всі вимоги та пояснення.':'Публікацію не підтверджено. Перевірте збережений стан перед повторною дією.');
    }finally{gate.current=false;setBusy(false);}
  }
  return <>
    {model.manual && <Panel>
      <strong>Ручне оцінювання</strong>
      <Hint>{manualReviewReason(result)}</Hint>
      {!readOnly && <Hint>Перегляньте PDF та виставте бали за опублікованою версією рубрики цього запуску.</Hint>}
    </Panel>}
    <ScoreGrid>
      {!model.manual && <>
      <Panel><Hint>Первинна оцінка · E1</Hint><Score>{formatPoints(result.initial!.candidateScore)} / {formatPoints(model.maxScore)}</Score></Panel>
      <Panel><Hint>Перевірена оцінка · E2</Hint><Score>{formatPoints(result.verified!.candidateScore)} / {formatPoints(model.maxScore)}</Score></Panel>
      <Panel><Hint>Невизначені бали</Hint><Score>{formatPoints(result.verified!.unresolvedCredit)}</Score></Panel>
      </>}
      <Panel><Hint>{actual?'Затверджена оцінка':'Бали викладача'}</Hint><Score>{actual?`${formatPoints(actual.approvedScore)} / ${formatPoints(actual.maxScore)}`:progress.selected?`${formatPoints(progress.score)} / ${formatPoints(model.maxScore)}`:'—'}</Score></Panel>
    </ScoreGrid>
    <Hint>Рубрика оцінювання · {date(result.rubric!.publishedAtUtc)} · {result.rubric!.id.slice(0,8)}{!model.manual && '. E1 та E2 — результати ШІ, не затверджені оцінки.'}</Hint>
    <SubmissionPanels documentId={documentId} result={result}>{goToPage=><>
        <Panel><h3>Критерії оцінювання</h3><CriterionNav>{model.criteria.map(c=>{
          const complete=c.items.filter(i=>decisionComplete(i,activeDecisions[i.definition.id])).length;
          return <CriterionButton type="button" key={c.definition.id} $secondary $active={criterion.definition.id===c.definition.id} aria-pressed={criterion.definition.id===c.definition.id} onClick={()=>setCriterionId(c.definition.id)}>
            {c.definition.title} · {complete}/{c.items.length}{!readOnly&&c.mandatory?' · Потребує уваги':''}
          </CriterionButton>;
        })}</CriterionNav></Panel>
        <Row style={{justifyContent:'space-between'}}><h3>{criterion.definition.title}</h3><Hint as="span">{formatPoints(criterion.items.reduce((sum,i)=>sum+i.credit,0))} б.</Hint></Row>
        {criterion.items.map(item=><RequirementReview key={item.definition.id} item={item} model={model} pageCount={pageCount}
          decision={activeDecisions[item.definition.id]??emptyDecision} readOnly={readOnly} disabled={disabled}
          onPage={goToPage} onChange={value=>setDecisions(previous=>({...previous,[item.definition.id]:value}))}/>)}
        {readOnly&&<Panel><strong>Оцінку затверджено</strong>{actual&&<><Hint>Оцінка у відомості: {actual.publishedGrade} / 100 · {date(actual.publishedAtUtc)}</Hint>{actual.note&&<p style={{whiteSpace:'pre-wrap'}}>{actual.note}</p>}</>}</Panel>}
    </>}</SubmissionPanels>
    {error&&<ErrorText role="alert">{error}</ErrorText>}
    {!readOnly&&<Panel as="footer"><Row style={{justifyContent:'space-between'}}><div><strong>{progress.complete} / {progress.total} вимог перевірено</strong><Hint>Попередні бали викладача: {formatPoints(progress.score)} / {formatPoints(model.maxScore)}</Hint></div>
      {blocked?<Action $secondary disabled={busy} onClick={async()=>{await onRefresh();const current=cache.getQueryState<AtomicEvaluationJob|null>(['atomicEvaluationJobs',teacherId,assignmentId,documentId]);if(current?.status==='success'&&current.data?.id===result.job.id&&(model.manual ? current.data.status!=='Finalized' && !isActiveJob(current.data.status) : current.data.status==='ReviewRequired')){setBlocked(false);setError('Перевірку ще не затверджено.');}}}>Оновити стан</Action>:<Action disabled={disabled||!command} onClick={()=>setConfirm(true)}>Затвердити оцінку</Action>}</Row>
      <Progress value={progress.complete} max={progress.total} aria-label="Перевірено вимог"/>
      <Hint>Виставте бали за кожну вимогу. Підсумкова оцінка — сума ваших балів. Затвердження незворотне.</Hint>
    </Panel>}
    {!model.manual && <ReviewDiagnostics result={result}/>}
    {confirm&&<Modal title="Затвердити оцінку?" onCancel={()=>setConfirm(false)}>
      <Panel>
        <Score>{formatPoints(progress.score)} / {formatPoints(model.maxScore)}</Score>
        <Hint>Сервер збереже поточну оцінку та коментар.</Hint>
        <Field>Загальний коментар викладача (необов’язково)
          <textarea rows={3} maxLength={2000} disabled={disabled} value={note} onChange={e=>setNote(e.target.value)}/>
        </Field>
        <Row>
          <Action $secondary onClick={()=>setConfirm(false)}>Назад</Action>
          <Action disabled={disabled||!command} onClick={()=>void publish()}>Затвердити</Action>
        </Row>
      </Panel>
    </Modal>}
  </>;
}
