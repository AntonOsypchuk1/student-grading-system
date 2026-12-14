import styled from 'styled-components';
import {Sidebar, SidebarItem, SidebarList} from '../../../components/shared/StyledComponents.ts';
import type {StudentsGroupDto} from '../../../types/GroupTypes.ts';

const GroupButton = styled(SidebarItem)`
  width: 100%;
  text-align: start;
  font-size: inherit;
`;

interface GroupsSidebarProps {
  groups: StudentsGroupDto[];
  selectedGroupId: string | null;
  onGroupSelect: (groupId: string | null) => void;
  includeAll?: boolean;
}

export default function GroupsSidebar({groups, selectedGroupId, onGroupSelect, includeAll = true}: GroupsSidebarProps) {
  const choices = groups.map(group => ({id: group.id, name: group.name}));
  const options = includeAll ? [{id: null, name: 'Усі групи'}, ...choices] : choices;

  return (
    <Sidebar>
      <h3>Групи</h3>
      <SidebarList>
        {options.map(group => {
          const active = selectedGroupId === group.id;
          return (
            <li key={group.id ?? 'all'}>
              <GroupButton as="button" type="button" isActive={active} aria-pressed={active}
                onClick={() => onGroupSelect(group.id)}>
                {group.name}
              </GroupButton>
            </li>
          );
        })}
      </SidebarList>
    </Sidebar>
  );
}
