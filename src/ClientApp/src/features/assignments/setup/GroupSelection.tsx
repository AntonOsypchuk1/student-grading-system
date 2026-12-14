import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {Hint} from './SetupStyles.ts';

export function GroupSelection({groups, value, onChange, disabled = false}: {
  groups: StudentsGroupDto[]; value: string[]; onChange: (ids: string[]) => void; disabled?: boolean;
}) {
  const all = groups.length > 0 && groups.every(g => value.includes(g.id));
  return <fieldset disabled={disabled} style={{border: 0, padding: 0, minWidth: 0}}>
    <legend>Навчальні групи</legend>
    <label style={{display: 'block', margin: '.5rem 0'}}><input type="checkbox" checked={all}
      onChange={e => onChange(e.target.checked ? groups.map(g => g.id) : [])}/> Усі групи курсу</label>
    {groups.map(group => <label key={group.id} style={{display: 'block', margin: '.5rem 0'}}>
      <input type="checkbox" checked={value.includes(group.id)} onChange={e => onChange(e.target.checked
        ? [...new Set([...value, group.id])] : value.filter(id => id !== group.id))}/> {group.name}
    </label>)}
    <Hint>Вибрано {groups.filter(g => value.includes(g.id)).length} з {groups.length} груп</Hint>
  </fieldset>;
}
