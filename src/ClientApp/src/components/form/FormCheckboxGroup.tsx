import type {ReactNode} from 'react';
import styled from 'styled-components';

const GroupField = styled.fieldset`
  border: 0;
  margin: 0;
  min-width: 0;
  padding: 0;

  legend {
    font-weight: 500;
    padding: 0;
  }

  &:disabled {
    opacity: .65;
  }
`;

const Options = styled.div`
  margin: .5rem 0;
  border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 4px;
  overflow: hidden;
`;

const Option = styled.label<{ $highlighted: boolean }>`
  display: flex;
  align-items: center;
  gap: .75rem;
  padding: .625rem .75rem;
  cursor: pointer;

  & + & {
    border-top: 1px solid ${p => p.theme.colors.gray[300]};
  }

  background: ${p => p.$highlighted ? p.theme.colors.gray[50] : p.theme.colors.white};
  font-weight: ${p => p.$highlighted ? 500 : 400};

  &:hover, &:focus-within {
    background: ${p => p.theme.colors.gray[100]};
  }

  &:has(input:disabled) {
    cursor: default;
  }

  input {
    appearance: auto;
    flex: 0 0 auto;
    width: 1rem;
    height: 1rem;
    margin: 0;
    accent-color: ${p => p.theme.colors.primary};
  }

  input:focus-visible {
    outline: 2px solid ${p => p.theme.colors.primary};
    outline-offset: 2px;
  }
`;

export function FormCheckboxGroup({legend, disabled, children, footer}: {
  legend: string;
  disabled?: boolean;
  children: ReactNode;
  footer?: ReactNode;
}) {
  return (
    <GroupField disabled={disabled}>
      <legend>{legend}</legend>
      <Options>{children}</Options>
      {footer}
    </GroupField>
  );
}

export function FormCheckboxOption({label, checked, onChange, disabled, indeterminate = false, highlighted = false}: {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  indeterminate?: boolean;
  highlighted?: boolean;
}) {
  return (
    <Option $highlighted={highlighted}>
      <input
        type="checkbox"
        checked={checked}
        disabled={disabled}
        ref={input => {
          if (input) input.indeterminate = indeterminate;
        }}
        onChange={event => onChange(event.target.checked)}
      />
      {label}
    </Option>
  );
}
