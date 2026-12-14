import {useRef, useState} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import styled from 'styled-components';
import {Modal} from '../../../components/shared/Modal.tsx';
import {getAllGroups, getGroupsByCourseId} from '../../../api/apiEndpoints/StudentsGroupApi.ts';
import {assignGroupToCourse} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {Action, ErrorText, Field, Hint, Panel, Row} from '../../assignments/setup/SetupStyles.ts';

const AddButton = styled(Action)`
  display: inline-grid;
  place-items: center;
  width: 2rem;
  height: 2rem;
  padding: 0;
  font-size: 1.25rem;
  line-height: 1;
`;

type GroupPickerProps = {courseId: string; linkedIds: string[]};

export function CourseGroupPicker(props: GroupPickerProps) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <AddButton type="button" $secondary aria-label="Додати групу" title="Додати групу"
        onClick={() => setOpen(true)}>
        <span aria-hidden="true">+</span>
      </AddButton>
      {open && <GroupPickerForm {...props} onClose={() => setOpen(false)}/>}
    </>
  );
}

function GroupPickerForm({courseId, linkedIds, onClose}: GroupPickerProps & {onClose: () => void}) {
  const [selected, setSelected] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const requestInProgress = useRef(false);
  const cache = useQueryClient();
  const query = useQuery({queryKey: ['availableCourseGroups'], queryFn: getAllGroups});
  const available = (query.data ?? []).filter(group => !linkedIds.includes(group.id));
  const canAdd = available.some(group => group.id === selected);

  async function add() {
    if (requestInProgress.current || !canAdd) return;
    requestInProgress.current = true;
    setBusy(true);
    setError('');

    try {
      const alreadyLinked = (await getGroupsByCourseId(courseId)).some(group => group.id === selected);
      if (!alreadyLinked) await assignGroupToCourse(courseId, selected);

      const groups = await getGroupsByCourseId(courseId);
      if (!groups.some(group => group.id === selected)) {
        throw new Error('Group link was not confirmed.');
      }

      cache.setQueryData(['groups', courseId], groups);
      onClose();
    } catch {
      setError('Не вдалося підтвердити додавання групи. Перевірте список груп перед повторною спробою.');
    } finally {
      await Promise.all([
        cache.invalidateQueries({queryKey: ['groups']}),
        cache.invalidateQueries({queryKey: ['courses']}),
      ]);
      requestInProgress.current = false;
      setBusy(false);
    }
  }

  const close = () => { if (!busy) onClose(); };

  return (
    <Modal title="Додати групу до курсу" onCancel={close}>
      <Panel as="form" onSubmit={event => {
        event.preventDefault();
        void add();
      }}>
        {query.isPending ? (
          <Hint>Завантаження груп...</Hint>
        ) : query.isError ? (
          <ErrorText role="alert">Не вдалося отримати групи.</ErrorText>
        ) : available.length ? (
          <Field>Доступні групи
            <select value={canAdd ? selected : ''} disabled={busy} onChange={event => setSelected(event.target.value)}>
              <option value="">Оберіть групу</option>
              {available.map(group => <option key={group.id} value={group.id}>{group.name}</option>)}
            </select>
          </Field>
        ) : <Hint>Немає груп, доступних для додавання.</Hint>}
        {error && <ErrorText role="alert">{error}</ErrorText>}
        <Row>
          <Action type="button" $secondary disabled={busy} onClick={close}>Скасувати</Action>
          <Action type="submit" disabled={busy || !canAdd || !query.isSuccess}>
            {busy ? 'Додавання…' : 'Додати'}
          </Action>
        </Row>
      </Panel>
    </Modal>
  );
}
