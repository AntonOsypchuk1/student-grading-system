import styled from 'styled-components';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {ErrorText, Hint, Row} from '../../assignments/setup/SetupStyles.ts';
import {CourseGroupPicker} from './CourseGroupPicker.tsx';

type CourseGroup = Pick<StudentsGroupDto, 'id' | 'name'> & Partial<Pick<StudentsGroupDto, 'students'>>;

const Heading = styled.h3`
  flex: 1;
  font-size: 1rem;
  margin: 0;
  color: ${p => p.theme.colors.gray[800]};
`;

const GroupList = styled.ul`
  display: grid;
  gap: .5rem;
  list-style: none;
  padding: 0;
  margin: .75rem 0 0;
`;

const GroupRow = styled.li`
  background: ${p => p.theme.colors.gray[50]};
  border: 1px solid ${p => p.theme.colors.gray[300]};
  border-radius: 4px;
  padding: .625rem .75rem;
  font-size: .875rem;

  summary {
    cursor: pointer;
  }

  summary span {
    margin-inline-start: .25rem;
  }
`;

const Roster = styled.ul`
  display: grid;
  gap: .25rem;
  margin: .5rem 0 0;
  padding-inline-start: 1.25rem;
  overflow-wrap: anywhere;
`;

export function CourseGroups({courseId, groups, canManage = false, unavailable = false}: {
  courseId: string;
  groups: CourseGroup[];
  canManage?: boolean;
  unavailable?: boolean;
}) {
  return (
    <section>
      <Row>
        <Heading>Групи</Heading>
        {canManage && !unavailable && <CourseGroupPicker courseId={courseId} linkedIds={groups.map(group => group.id)}/>}
      </Row>
      {unavailable ? (
        <ErrorText>Не вдалося завантажити групи.</ErrorText>
      ) : groups.length ? (
        <GroupList>
          {groups.map(group => (
            <GroupRow key={group.id}>
              {group.students?.length ? (
                <details>
                  <summary><span>{group.name} · {group.students.length} студ.</span></summary>
                  <Roster>
                    {group.students.map(student => <li key={student.id}>{student.fullName}</li>)}
                  </Roster>
                </details>
              ) : group.name}
            </GroupRow>
          ))}
        </GroupList>
      ) : <Hint>До курсу ще не додано груп.</Hint>}
    </section>
  );
}
