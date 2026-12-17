import {useRef, useState} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import {useForm} from 'react-hook-form';
import styled from 'styled-components';
import {Modal} from '../../../components/shared/Modal.tsx';
import {GroupCreateForm} from '../../groups/GroupCreate.tsx';
import {FormSelect} from '../../../components/form/FormSelect.tsx';
import {getAllGroups, getGroupsByCourseId} from '../../../api/apiEndpoints/StudentsGroupApi.ts';
import {assignGroupToCourse} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {Action, ErrorText, Hint, Panel, Row} from '../../assignments/setup/SetupStyles.ts';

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
  const [creating, setCreating] = useState(false);
  const {register, handleSubmit, watch, reset, formState: {errors}} = useForm<{groupId: string}>({
    defaultValues: {groupId: ''},
  });
  const selected = watch('groupId');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const requestInProgress = useRef(false);
  const cache = useQueryClient();
  const query = useQuery({queryKey: ['availableCourseGroups'], queryFn: getAllGroups});
  const available = (query.data ?? []).filter(group => !linkedIds.includes(group.id));
  const canAdd = available.some(group => group.id === selected);

  async function add({groupId}: {groupId: string}) {
    if (requestInProgress.current || !available.some(group => group.id === groupId)) return;
    requestInProgress.current = true;
    setBusy(true);
    setError('');

    try {
      const alreadyLinked = (await getGroupsByCourseId(courseId)).some(group => group.id === groupId);
      if (!alreadyLinked) await assignGroupToCourse(courseId, groupId);

      const groups = await getGroupsByCourseId(courseId);
      if (!groups.some(group => group.id === groupId)) {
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

  if (creating) {
    return <GroupCreateForm picker={{
      onBack: () => setCreating(false),
      onCreated: group => {
        reset({groupId: group.id});
        setCreating(false);
      },
    }}/>;
  }

  return (
    <Modal title="Додати групу до курсу" onCancel={close}>
      <Panel as="form" onSubmit={handleSubmit(add)}>
        {query.isPending ? (
          <Hint>Завантаження груп...</Hint>
        ) : query.isError ? (
          <ErrorText role="alert">Не вдалося отримати групи.</ErrorText>
        ) : available.length ? (
          <FormSelect
            label="Доступні групи"
            name="groupId"
            placeholder="Оберіть групу"
            options={available.map(group => ({value: group.id, label: group.name}))}
            register={register}
            rules={{required: 'Оберіть групу'}}
            errors={errors}
            disabled={busy}
          />
        ) : <Hint>Немає груп, доступних для додавання.</Hint>}
        {error && <ErrorText role="alert">{error}</ErrorText>}
        <Row>
          <Action type="button" $secondary disabled={busy} onClick={() => {
            setError('');
            setCreating(true);
          }}>Створити групу</Action>
          <Action type="button" $secondary disabled={busy} onClick={close}>Скасувати</Action>
          <Action type="submit" disabled={busy || !canAdd || !query.isSuccess}>
            {busy ? 'Додавання…' : 'Додати'}
          </Action>
        </Row>
      </Panel>
    </Modal>
  );
}
