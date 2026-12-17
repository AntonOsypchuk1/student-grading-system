import styled from 'styled-components';
import {AssignmentDto, assignmentGroupIds} from '../../../types/AssignmentTypes.ts';
import type {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {Link} from "react-router-dom";
import type {StudentSubmission} from '../../../types/StudentSubmissionTypes.ts';
import {StudentGrade, StudentStatus} from '../student/StudentSubmissionDisplay.tsx';
import {publishedGrade} from '../student/studentSubmissionState.ts';
import {AssignmentStatus} from './AssignmentStatus.tsx';

const List = styled.div`
    display: grid;
    gap: 1rem;
`;

const AssignmentCard = styled.div`
    position: relative;
    padding: 1.5rem;
    border: 1px solid ${props => props.theme.colors.gray[300]};
    border-radius: 8px;
    background: white;
    transition: all 0.2s ease;

    &:hover {
        transform: translateY(-2px);
        box-shadow: 0 4px 12px rgba(0, 0, 0, 0.1);
        border-color: ${props => props.theme.colors.gray[300]};
    }
`;

const AssignmentLink = styled(Link)`
    text-decoration: none;
    color: inherit;
`;

const StudentAssignmentLink = styled(AssignmentLink)`
    &::after {
        content: '';
        position: absolute;
        inset: 0;
        border-radius: 8px;
    }

    &:focus-visible::after {
        outline: 2px solid ${p => p.theme.colors.primary};
        outline-offset: 2px;
    }
`;

const SubmissionLink = styled(Link)`
    position: relative;
    color: ${p => p.theme.colors.primary};
    font-weight: 600;

    &:hover {
        text-decoration: underline;
    }
`;

const Title = styled.h3`
    font-size: 1.125rem;
    color: ${props => props.theme.colors.gray[800]};
    margin: 0 0 0.5rem 0;
    overflow-wrap: anywhere;
`;

const Description = styled.p`
    font-size: 0.875rem;
    color: ${props => props.theme.colors.gray[500]};
    margin: 0 0 1rem 0;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
`;

const Meta = styled.div`
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: .5rem 1rem;
    font-size: 0.875rem;
    color: ${props => props.theme.colors.gray[500]};
`;

const UpcomingDeadline = styled.span`
    display: inline-block;
    margin-inline-start: .375rem;
    padding: .125rem .375rem;
    border-radius: 4px;
    color: ${p => p.theme.colors.primaryHover};
    background: ${p => p.theme.colors.primary}15;
    font-weight: 600;
`;

const FallbackItem = styled.div`
    text-align: center;
    padding: 2rem;
    color: ${props => props.theme.colors.gray[500]}
`

interface AssignmentsListProps {
  assignments: AssignmentDto[];
  showTeacherStatus?: boolean;
  groups?: StudentsGroupDto[];
  student?: {
    published?: ReadonlyMap<string, StudentSubmission>;
    latest?: ReadonlyMap<string, StudentSubmission>;
    statusUnavailable?: boolean;
    courseTitles?: ReadonlyMap<string, string>;
    upcomingDeadlineIds?: ReadonlySet<string>;
  };
}

export function AssignmentsList({assignments, showTeacherStatus = false, groups = [], student}: AssignmentsListProps) {
  if (!assignments?.length) {
    return (
      <FallbackItem>
        Завдань не було знайдено
      </FallbackItem>
    );
  }

  return (
    <List>
      {assignments.map(assignment => {
        const path = `/assignments/${assignment.id}`;
        if (student) {
          const submission = student.latest?.get(assignment.id);
          const graded = student.published?.get(assignment.id);
          const review = graded ?? submission;
          const courseTitle = student.courseTitles?.get(assignment.courseId);
          const pastDue = Date.parse(assignment.dueDate) < Date.now();
          return (
            <AssignmentCard key={assignment.id}>
              <Title><StudentAssignmentLink to={path}>{assignment.title}</StudentAssignmentLink></Title>
              <Meta>
                {courseTitle && <span>{courseTitle}</span>}
                <span>
                  Строк: {new Date(assignment.dueDate).toLocaleDateString('uk-UA')}
                  {student.upcomingDeadlineIds?.has(assignment.id) && (
                    <UpcomingDeadline>Найближчий дедлайн</UpcomingDeadline>
                  )}
                </span>
                <span>Макс. спроб: {assignment.maxAttempts}</span>
                {student.latest ? (
                  <StudentStatus submission={submission} pastDue={pastDue}/>
                ) : (
                  <span>{student.statusUnavailable ? 'Статус недоступний' : 'Завантаження статусу…'}</span>
                )}
                {publishedGrade(graded) !== null && <span>Оцінка: <StudentGrade submission={graded}/></span>}
                {review ? (
                  <SubmissionLink to={`${path}/submission?document=${review.id}`}>Переглянути подання</SubmissionLink>
                ) : student.latest && !pastDue ? (
                  <SubmissionLink to={path}>Здати роботу</SubmissionLink>
                ) : null}
              </Meta>
            </AssignmentCard>
          );
        }

        const groupIds = assignmentGroupIds(assignment);
        const groupNames = groups.filter(group => groupIds.includes(group.id)).map(group => group.name);
        return (
          <AssignmentLink key={assignment.id} to={`/assignments/${assignment.id}`}>
            <AssignmentCard>
              <Title>{assignment.title}</Title>
              {showTeacherStatus
                ? <AssignmentStatus assignment={assignment}/>
                : <Description>{assignment.description}</Description>}
              <Meta>
                <span>Строк: {new Date(assignment.dueDate).toLocaleDateString()}</span>
                <span>•</span>
                <span>Макс. спроб: {assignment.maxAttempts}</span>
                {groupNames.length > 0 && <span>Групи: {groupNames.join(', ')}</span>}
              </Meta>
            </AssignmentCard>
          </AssignmentLink>
        );
      })}
    </List>
  );
}
