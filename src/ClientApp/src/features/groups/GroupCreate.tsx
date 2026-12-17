import {useEffect, useState} from 'react';
import {useForm} from 'react-hook-form';
import {Navigate} from 'react-router-dom';
import {useAuthContext} from '../../auth/AuthProvider.tsx';
import {useNavigation} from '../../context/NavigationContext.tsx';
import {useGroups} from '../../hooks/useGroups.ts';
import {Modal} from '../../components/shared/Modal.tsx';
import type {StudentsGroupDto} from '../../types/GroupTypes.ts';
import {Action, ErrorText, Field, Panel, Row, SetupPage} from '../assignments/setup/SetupStyles.ts';

type GroupForm = {
  name: string;
  description: string;
};

export default function GroupCreate() {
  const {user} = useAuthContext();
  const {setLinks} = useNavigation();

  useEffect(() => { setLinks([]); }, [setLinks]);

  if (user.data?.role.toLowerCase() !== 'admin') {
    return <Navigate to="/" replace/>;
  }

  return (
    <SetupPage>
      <h2>Створення навчальної групи</h2>
      <GroupCreateForm/>
    </SetupPage>
  );
}

export function GroupCreateForm({picker}: {picker?: {
  onBack: () => void;
  onCreated: (group: StudentsGroupDto) => void;
}}) {
  const {createGroupMutation} = useGroups({});
  const [createdName, setCreatedName] = useState<string | null>(null);
  const {register, handleSubmit, reset, formState: {errors, isSubmitting}} = useForm<GroupForm>({
    defaultValues: {name: '', description: ''},
  });

  const createGroup = async ({name, description}: GroupForm) => {
    setCreatedName(null);
    try {
      const group = await createGroupMutation.mutateAsync({
        name: name.trim(),
        description: description.trim() || null,
      });
      if (picker) return picker.onCreated(group);
      reset();
      setCreatedName(group.name);
    } catch {
      // React Query exposes the failed mutation below.
    }
  };

  const form = (
    <Panel as="form" onSubmit={handleSubmit(createGroup)}>
      <Field>
        Назва групи
        <input
          {...register('name', {
            validate: value => value.trim().length >= 3 || 'Введіть щонайменше 3 символи.',
            maxLength: {value: 100, message: 'Назва має містити до 100 символів.'},
          })}
          maxLength={100}
          disabled={isSubmitting}
        />
      </Field>
      {errors.name && <ErrorText role="alert">{errors.name.message}</ErrorText>}
      <Field>
        Опис (необов’язково)
        <textarea {...register('description')} rows={4} maxLength={500} disabled={isSubmitting}/>
      </Field>
      {createGroupMutation.isError && (
        <ErrorText role="alert">Не вдалося створити групу. Перевірте дані та спробуйте ще раз.</ErrorText>
      )}
      {createdName && <p role="status">Групу «{createdName}» створено.</p>}
      <Row>
        {picker && <Action type="button" $secondary disabled={isSubmitting} onClick={picker.onBack}>Назад</Action>}
        <Action type="submit" disabled={isSubmitting}>
          {isSubmitting ? 'Створення…' : 'Створити групу'}
        </Action>
      </Row>
    </Panel>
  );

  return picker ? (
    <Modal title="Створити групу" onCancel={() => { if (!isSubmitting) picker.onBack(); }}>
      {form}
    </Modal>
  ) : form;
}
