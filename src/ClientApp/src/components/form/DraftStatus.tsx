import styled from 'styled-components';

const Message = styled.p<{ $error: boolean }>`
  flex: 1;
  margin: 0;
  font-size: .875rem;
  color: ${p => p.$error ? p.theme.colors.danger : p.theme.colors.gray[500]};
`;

export function DraftStatus({saved, storageError}: {saved: boolean; storageError: boolean}) {
  if (storageError) {
    return <Message $error role="alert">Не вдалося оновити чернетку в цьому браузері.</Message>;
  }
  return saved ? <Message $error={false} role="status">Чернетку збережено</Message> : null;
}

export const FillExampleButton = styled.button.attrs({type: 'button'})`
  color: ${p => p.theme.colors.primary};
  font-size: .875rem;
  text-decoration: underline;
  text-underline-offset: .15em;

  &:hover:not(:disabled) {
    color: ${p => p.theme.colors.primaryHover};
  }

  &:disabled {
    color: ${p => p.theme.colors.gray[500]};
    cursor: not-allowed;
  }
`;

export function DiscardDraftButton({onDiscard}: {onDiscard: () => void}) {
  return (
    <FillExampleButton onClick={() => {
      if (window.confirm('Видалити чернетку?')) onDiscard();
    }}>
      Видалити чернетку
    </FillExampleButton>
  );
}
