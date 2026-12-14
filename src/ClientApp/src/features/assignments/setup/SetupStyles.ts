import styled from 'styled-components';
import {compactButton} from '../../../styles/compactButton.ts';

export const SetupPage = styled.section`
  max-width: 900px; margin: 0 auto; padding: 1rem; max-height: 77vh; overflow: auto;
  display: flex; flex-direction: column; gap: 1rem;
  color: ${p => p.theme.colors.gray[800]};
  h2, h3 { margin: 0; }
`;
export const Panel = styled.div`
  background: ${p => p.theme.colors.white}; border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 8px; padding: 1rem; display: flex; flex-direction: column; gap: .75rem;
`;
export const Row = styled.div`display: flex; gap: .75rem; align-items: center; flex-wrap: wrap;`;
export const AssignmentPage = styled(SetupPage)`max-width: 100%;`;
export const AssignmentPageHeader = styled(Row)`
  padding: 0 1rem;

  > :first-child {
    flex: 1 1 15rem;
    min-width: 0;
    overflow-wrap: anywhere;
  }

  > :nth-child(2) { margin-inline-start: auto; }
`;
export const Field = styled.label`
  display: flex; flex-direction: column; gap: .5rem; font-weight: 500; flex: 1;
  input, textarea, select { font: inherit; font-weight: 400; padding: .625rem; border: 1px solid ${p => p.theme.colors.gray[300]}; border-radius: 4px; width: 100%; box-sizing: border-box; }
  textarea { resize: vertical; }
`;
export const Action = styled.button<{ $secondary?: boolean }>`
  border-radius: 4px; cursor: pointer; font: inherit; font-weight: 500;
  ${compactButton}
  border: 1px solid ${p => p.$secondary ? p.theme.colors.gray[300] : p.theme.colors.primary};
  background: ${p => p.$secondary ? p.theme.colors.white : p.theme.colors.primary};
  color: ${p => p.$secondary ? p.theme.colors.gray[800] : p.theme.colors.white};
  &:disabled { opacity: .5; cursor: not-allowed; }
`;
export const ErrorText = styled.p`color: ${p => p.theme.colors.danger}; font-size: .875rem; margin: 0;`;
export const Hint = styled.p`color: ${p => p.theme.colors.gray[500]}; font-size: .875rem; margin: 0;`;
