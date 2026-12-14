import {useEffect, useId, useRef, type ReactNode} from 'react';
import styled from 'styled-components';

const Dialog = styled.dialog`
  position: fixed;
  inset: 0;
  margin: auto;
  width: min(680px, 94vw);
  max-height: 85vh;
  overflow: auto;
  border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 8px;
  padding: 1.25rem;
  background: ${p => p.theme.colors.white};
  color: ${p => p.theme.colors.gray[800]};

  &::backdrop {
    background: #11182766;
  }
`;

const Title = styled.h2`
  margin: 0 0 1rem;
  font-size: 1.25rem;
`;

export function Modal({title, onCancel, children}: {
  title: string;
  onCancel: () => void;
  children: ReactNode;
}) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    dialog?.showModal();
    return () => dialog?.close();
  }, []);

  return (
    <Dialog ref={dialogRef} aria-labelledby={titleId} onCancel={event => {
      event.preventDefault();
      onCancel();
    }}>
      <Title id={titleId}>{title}</Title>
      {children}
    </Dialog>
  );
}
