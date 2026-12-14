import {useRef, useState} from 'react';
import {useParams} from 'react-router-dom';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import axios from 'axios';
import styled from 'styled-components';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {DiscardDraftButton, DraftStatus} from '../../../components/form/DraftStatus.tsx';
import {Modal} from '../../../components/shared/Modal.tsx';
import {useDocuments} from '../../../hooks/useDocuments.ts';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import {getRubric, listRubrics, publishRubric} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import type {AtomicRubricVersionSummary} from '../../../types/AtomicRubricTypes.ts';
import {Action, AssignmentPage, AssignmentPageHeader, ErrorText, Hint, Panel, Row} from './SetupStyles.ts';
import {RubricEditor, RubricReadOnly} from './RubricEditor.tsx';
import {isRubricPublication, rubricPublicationKey} from './rubricPublication.ts';
import {buildRubric, draftFromRubric, emptyRubric, isRubricDraft, rubricDraftKey} from './rubricDraft.ts';

const EditorFields = styled.fieldset`
  display: grid;
  gap: 1rem;
  border: 0;
  min-width: 0;
`;

export default function AtomicRubricPage() {
  const {assignmentId = ''} = useParams();
  const {user: {data: user}} = useAuthContext();

  if (user?.role.toLowerCase() !== 'teacher') {
    return <AssignmentPage>Доступно лише викладачам.</AssignmentPage>;
  }

  const storageKey = rubricDraftKey(user.id, assignmentId);
  return <AssignmentRubric key={storageKey} assignmentId={assignmentId} storageKey={storageKey}/>;
}

type Confirmation = 'preview' | 'submissions' | 'unknown';

function AssignmentRubric({assignmentId, storageKey}: {assignmentId: string; storageKey: string}) {
  const {getAssignmentByIdQuery: assignment} = useAssignments({assignmentId});
  const cache = useQueryClient();
  const versionsKey = ['atomicRubrics', assignmentId];
  const versions = useQuery({
    queryKey: versionsKey,
    queryFn: () => listRubrics(assignmentId),
    enabled: !!assignmentId,
  });
  const publishedVersions = versions.data ?? [];
  const latestId = publishedVersions[0]?.id;
  const latest = useQuery({
    queryKey: [...versionsKey, latestId],
    queryFn: () => getRubric(assignmentId, latestId!),
    enabled: !!latestId,
  });
  const {getDocumentsByAssignmentIdQuery: submissions} = useDocuments({assignmentId: latestId ? assignmentId : undefined});
  const {draft: storedDraft, saveDraft, clearDraft, storageError} = useLocalDraft(storageKey, isRubricDraft);
  const [confirm, setConfirm] = useState<Confirmation | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const {
    draft: pendingPublication,
    saveDraft: savePublication,
    clearDraft: clearPublication,
    storageError: publicationStorageError,
  } = useLocalDraft(rubricPublicationKey(storageKey), isRubricPublication);
  const [historyOpen, setHistoryOpen] = useState(false);
  const gate = useRef(false);

  const draft = storedDraft ?? emptyRubric();
  const editing = !!storedDraft || !latestId;
  const definition = buildRubric(assignment.data?.description ?? '', draft);
  const editableDraft = latest.data ? draftFromRubric(latest.data.definition) : null;
  const hasChanges = !latestId || !editableDraft || JSON.stringify(draft) !== JSON.stringify(editableDraft) ||
    latest.data?.definition.question !== definition?.question;

  async function save(confirmed = false) {
    if (gate.current || (!pendingPublication && (!definition || !hasChanges))) return;
    gate.current = true;
    setBusy(true);
    setError('');

    let publication = pendingPublication;
    try {
      if (!publication && latestId && !confirmed) {
        const result = await submissions.refetch();
        if (!result.isSuccess || result.data.length > 0) {
          setConfirm(result.isSuccess ? 'submissions' : 'unknown');
          return;
        }
      }

      if (!publication && definition) {
        publication = {id: crypto.randomUUID(), definition};
        savePublication(publication);
      }
      if (!publication) return;

      const published = await publishRubric(assignmentId, publication.definition, publication.id);
      cache.setQueryData([...versionsKey, published.id], published);
      cache.setQueryData<AtomicRubricVersionSummary[]>(versionsKey, previous =>
        [published, ...(previous ?? []).filter(item => item.id !== published.id)]
          .sort((a, b) => Date.parse(b.publishedAtUtc) - Date.parse(a.publishedAtUtc) || b.id.localeCompare(a.id)));
      clearPublication(publication);
      if (storedDraft && (!definition || JSON.stringify(definition) === JSON.stringify(publication.definition))) {
        clearDraft(storedDraft);
      }
      setConfirm(null);
      void cache.invalidateQueries({queryKey: versionsKey});
    } catch (cause) {
      const status = axios.isAxiosError(cause) ? cause.response?.status : undefined;
      setError('Публікацію не підтверджено. Перевірте історію версій.');
      if (publication && status !== undefined && [400, 401, 403, 404, 409].includes(status)) {
        clearPublication(publication);
      }
      await versions.refetch();
    } finally {
      gate.current = false;
      setBusy(false);
    }
  }

  if (versions.isPending || assignment.isPending) return <AssignmentPage>Завантаження...</AssignmentPage>;
  if (versions.isError || assignment.isError || !assignment.data) {
    return <AssignmentPage>Не вдалося отримати рубрики або завдання.</AssignmentPage>;
  }

  return (
    <AssignmentPage>
      <AssignmentPageHeader>
        <div>
          <h2>Рубрика оцінювання</h2>
          <Hint>{assignment.data.title}</Hint>
        </div>
        {(latestId || pendingPublication) && (
          <Row>
            <Action type="button" $secondary onClick={() => {
              if (pendingPublication) void versions.refetch();
              setHistoryOpen(true);
            }}>Історія версій</Action>
            {!editing && !pendingPublication && editableDraft && (
              <Action type="button" onClick={() => saveDraft(editableDraft)}>Редагувати рубрику</Action>
            )}
          </Row>
        )}
      </AssignmentPageHeader>
      {error && <ErrorText role="alert">{error}</ErrorText>}
      {pendingPublication && (
        <Panel>
          <Hint>Підтвердіть результат попередньої спроби публікації.</Hint>
          <Row>
            <Action type="button" disabled={busy} onClick={() => void save(true)}>
              {busy ? 'Перевірка…' : 'Повторити публікацію'}
            </Action>
          </Row>
        </Panel>
      )}
      {editing && !pendingPublication ? (
        confirm && definition ? <>
          <RubricReadOnly definition={definition} showQuestion/>
          {confirm !== 'preview' && (
            <Panel role="alert">
              <strong>{confirm === 'submissions' ? 'До завдання вже є подання' : 'Не вдалося перевірити, чи є подання'}</strong>
              <p>Зміни створять нову версію рубрики. Результати попередніх оцінювань залишаться прив’язаними до своїх версій. Нову версію можна використати для наступного оцінювання.</p>
            </Panel>
          )}
          <Row>
            <Action type="button" $secondary disabled={busy} onClick={() => setConfirm(null)}>Назад</Action>
            <Action type="button" disabled={busy} onClick={() => void save(true)}>
              {busy ? 'Збереження…' : 'Опублікувати'}
            </Action>
          </Row>
        </> : <>
          <EditorFields disabled={busy}>
            <RubricEditor draft={draft} onChange={saveDraft}/>
          </EditorFields>
          <Row>
            {storedDraft && !busy && <DiscardDraftButton onDiscard={() => clearDraft(storedDraft)}/>}
            <DraftStatus saved={!!storedDraft} storageError={storageError}/>
            <Action type="button" disabled={!definition || !hasChanges || busy} onClick={() => {
              if (latestId) void save();
              else setConfirm('preview');
            }}>
              {busy ? 'Збереження…' : latestId ? 'Зберегти зміни' : 'Переглянути'}
            </Action>
          </Row>
        </>
      ) : latestId && <>
        {latest.isLoading ? <Hint>Завантаження рубрики...</Hint> :
          latest.isError ? <ErrorText>Не вдалося отримати рубрику.</ErrorText> :
            latest.data && <RubricReadOnly definition={latest.data.definition}/>}
        {!pendingPublication && latest.data && !editableDraft && (
          <Hint>Редактор не підтримує схему балів цієї версії.</Hint>
        )}
      </>}
      {(publicationStorageError || (storageError && (!editing || confirm || pendingPublication))) && <DraftStatus saved={false} storageError/>}
      {historyOpen && (
        <RubricHistory assignmentId={assignmentId} versions={publishedVersions} onClose={() => setHistoryOpen(false)}/>
      )}
    </AssignmentPage>
  );
}

function RubricHistory({assignmentId, versions, onClose}: {
  assignmentId: string;
  versions: AtomicRubricVersionSummary[];
  onClose: () => void;
}) {
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const version = useQuery({
    queryKey: ['atomicRubrics', assignmentId, selectedId],
    queryFn: () => getRubric(assignmentId, selectedId!),
    enabled: !!selectedId,
  });

  return (
    <Modal title="Історія версій рубрики" onCancel={onClose}>
      <Panel>
        {!versions.length && <Hint>Рубрику ще не опубліковано.</Hint>}
        {versions.map((item, index) => (
          <Row key={item.id}>
            <Action type="button" $secondary aria-pressed={item.id === selectedId} onClick={() => setSelectedId(item.id)}>
              {new Date(item.publishedAtUtc).toLocaleString('uk-UA')} · {item.id.slice(0, 8)}
            </Action>
            {index === 0 && <Hint>Поточна версія</Hint>}
          </Row>
        ))}
        {selectedId && (version.isPending ? <Hint>Завантаження версії...</Hint> :
          version.isError ? <ErrorText>Не вдалося отримати версію.</ErrorText> :
            <RubricReadOnly definition={version.data.definition} showQuestion/>)}
        <Row><Action type="button" $secondary onClick={onClose}>Закрити</Action></Row>
      </Panel>
    </Modal>
  );
}
