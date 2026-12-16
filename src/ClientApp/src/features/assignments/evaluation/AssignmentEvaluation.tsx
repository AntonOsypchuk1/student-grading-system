import {useRef, useState, type ReactNode} from 'react';
import {Link, Navigate, useLocation, useParams, useSearchParams} from 'react-router-dom';
import {useQuery} from '@tanstack/react-query';
import {useForm} from 'react-hook-form';
import styled from 'styled-components';
import axios from 'axios';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useCoursesByTeacher} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {useDocuments} from '../../../hooks/useDocuments.ts';
import {useAtomicEvaluation} from '../../../hooks/useAtomicEvaluation.ts';
import {cancelAtomicBatch, cancelAtomicJob, startAtomicBatch} from '../../../api/apiEndpoints/AtomicEvaluationApi.ts';
import {getRubric, listRubrics} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {FormInput} from '../../../components/form/FormInput.tsx';
import {FormSelect} from '../../../components/form/FormSelect.tsx';
import {Modal} from '../../../components/shared/Modal.tsx';
import {Table, Td, Th, Tr} from '../../../components/shared/Table.tsx';
import {FallbackItem} from '../../../components/shared/StyledComponents.ts';
import {Action, AssignmentPage, AssignmentPageHeader, ErrorText, Hint, Panel, Row} from '../setup/SetupStyles.ts';
import {PdfPreview} from '../sub/PdfPreview.tsx';
import type {AssignmentDto} from '../../../types/AssignmentTypes.ts';
import {assignmentGroupIds} from '../../../types/AssignmentTypes.ts';
import type {AtomicBatchReceipt, AtomicEvaluationJob, StartAtomicBatch} from '../../../types/AtomicEvaluationTypes.ts';
import type {DocumentDto} from '../../../types/DocumentTypes.ts';
import type {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {addVisibleSelection, admissionLabels, buildSubmissionRows, canCancelBatch, canCancelJob, completedJobs,
  isActiveJob, isEligible, isOutdated, isSavedLaunch, launchStorageKey, matchesStatus, maxBatchSize,
  publishedLegacyGrade, rowStatus, selectedDocumentIds, statusLabels, type SavedLaunch, type RowStatus, type SubmissionRow} from './evaluationState.ts';

const RubricLink = styled(Action)`
  display: inline-flex;
  align-items: center;
  flex-wrap: wrap;
  gap: .25rem .5rem;

  &:hover, &:focus-visible {
    border-color: ${p => p.theme.colors.primary};
  }
`;
const FilterFields = styled.div`
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 10rem), 1fr));
  gap: .75rem;

  > * { min-width: 0; }
`;
const TableScroll = styled.div`overflow-x: auto; min-width: 0;`;
const EvaluationTable = styled(Table)`
  table-layout: fixed;
  min-width: 42rem;

  th:first-child { width: 3rem; }
  th:nth-child(2) { width: 23%; }
  th:nth-child(3) { width: 25%; }
  th:nth-child(5) { width: 15%; }
  th:nth-child(6) { width: 5rem; }
  th:nth-child(6), td:nth-child(6) { text-align: center; }

  th, td { overflow-wrap: anywhere; }
`;
const Cell = styled(Td)`padding: .75rem; vertical-align: top; font-size: .875rem;`;
const Status = styled.span<{ $status: RowStatus }>`
  display: inline-block; border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 4px; padding: .2rem .4rem; font-size: .8rem;
  color: ${p => p.$status === 'Finalized' ? p.theme.colors.success : isActiveJob(p.$status as AtomicEvaluationJob['status']) || p.$status === 'ReviewRequired' ? p.theme.colors.primary : p.theme.colors.gray[700]};
  background: ${p => p.theme.colors.gray[50]};
`;
const Check = styled.input`width: 1rem; height: 1rem; accent-color: ${p => p.theme.colors.primary};`;
const TextButton = styled.button`
  background: none;
  border: 0;
  color: ${p => p.theme.colors.primary};
  cursor: pointer;
  padding: 0;
  font: inherit;
  text-align: start;

  &:enabled:hover { text-decoration: underline; }
  &:disabled { opacity: .5; cursor: not-allowed; }
`;
const OpenSubmissionButton = styled.button`
  display: inline-grid;
  place-items: center;
  width: 2rem;
  height: 2rem;
  border: 1px solid ${p=>p.theme.colors.gray[300]};
  border-radius: 4px;
  color: ${p=>p.theme.colors.primary};

  &:hover { background: ${p=>p.theme.colors.gray[50]}; border-color: currentColor; }
  &:focus-visible { outline: 2px solid currentColor; outline-offset: 2px; }
`;
const CellText = styled.span`
  display: block;
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
`;
const SubmissionButton = styled(TextButton)`
  display: block;
  max-width: 100%;
`;
const Warning = styled(Hint)`color: ${p => p.theme.colors.gray[800]}; background: ${p => p.theme.colors.gray[100]}; padding: .5rem; border-radius: 4px;`;
const Progress = styled.progress`width: 100%; height: .5rem; accent-color: ${p => p.theme.colors.primary};`;
const filters = [['None','Не оцінено'],['active','Активні'],['ReviewRequired','Потребує перевірки'],['Finalized','Виставлено'],['unsuccessful','Неуспішні'],['Missing','Без подання'],['Legacy','Попереднє оцінювання']]
  .map(([value, label]) => ({value, label}));
const formatDate = (date: string) => new Date(date).toLocaleString('uk-UA');
const rubricHeading = (id: string | undefined, versions: {id: string; publishedAtUtc: string}[]) => {
  const version = versions.find(v => v.id === id);
  return version ? `Рубрика · ${formatDate(version.publishedAtUtc)}` : id ? 'Рубрика' : 'Подання';
};

function EvaluationDialog({title, submissions, onClose, children, actions}: {
  title: string;
  submissions: SubmissionRow[];
  onClose: () => void;
  children?: ReactNode;
  actions: ReactNode;
}) {
  return (
    <Modal title={title} onCancel={onClose}>
      <Panel>
        {submissions.length > 1 && <Hint>Вибрано подань: {submissions.length}</Hint>}
        {submissions.map(({key, name, groupId, groupName, document}) => (
          <div key={key}>
            <strong>{name}</strong>
            {groupId && <Hint>{groupName}</Hint>}
            {document && <Hint>{document.fileName || 'PDF'} · {formatDate(document.uploadedAt)}</Hint>}
          </div>
        ))}
        {children}
        <Row>{actions}</Row>
      </Panel>
    </Modal>
  );
}

type DialogState = {kind: 'launch'; command: StartAtomicBatch} | {kind: 'cancelBatch'; id: string} |
  {kind: 'cancelJob'; job: AtomicEvaluationJob} | {kind: 'document'; document: DocumentDto} |
  {kind: 'job'; documentId: string};

export function AssignmentEvaluationRedirect() {
  const {assignmentId} = useParams();
  const {search} = useLocation();
  return <Navigate replace to={`/assignments/${assignmentId}/evaluation${search}`}/>;
}

export default function AssignmentEvaluation() {
  const {assignmentId = ''} = useParams();
  const {user: {data: user}} = useAuthContext();
  if (user?.role.toLowerCase() !== 'teacher') return <AssignmentPage>Доступно лише викладачам.</AssignmentPage>;
  return <OwnedAssignment key={`${user.id}:${assignmentId}`} teacherId={user.id} assignmentId={assignmentId}/>;
}
function OwnedAssignment({teacherId, assignmentId}: {teacherId: string; assignmentId: string}) {
  const {getAssignmentByIdQuery: assignment} = useAssignments({assignmentId});
  const courses = useCoursesByTeacher(teacherId);
  if (assignment.isPending || courses.isPending) return <FallbackItem>Завантаження завдання...</FallbackItem>;
  if (assignment.isError || courses.isError || !assignment.data || !courses.data?.some(c => c.id === assignment.data.courseId))
    return <FallbackItem>Завдання недоступне або не вдалося перевірити права доступу.</FallbackItem>;
  return <AssignmentData teacherId={teacherId} assignment={assignment.data}/>;
}
function AssignmentData({teacherId, assignment}: {teacherId: string; assignment: AssignmentDto}) {
  const {getGroupsByCourseIdQuery: groups} = useGroups({courseId: assignment.courseId});
  const {getDocumentsByAssignmentIdQuery: documents} = useDocuments({assignmentId: assignment.id});
  if (groups.isPending || documents.isPending) return <FallbackItem>Завантаження подань...</FallbackItem>;
  if (groups.isError || documents.isError) return <FallbackItem>Не вдалося завантажити групи або подання. <TextButton onClick={() => {void groups.refetch(); void documents.refetch();}}>Оновити</TextButton></FallbackItem>;
  const assigned = assignmentGroupIds(assignment);
  const assignedGroups = (groups.data ?? []).filter(g => assigned.includes(g.id));
  if (!assigned.length || assignedGroups.length !== assigned.length) return <FallbackItem>Не вдалося підтвердити список груп завдання.</FallbackItem>;
  return <EvaluationWorkspace teacherId={teacherId} assignment={assignment} groups={assignedGroups} documents={documents.data ?? []} refreshDocuments={documents.refetch}/>;
}
function readLaunch(key: string, assignmentId: string): {saved: SavedLaunch | null; error: boolean} {
  try {
    const raw = localStorage.getItem(key);
    if (raw === null) return {saved: null, error: false};
    const value: unknown = JSON.parse(raw);
    return isSavedLaunch(value, assignmentId) ? {saved: value, error: false} : {saved: null, error: true};
  } catch {return {saved: null, error: true};}
}
function EvaluationWorkspace({teacherId, assignment, groups, documents, refreshDocuments}: {
  teacherId: string; assignment: AssignmentDto; groups: StudentsGroupDto[]; documents: DocumentDto[];
  refreshDocuments: () => Promise<unknown>;
}) {
  const storageKey = launchStorageKey(teacherId, assignment.id);
  const [storage, setStorage] = useState(() => readLaunch(storageKey, assignment.id));
  const [searchParams, setSearchParams] = useSearchParams();
  const studentFilter = searchParams.get('student');
  const {register, watch, setValue, formState: {errors}} = useForm({
    defaultValues: {evaluationGroup: '', evaluationStatus: '', evaluationStudent: ''},
  });
  const group = watch('evaluationGroup');
  const filter = watch('evaluationStatus') || 'all';
  const search = watch('evaluationStudent');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [dialog, setDialog] = useState<DialogState | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const gate = useRef(false);
  const versions = useQuery({queryKey: ['atomicRubrics', assignment.id], queryFn: () => listRubrics(assignment.id)});
  const latest = versions.data?.[0];
  const rubric = useQuery({queryKey: ['atomicRubrics', assignment.id, latest?.id], queryFn: () => getRubric(assignment.id, latest!.id), enabled: !!latest?.id});
  const submissionRows = buildSubmissionRows(groups, documents);
  const documentIds = submissionRows.flatMap(row => row.document ? [row.document.id] : []);
  const evaluation = useAtomicEvaluation(teacherId, assignment.id, documentIds, storage.saved?.command.batchId, busy);
  const receipt = evaluation.receipt.data;
  const pending = storage.saved && !storage.saved.confirmed && receipt?.id !== storage.saved.command.batchId ? storage.saved.command : null;
  const receiptsUnavailable = !!evaluation.batchId && evaluation.receipt.isError && !pending;
  const admissionByDocument = new Map((receipt?.entries ?? []).map(e => [e.documentId,e.admission] as const));
  const jobsByDocument = new Map(documentIds.map((id,i) => [id,{job: evaluation.jobs[i], review: evaluation.reviews[i]}] as const));
  const hasRubric = !!latest && versions.isSuccess && !versions.isFetching && rubric.isSuccess;
  const rows = submissionRows.map(row => {
    const q = row.document ? jobsByDocument.get(row.document.id) : undefined;
    const job = q?.job.data;
    const admission = row.document ? admissionByDocument.get(row.document.id) : undefined;
    const missingReceiptJob = job === null && (admission === 'Accepted' || admission === 'Existing');
    const status = rowStatus(row, job, !!q?.job.isError || missingReceiptJob);
    const eligible = isEligible(row,status,hasRubric,admission) && !q?.job.isFetching;
    return {row, job, status, eligible, admission, review: q?.review};
  });
  const eligibleIds = rows.filter(r => r.eligible).map(r => r.row.key);
  const chosen = selectedDocumentIds(selected, eligibleIds);
  const visible = rows.filter(({row,status}) => (!studentFilter || row.studentId === studentFilter) &&
    (!group || row.groupId === group) && matchesStatus(status,filter) && row.name.toLocaleLowerCase('uk').includes(search.trim().toLocaleLowerCase('uk')));
  const visibleEligible = visible.filter(r => r.eligible).map(r => r.row.key);
  const hidden = chosen.filter(id => !visible.some(r => r.row.key === id)).length;
  const locked = busy || !!pending || storage.error || receiptsUnavailable || (!!evaluation.batchId && evaluation.receipt.isPending);
  const totalStudents = new Set(rows.flatMap(r => r.row.studentId ? [r.row.studentId] : [])).size;
  const submittedStudents = new Set(rows.flatMap(r => r.row.document && r.row.studentId ? [r.row.studentId] : [])).size;

  function persist(value: SavedLaunch | null): boolean {
    try {
      if (value) localStorage.setItem(storageKey, JSON.stringify(value));
      else localStorage.removeItem(storageKey);
      setStorage({saved: value, error: false});
      return true;
    } catch {
      setStorage(previous => ({...previous,error: true}));
      setError('Не вдалося зберегти ідентифікатор запуску. Нові запити заблоковано до відновлення сховища.');
      return false;
    }
  }
  function openLaunch(ids: string[]) {
    if (locked || !hasRubric || !latest || !ids.length || ids.length > maxBatchSize || !ids.every(id => eligibleIds.includes(id))) return;
    if (ids.length === 1) {
      setDialog({kind: 'job', documentId: ids[0]});
      return;
    }
    setDialog({kind:'launch',command:{batchId:crypto.randomUUID(),assignmentId:assignment.id,rubricVersionId:latest.id,documentIds:[...ids]}});
  }
  async function launch(command: StartAtomicBatch, replay = false) {
    if (gate.current || storage.error) return;
    if (!replay && (locked || !hasRubric || latest?.id !== command.rubricVersionId || !command.documentIds.every(id => eligibleIds.includes(id)))) {
      setError('Версія рубрики або стан подань змінилися. Перевірте вибір і підтвердьте запуск ще раз.');
      setDialog(null); return;
    }
    if (replay && (!pending || pending.batchId !== command.batchId)) return;
    gate.current = true; setBusy(true); setError(''); setDialog(null);
    const previous = storage.saved;
    try {
      if (!persist({command,confirmed:false})) return;
      const result = await startAtomicBatch(command);
      await evaluation.acceptReceipt(result);
      void refreshDocuments();
      persist({command,confirmed:true});
      setSelected(new Set());
    } catch (cause) {
      const status = axios.isAxiosError(cause) ? cause.response?.status : undefined;
      // Definitive rejection of a fresh request is not an ambiguous admission.
      // A recovery request remains frozen until receipt access is resolved.
      if (!replay && [400,401,403,404,409,503].includes(status ?? 0)) {
        persist(previous);
        setError(status === 503 ? 'Оцінювання тимчасово вимкнено.' : 'Запуск відхилено. Перевірте доступ та дані.');
      } else {
        setError('Результат запуску не підтверджено. Перевірте квитанцію або повторіть той самий запит.');
      }
    } finally {gate.current = false; setBusy(false);}
  }
  async function cancel() {
    if (gate.current || !dialog || (dialog.kind !== 'cancelBatch' && dialog.kind !== 'cancelJob')) return;
    gate.current = true; setBusy(true); setError('');
    const request = dialog; setDialog(null);
    try {
      if (request.kind === 'cancelBatch') await evaluation.acceptReceipt(await cancelAtomicBatch(request.id));
      else await evaluation.acceptJob(await cancelAtomicJob(request.job.id));
    } catch {setError('Не вдалося підтвердити скасування. Оновіть стан перед наступною дією.');}
    finally {gate.current = false; setBusy(false);}
  }
  function changeSelection(id: string, checked: boolean) {
    setSelected(old => addVisibleSelection(new Set(selectedDocumentIds(old,eligibleIds)),[id],checked));
  }
  const closeDialog = () => setDialog(null);
  const detailDocumentId = dialog?.kind === 'job' ? dialog.documentId :
    dialog?.kind === 'document' ? dialog.document.id : undefined;
  const details = detailDocumentId ? rows.find(r => r.row.document?.id === detailDocumentId) : undefined;
  const detailDocument = details?.row.document;
  const detailJob = details?.job;
  const approvedDetails = details?.status === 'Finalized' && details.review?.isSuccess &&
    details.review.data?.jobId === details.job?.id ? details.review.data : undefined;
  const legacyDetails = details?.status === 'Legacy' ? publishedLegacyGrade(details.row, details.job) : null;
  const cancelReceipt = dialog?.kind === 'cancelBatch' && receipt?.id === dialog.id ? receipt : undefined;
  const cancellingDocuments = dialog?.kind === 'cancelJob' ? [dialog.job.documentId] :
    cancelReceipt?.entries.filter(entry => entry.admission === 'Accepted' && canCancelJob(entry.job?.status))
      .map(entry => entry.documentId) ?? [];

  function dialogSubmissions(ids: string[]) {
    return ids.map(id => rows.find(({row}) => row.key === id)?.row)
      .filter((row): row is SubmissionRow => !!row);
  }

  return <AssignmentPage>
    <AssignmentPageHeader>
      <div><h2>Оцінювання робіт</h2><Hint>{assignment.title} · {submittedStudents} з {totalStudents} студентів подали роботи · Показано останнє подання кожного студента</Hint></div>
      <RubricLink as={Link} $secondary to={`/assignments/${assignment.id}/rubric`}>
        <span>Поточна рубрика</span>
        {versions.isError ? <Hint as="span">Статус недоступний</Hint> : versions.isPending ? <Hint as="span">Завантаження…</Hint> : latest ? (
          <Hint as="span">
            <time dateTime={latest.publishedAtUtc}>{new Date(latest.publishedAtUtc).toLocaleDateString('uk-UA')}</time>
            {rubric.data ? ` · Макс. ${rubric.data.definition.maxScore} б.` : rubric.isError ? ' · Шкала недоступна' : ''}
          </Hint>
        ) : <Hint as="span">Не опубліковано</Hint>}
      </RubricLink>
    </AssignmentPageHeader>
    {versions.isSuccess && !latest && <Warning>Для нового оцінювання опублікуйте рубрику. Подання та існуючі оцінювання залишаються доступними.</Warning>}
    {error && <ErrorText role="alert">{error}</ErrorText>}
    {storage.error && <Warning>Локальне сховище недоступне або запис запуску пошкоджено. Не створюйте повторний запуск до перевірки існуючих робіт. <TextButton onClick={() => {setStorage(readLaunch(storageKey,assignment.id)); void evaluation.refresh();}}>Перевірити ще раз</TextButton></Warning>}
    {pending && <Panel role="status"><strong>Запуск очікує підтвердження</strong><Hint>{rubricHeading(pending.rubricVersionId, versions.data ?? [])} · {pending.documentIds.length} документів. Повтор використовує той самий ідентифікатор і не створює новий запуск.</Hint><Row><Action type="button" $secondary disabled={busy} onClick={() => void evaluation.receipt.refetch()}>Перевірити квитанцію</Action><Action type="button" disabled={busy || storage.error || evaluation.receipt.isFetching} onClick={() => void launch(pending,true)}>Відновити запуск</Action></Row></Panel>}
    {receiptsUnavailable && <ErrorText>Квитанція запуску недоступна. Оновіть стан перед новим запуском.</ErrorText>}
    {!evaluation.batchId && evaluation.history.isError && <Hint>Не вдалося отримати останню квитанцію.</Hint>}
    {receipt && <ReceiptSummary receipt={receipt} unavailable={evaluation.receipt.isError} busy={busy} onCancel={() => setDialog({kind:'cancelBatch',id:receipt.id})}/>}
    <Panel>
      <FilterFields>
        <FormSelect label="Група" name="evaluationGroup" placeholder="Усі групи"
                    options={groups.map(g => ({value: g.id, label: g.name}))} register={register} errors={errors}/>
        <FormSelect label="Статус" name="evaluationStatus" placeholder="Усі статуси"
                    options={filters} register={register} errors={errors}/>
        <FormInput label="Студент" name="evaluationStudent" placeholder="Пошук за ім’ям"
                   register={register} errors={errors}/>
      </FilterFields>
      <Row>{[['all','Усі'],['None','Не оцінено'],['active','Активні'],['ReviewRequired','На перевірку'],['Finalized','Виставлено']].map(([value,label])=><Action type="button" key={value} $secondary={filter!==value} aria-pressed={filter===value} onClick={()=>setValue('evaluationStatus', value === 'all' ? '' : value)}>{label} · {rows.filter(r=>matchesStatus(r.status,value)).length}</Action>)}</Row>
      {studentFilter && <Row><Hint>Фільтр за студентом із попереднього посилання</Hint><TextButton onClick={()=>setSearchParams({})}>Скинути</TextButton></Row>}
      <Row style={{justifyContent:'space-between'}}><Hint>Вибрано: {chosen.length} / {maxBatchSize}{hidden ? ` · поза фільтром: ${hidden}` : ''}</Hint><Row><Action type="button" $secondary disabled={!selected.size || busy} onClick={()=>setSelected(new Set())}>Очистити</Action><Action type="button" $secondary disabled={busy} onClick={() => {void refreshDocuments(); void evaluation.refresh();}}>Оновити</Action><Action type="button" disabled={locked || !chosen.length} onClick={()=>openLaunch(chosen)}>{chosen.length === 1 ? 'Відкрити вибране подання' : `Оцінити вибрані (${chosen.length})`}</Action></Row></Row>
      <TableScroll><EvaluationTable><thead><tr>
        <Th><Check type="checkbox" aria-label="Вибрати доступні роботи у фільтрі" checked={visibleEligible.length>0&&visibleEligible.every(id=>chosen.includes(id))} ref={input=>{if(input)input.indeterminate=visibleEligible.some(id=>chosen.includes(id))&&!visibleEligible.every(id=>chosen.includes(id));}} disabled={locked||!visibleEligible.length} onChange={e=>setSelected(old=>addVisibleSelection(new Set(selectedDocumentIds(old,eligibleIds)),visibleEligible,e.target.checked))}/></Th>
        <Th>Студент / група</Th><Th>Подання</Th><Th>Стан оцінювання</Th><Th>Оцінка</Th><Th>Дії</Th>
      </tr></thead><tbody>{visible.length ? visible.map(({row,job,status,eligible,admission,review})=>{
        const legacy = publishedLegacyGrade(row,job);
        const approved = status==='Finalized' && review?.isSuccess && review.data?.jobId===job?.id ? review.data : undefined;
        const outdated = isOutdated(job,latest?.id);
        const document = row.document;
        const fileName = document?.fileName || document?.id.slice(0, 8);
        return <Tr key={row.key}><Cell><Check type="checkbox" aria-label={`Вибрати ${row.name} ${row.document?.uploadedAt ?? ''}`} disabled={locked||!eligible||(!chosen.includes(row.key)&&chosen.length>=maxBatchSize)} checked={chosen.includes(row.key)} onChange={e=>changeSelection(row.key,e.target.checked)}/></Cell>
          <Cell><CellText as="strong" title={row.name}>{row.name}</CellText><Hint as={CellText} title={row.groupName}>{row.groupName}</Hint></Cell>
          <Cell>{document ? (
            <>
              <SubmissionButton type="button" title={fileName} onClick={()=>setDialog({kind:'document',document})}>
                <CellText>PDF · {fileName}</CellText>
              </SubmissionButton>
              <Hint>{formatDate(document.uploadedAt)}</Hint>
            </>
          ) : '—'}</Cell>
          <Cell><Status $status={status}>{statusLabels[status]}</Status>{status==='Unknown'&&job&&<Hint>Останній відомий стан: {statusLabels[job.status]}</Hint>}{outdated&&<Warning>Рубрику оновлено. Повторний запуск недоступний.</Warning>}{admission&&admission!=='Accepted'&&<Hint>{admissionLabels[admission]}</Hint>}</Cell>
          <Cell>{approved?<><strong>{approved.approvedScore} / {approved.maxScore}</strong><Hint>Відомість: {approved.publishedGrade} / 100</Hint></>:status==='Legacy'&&legacy!==null?<strong>{legacy} / 100</strong>:status==='Finalized'?<Hint>{review?.isError?'Оцінка недоступна':'Завантаження…'}</Hint>:'—'}</Cell>
          <Cell>{document ? (
            <OpenSubmissionButton type="button" aria-label={`Деталі подання · ${row.name} · ${fileName}`}
              title="Деталі подання" onClick={()=>setDialog({kind:'job',documentId:document.id})}>
              <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor"
                strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round">
                <path d="M13 5h6v6m0-6-9 9"/>
                <path d="M19 13v5a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h5"/>
              </svg>
            </OpenSubmissionButton>
          ) : '—'}</Cell>
        </Tr>;
      }):<Tr><Cell colSpan={6}>Нічого не знайдено</Cell></Tr>}</tbody></EvaluationTable></TableScroll>
      <Hint>Оцінка — лише затверджений результат для цього документа. Обробка не публікує оцінку. Вибір стосується документів, максимум {maxBatchSize} за запуск.</Hint>
    </Panel>
    {dialog?.kind === 'launch' && (
      <EvaluationDialog
        title={rubricHeading(dialog.command.rubricVersionId, versions.data ?? [])}
        submissions={dialogSubmissions(dialog.command.documentIds)}
        onClose={closeDialog}
        actions={<>
          <Action type="button" $secondary onClick={closeDialog}>Назад</Action>
          <Action type="button"
                  disabled={locked || !hasRubric || dialog.command.rubricVersionId !== latest?.id ||
                    !dialog.command.documentIds.every(id => eligibleIds.includes(id))}
                  onClick={() => void launch(dialog.command)}>Підтвердити групове оцінювання</Action>
        </>}
      >
        <Hint>Система готує результат для перевірки викладачем.</Hint>
        {latest?.id !== dialog.command.rubricVersionId && (
          <ErrorText>Рубрику оновлено. Поверніться до списку та підтвердьте запуск із новою версією.</ErrorText>
        )}
      </EvaluationDialog>
    )}
    {(dialog?.kind === 'cancelBatch' || dialog?.kind === 'cancelJob') && (
      <EvaluationDialog
        title={rubricHeading(dialog.kind === 'cancelJob' ? dialog.job.rubricVersionId : cancelReceipt?.rubricVersionId,
          versions.data ?? [])}
        submissions={dialogSubmissions(cancellingDocuments)}
        onClose={closeDialog}
        actions={<>
          <Action type="button" $secondary onClick={closeDialog}>Назад</Action>
          <Action type="button" disabled={busy || !cancellingDocuments.length} onClick={() => void cancel()}>
            Скасувати оцінювання
          </Action>
        </>}
      >
        <Hint>{cancellingDocuments.length === 0 ? 'У цьому запуску вже немає подань, які можна скасувати.' :
          dialog.kind === 'cancelBatch' ? 'Скасування стосується лише активних оцінювань, розпочатих у цьому запуску.' :
            'Система скасує оцінювання цього подання, якщо воно ще в черзі або виконується.'}</Hint>
      </EvaluationDialog>
    )}
    {dialog?.kind === 'document' && (
      <EvaluationDialog
        title={rubricHeading(details?.job?.rubricVersionId, versions.data ?? [])}
        submissions={details ? [details.row] : []}
        onClose={closeDialog}
        actions={<Action type="button" $secondary onClick={closeDialog}>Закрити</Action>}
      >
        <PdfPreview key={dialog.document.id} documentId={dialog.document.id}/>
      </EvaluationDialog>
    )}
    {dialog?.kind === 'job' && (
      <EvaluationDialog
        title={rubricHeading(details?.job?.rubricVersionId ?? (details?.status === 'None' ? latest?.id : undefined), versions.data ?? [])}
        submissions={details ? [details.row] : []}
        onClose={closeDialog}
        actions={<>
          <Action type="button" $secondary onClick={closeDialog}>Закрити</Action>
          {detailJob && details?.status!=='Unknown' && canCancelJob(detailJob.status) && (
            <Action type="button" $secondary disabled={busy}
              onClick={()=>setDialog({kind:'cancelJob',job:detailJob})}>Скасувати оцінювання</Action>
          )}
          {detailDocument && (
            <Action as={Link} to={`/assignments/${assignment.id}/evaluation/submissions/${detailDocument.id}`}>
              Відкрити подання
            </Action>
          )}
        </>}
      >
        {details ? <>
          <div><Status $status={details.status}>{statusLabels[details.status]}</Status></div>
          {details.status === 'ReviewRequired' && <Hint>Результат очікує перевірки викладачем.</Hint>}
          {approvedDetails && (
            <div>
              <strong>Затверджено: {approvedDetails.approvedScore} / {approvedDetails.maxScore}</strong>
              <Hint>Оцінка у відомості: {approvedDetails.publishedGrade} / 100</Hint>
            </div>
          )}
          {details.status === 'Finalized' && !approvedDetails && (
            <Hint>{details.review?.isError ? 'Не вдалося завантажити оцінку.' : 'Завантаження оцінки…'}</Hint>
          )}
          {legacyDetails !== null && <strong>Оцінка у відомості: {legacyDetails} / 100</strong>}
          {isOutdated(details.job, latest?.id) && <Hint>Для цього подання використано попередню версію рубрики.</Hint>}
        </> : <Hint>Подання недоступне.</Hint>}
      </EvaluationDialog>
    )}
  </AssignmentPage>;
}
function ReceiptSummary({receipt, unavailable, busy, onCancel}: {receipt: AtomicBatchReceipt; unavailable: boolean; busy: boolean; onCancel:()=>void}) {
  const admitted = receipt.accepted+receipt.existing;
  const completed = completedJobs(receipt);
  return <Panel aria-label="Останній запуск"><Row style={{justifyContent:'space-between'}}><div><strong>Останній запуск · {completed} з {admitted} оброблено</strong><Hint>Прийнято: {receipt.accepted} · Існуючі: {receipt.existing} · Відхилено: {receipt.rejected} · Активні: {receipt.active}</Hint></div>{canCancelBatch(receipt)&&<Action type="button" $secondary disabled={busy||unavailable} onClick={onCancel}>Скасувати запуск</Action>}</Row>{admitted>0&&<Progress value={completed} max={admitted} aria-label="Завершено обробку"/>}{receipt.missingJobs>0&&<ErrorText>Недоступних робіт: {receipt.missingJobs}</ErrorText>}{unavailable&&<ErrorText>Не вдалося оновити квитанцію. Показано останній відомий стан.</ErrorText>}</Panel>;
}
