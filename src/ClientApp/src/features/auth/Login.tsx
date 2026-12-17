import {isAxiosError} from 'axios';
import styled from 'styled-components';
import {useForm} from 'react-hook-form';
import {useAuthContext} from "../../auth/AuthProvider.tsx";
import {FormInput} from '../../components/form/FormInput';
import {FormSubmitButton} from '../../components/form/FormSubmitButton';
import {AuthCard, AuthContainer, AuthDescription, AuthFooter, AuthHeader, AuthLink, AuthTitle, Form} from './styles';
import {useState} from "react";
import {LoginForm} from "./types.ts";

const LoginError = styled.p`
  margin: 0;
  color: ${props => props.theme.colors.danger};
`;

export function LoginPage() {
  const {login} = useAuthContext();
  const [error, setError] = useState<string | null>(null);

  const {
    register,
    handleSubmit,
    formState: {errors, isSubmitting},
  } = useForm<LoginForm>();

  const onSubmit = async (data: LoginForm) => {
    try {
      setError(null);
      await login(data);
      window.location.replace("/");
    } catch (err) {
      setError(isAxiosError(err) && err.response?.status === 401
        ? "Неправильна адреса електронної пошти або пароль."
        : "Не вдалося увійти. Спробуйте ще раз пізніше.");
    }
  };

  return (
    <AuthContainer>
      <AuthCard>
        <AuthHeader>
          <AuthTitle>З поверненням!</AuthTitle>
          <AuthDescription>Увійдіть до свого облікового запису</AuthDescription>
        </AuthHeader>

        <Form onSubmit={handleSubmit(onSubmit)}>
          <FormInput
            label="Електронна пошта"
            name="email"
            type="email"
            register={register}
            rules={{
              required: 'Електронна пошта обов\'язкова',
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
              required: 'Пароль обов\'язковий',
              minLength: {
                value: 3,
                message: 'Пароль повинен містити щонайменше 6 символів'
              }
            }}
            errors={errors}
            placeholder="••••••••"
          />

          {error && <LoginError role="alert">{error}</LoginError>}

          <FormSubmitButton
            isSubmitting={isSubmitting}
            text="Увійдіть в систему"
            loadingText="Виконуємо вхід..."
          />
        </Form>

        <AuthFooter>
          Не маю облікового запису{' '}
          <AuthLink to="/register">Створити акаунт</AuthLink>
        </AuthFooter>
      </AuthCard>
    </AuthContainer>
  );
}
