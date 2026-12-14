import {FormCheckboxGroup, FormCheckboxOption} from '../../../components/form/FormCheckboxGroup.tsx';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {Hint} from './SetupStyles.ts';

export function GroupSelection({groups, value, onChange, disabled = false}: {
  groups: StudentsGroupDto[];
  value: string[];
  onChange: (ids: string[]) => void;
  disabled?: boolean;
}) {
  const selectedCount = groups.filter(group => value.includes(group.id)).length;
  const allSelected = groups.length > 0 && selectedCount === groups.length;

  return (
    <FormCheckboxGroup
      legend="Навчальні групи"
      disabled={disabled}
      footer={<Hint>Вибрано {selectedCount} з {groups.length} груп</Hint>}
    >
      <FormCheckboxOption
        label="Усі групи курсу"
        highlighted
        checked={allSelected}
        disabled={!groups.length}
        indeterminate={selectedCount > 0 && !allSelected}
        onChange={checked => onChange(checked ? groups.map(group => group.id) : [])}
      />
      {groups.map(group => (
        <FormCheckboxOption
          key={group.id}
          label={group.name}
          checked={value.includes(group.id)}
          onChange={checked => onChange(checked
            ? [...new Set([...value, group.id])]
            : value.filter(id => id !== group.id))}
        />
      ))}
    </FormCheckboxGroup>
  );
}
