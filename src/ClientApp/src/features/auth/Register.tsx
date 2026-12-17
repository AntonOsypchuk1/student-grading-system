import {useForm} from 'react-hook-form';
import {useQuery} from '@tanstack/react-query';
import {getRegistrationGroups} from '../../api/apiEndpoints/StudentsGroupApi';
import {ErrorText} from '../assignments/setup/SetupStyles';
import {FormInput} from '../../components/form/FormInput';
import {FormSelect} from '../../components/form/FormSelect';
import {FormSubmitButton} from '../../components/form/FormSubmitButton';
import {AuthCard, AuthContainer, AuthFooter, AuthHeader, AuthLink, AuthTitle, Form} from './styles';
import {useAuthContext} from "../../auth/AuthProvider.tsx";
import {useState} from 'react';
import {RegisterForm} from "./types.ts";

const roleOptions = [
  {value: 'Student', label: 'Student'},
  {value: 'Teacher', label: 'Teacher'}
];

export function RegisterPage() {
  const {register: registerUser} = useAuthContext();
  const [error, setError] = useState<string | null>(null);

  const {
    register,
    getValues,
    watch,
    handleSubmit,
    formState: {errors, isSubmitting},
  } = useForm<RegisterForm>({shouldUnregister: true});

  const isStudent = watch('role') === 'Student';
  const groups = useQuery({
    queryKey: ['registrationGroups'],
    queryFn: getRegistrationGroups,
    enabled: isStudent,
  });
  const groupsUnavailable = isStudent && (!groups.isSuccess || !groups.data.length);

  const onSubmit = async ({fullName, email, password, role, groupId}: RegisterForm) => {
    if (groupsUnavailable) return;
    setError(null);
    try {
      await registerUser({fullName, email, password, role, groupId: role === 'Student' ? groupId : undefined});
      window.location.replace("/login");
    } catch {
      setError("Реєстрація не вдалася. Будь ласка, спробуйте ще раз.");
    }
  };

  return (
    <AuthContainer>
      <AuthCard>
        <AuthHeader>
          <AuthTitle>Створити обліковий запис</AuthTitle>
        </AuthHeader>

        <Form onSubmit={handleSubmit(onSubmit)}>
          <FormInput
            label="Повне імʼя"
            name="fullName"
            register={register}
            rules={{required: 'Необхідно вказати повне ім\'я'}}
            errors={errors}
            placeholder="John Doe"
          />

          <FormInput
            label="Електронна пошта"
            name="email"
            type="email"
            register={register}
            rules={{
              required: 'Обов\'язкова наявність електронної пошти',
              pattern: {
                value: /^[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}$/i,
                message: 'Неправильна адреса електронної пошти'
              }
            }}
            errors={errors}
            placeholder="your@email.com"
          />

          <FormInput
            label="Пароль"
            name="password"
            type="password"
            register={register}
            rules={{
              required: 'Необхідно ввести пароль',
              minLength: {
                value: 6,
                message: 'Пароль повинен містити щонайменше 6 символів'
              }
            }}
            errors={errors}
            placeholder="••••••••"
          />

          <FormInput
            label="Підтвердження пароля"
            name="confirmPassword"
            type="password"
            register={register}
            rules={{
              required: 'Підтвердьте пароль',
              validate: value => value === getValues('password') || 'Паролі не збігаються',
            }}
            errors={errors}
            placeholder="••••••••"
          />

          <FormSelect
            label="Роль"
            name="role"
            options={roleOptions}
            register={register}
            rules={{required: 'Роль обов\'язкова'}}
            errors={errors}
          />

          {isStudent && (groups.isPending ? (
            <p role="status">Завантаження груп…</p>
          ) : groups.isError ? (
            <ErrorText role="alert">Не вдалося завантажити групи.</ErrorText>
          ) : groups.data.length === 0 ? (
            <ErrorText role="alert">Груп ще немає. Попросіть викладача створити групу перед реєстрацією.</ErrorText>
          ) : (
            <FormSelect
              label="Навчальна група"
              name="groupId"
              placeholder="Оберіть групу"
              options={groups.data.map(group => ({value: group.id, label: group.name}))}
              register={register}
              rules={{required: 'Оберіть групу'}}
              errors={errors}
            />
          ))}
          {groupsUnavailable && !groups.isFetching && (
            <button type="button" onClick={() => groups.refetch()}>Оновити список груп</button>
          )}
          {error && <ErrorText role="alert">{error}</ErrorText>}

          <FormSubmitButton
            isSubmitting={isSubmitting}
            disabled={groupsUnavailable}
            text="Створити акаунт"
            loadingText="Створюємо акаунт..."
          />
        </Form>

        <AuthFooter>
          Вже маєте обліковий запис?{' '}
          <AuthLink to="/login">Увійдіть в систему</AuthLink>
        </AuthFooter>
      </AuthCard>
    </AuthContainer>
  );
}
