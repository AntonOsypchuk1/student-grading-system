import {useRef, useState} from 'react';
import {useParams} from 'react-router-dom';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import axios from 'axios';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useLocalDraft} from '../../../hooks/useLocalDraft.ts';
import {getRubric, listRubrics, publishRubric} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {Action, ErrorText, Hint, Panel, Row, SetupPage} from './SetupStyles.ts';
import {RubricEditor, RubricReadOnly} from './RubricEditor.tsx';
import {buildRubric, emptyRubric, validCriterion, type RubricDraft} from './rubricDraft.ts';

function isRubricDraft(value: unknown): value is RubricDraft {
  return typeof value === 'object' && value !== null &&
    'maxScore' in value && typeof value.maxScore === 'string' &&
    'criteria' in value && Array.isArray(value.criteria) && value.criteria.every(validCriterion);
}

export default function AtomicRubricPage() {
  const {assignmentId = ''} = useParams();
  const {user: {data: user}} = useAuthContext();

  if (user?.role.toLowerCase() !== 'teacher') {
    return <SetupPage>Доступно лише викладачам.</SetupPage>;
  }

  const storageKey = `sgs:rubric-draft:v1:${user.id}:${assignmentId}`;
  return <AssignmentRubric key={storageKey} assignmentId={assignmentId} storageKey={storageKey}/>;
}

function AssignmentRubric({assignmentId, storageKey}: {assignmentId: string; storageKey: string}) {
  const {getAssignmentByIdQuery: assignment} = useAssignments({assignmentId});
  const cache = useQueryClient();
  const versions = useQuery({
    queryKey: ['atomicRubrics', assignmentId],
    queryFn: () => listRubrics(assignmentId),
    enabled: !!assignmentId,
  });
  const {draft: storedDraft, saveDraft, clearDraft, storageError} = useLocalDraft(storageKey, isRubricDraft);
  const [selected, setSelected] = useState('');
  const [editingOverride, setEditing] = useState<boolean | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [uncertain, setUncertain] = useState(false);
  const gate = useRef(false);

  const version = useQuery({
    queryKey: ['atomicRubrics', assignmentId, selected],
    queryFn: () => getRubric(assignmentId, selected),
    enabled: !!selected,
  });
  const draft = storedDraft ?? emptyRubric();
  const hasPublishedVersions = !!versions.data?.length;
  const editing = editingOverride ?? (versions.isSuccess && (!!storedDraft || !hasPublishedVersions));
  const definition = buildRubric(assignment.data?.description ?? '', draft);

  function closeEditor() {
    setEditing(false);
    setConfirm(false);
  }

  async function save() {
    if (gate.current || !definition || uncertain) return;
    gate.current = true;
    setBusy(true);
    setError('');

    try {
      const published = await publishRubric(assignmentId, definition);
      if (storedDraft) clearDraft(storedDraft);
      setSelected(published.id);
      closeEditor();
      await cache.invalidateQueries({queryKey: ['atomicRubrics', assignmentId]});
    } catch (error) {
      const status = axios.isAxiosError(error) ? error.response?.status : undefined;
      setError('Публікацію не підтверджено. Перевірте список версій.');
      if (status !== 400 && status !== 401 && status !== 403 && status !== 404) setUncertain(true);
      await versions.refetch();
    } finally {
      gate.current = false;
      setBusy(false);
    }
  }

  if (versions.isPending || assignment.isPending) return <SetupPage>Завантаження...</SetupPage>;
  if (versions.isError || assignment.isError || !assignment.data) {
    return <SetupPage>Не вдалося отримати рубрики або завдання.</SetupPage>;
  }

  return (
    <SetupPage>
      <h2>Рубрика оцінювання</h2>
      <Hint>{assignment.data.title}</Hint>
      {(hasPublishedVersions || !editing || uncertain) && (
        <Panel>
          <h3>Опубліковані версії</h3>
          {!hasPublishedVersions && <Hint>Рубрику ще не опубліковано.</Hint>}
          {versions.data?.map(item => (
            <Row key={item.id}>
              <Action type="button" $secondary disabled={busy} onClick={() => {
                setSelected(item.id);
                closeEditor();
              }}>
                {new Date(item.publishedAtUtc).toLocaleString('uk-UA')} · {item.id.slice(0, 8)}
              </Action>
            </Row>
          ))}
          {!editing && !uncertain && (
            <Action type="button" onClick={() => setEditing(true)}>
              {storedDraft ? 'Продовжити чернетку' : '+ Створити рубрику'}
            </Action>
          )}
        </Panel>
      )}
      {error && <ErrorText role="alert">{error}</ErrorText>}
      {storageError && <ErrorText role="alert">Не вдалося оновити чернетку в цьому браузері.</ErrorText>}
      {uncertain && <>
        <Hint>Щоб уникнути дублювання, повторна публікація заблокована до перевірки результату.</Hint>
        <Action type="button" $secondary onClick={() => void versions.refetch()}>Оновити список версій</Action>
      </>}
      {editing && !uncertain ? (
        confirm && definition ? <>
          <RubricReadOnly definition={definition} showQuestion/>
          <Hint>Опублікована версія є незмінною. Підтвердіть публікацію.</Hint>
          <Row>
            <Action type="button" $secondary disabled={busy} onClick={() => setConfirm(false)}>Назад</Action>
            <Action type="button" disabled={busy} onClick={() => void save()}>Опублікувати</Action>
          </Row>
        </> : <>
          <RubricEditor draft={draft} onChange={saveDraft}/>
          <Row>
            {storedDraft && (
              <Action type="button" $secondary onClick={() => {
                if (window.confirm('Видалити чернетку рубрики?')) clearDraft(storedDraft);
              }}>Видалити чернетку</Action>
            )}
            {storedDraft && !storageError && <Hint role="status" style={{flex: 1}}>Чернетку збережено</Hint>}
            <Action type="button" disabled={!definition} onClick={() => setConfirm(true)}>Переглянути</Action>
          </Row>
        </>
      ) : selected && (
        version.isLoading ? <Hint>Завантаження версії...</Hint> :
          version.isError ? <ErrorText>Не вдалося отримати версію.</ErrorText> :
            version.data ? <RubricReadOnly definition={version.data.definition} showQuestion/> : null
      )}
    </SetupPage>
  );
}
