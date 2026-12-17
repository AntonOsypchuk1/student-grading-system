import styled from 'styled-components';
import {Hint, Panel, Row} from '../setup/SetupStyles.ts';
import type {StudentPublishedAssessment, StudentSubmission} from '../../../types/StudentSubmissionTypes.ts';
import {publishedGrade, publishedGradeBand, studentStatusLabels} from './studentSubmissionState.ts';

const Status = styled.span`
  display: inline-block;
  padding: .2rem .45rem;
  border-radius: 4px;
  font-size: .875rem;
  color: ${p => p.theme.colors.gray[700]};
  background: ${p => p.theme.colors.gray[100]};
`;

const gradeColors = {
  red: '#b91c1c',
  yellow: '#854d0e',
  green: '#166534',
} as const;

const GradeValue = styled.strong<{$grade: number}>`
  color: ${p => gradeColors[publishedGradeBand(p.$grade)]};
  font-variant-numeric: tabular-nums;
`;

const Score = styled(GradeValue)`
  font-size: 1.5rem;
`;
const Criterion = styled.details`
  padding: .75rem; border: 1px solid ${p=>p.theme.colors.gray[300]}; border-radius: 4px;
  summary { cursor: pointer; }
  p { margin: .5rem 0; overflow-wrap: anywhere; }
`;
const TeacherComment = styled.p`white-space: pre-wrap; overflow-wrap: anywhere;`;
const Progress = styled.progress`display:block; width:100%; height:.4rem; accent-color:${p=>p.theme.colors.primary}; margin:.5rem 0;`;
const Requirement = styled(Row)`align-items: flex-start; justify-content: space-between; flex-wrap: nowrap; margin-top:.75rem;
  > :first-child { flex:1; min-width:0; overflow-wrap:anywhere; }
  > :last-child { flex-shrink:0; }`;
export const formatStudentPoints = (points:number) => new Intl.NumberFormat('uk-UA',{maximumFractionDigits: 4}).format(points);
export const formatSubmissionDate = (date:string) => new Date(date).toLocaleString('uk-UA');

export function StudentStatus({submission,pastDue=false}: {submission?:StudentSubmission;pastDue?:boolean}) {
  return <Status>{submission
    ? studentStatusLabels[submission.status] ?? 'Результат недоступний'
    : pastDue ? 'Строк сплив' : 'Не подано'}</Status>;
}
export function StudentGrade({submission}: {submission?:StudentSubmission}) {
  const grade=publishedGrade(submission);
  return grade===null ? <Hint as="span">—</Hint> : <GradeValue $grade={grade}>{formatStudentPoints(grade)} / 100</GradeValue>;
}
export function StudentAssessment({assessment}: {assessment:StudentPublishedAssessment}) {
  return <Panel>
    <h3>Результат оцінювання</h3>
    <Hint>Затверджена оцінка</Hint>
    <Score $grade={assessment.publishedGrade}>{formatStudentPoints(assessment.approvedScore)} / {formatStudentPoints(assessment.maxScore)}</Score>
    <Hint>Оцінка у відомості: <GradeValue $grade={assessment.publishedGrade}>{assessment.publishedGrade} / 100</GradeValue></Hint>
    {assessment.publishedAtUtc && <Hint>Виставлено: {formatSubmissionDate(assessment.publishedAtUtc)}</Hint>}
    {assessment.rubricPublishedAtUtc && <Hint>Версія рубрики: {formatSubmissionDate(assessment.rubricPublishedAtUtc)} · {assessment.rubricVersionId?.slice(0,8)}</Hint>}
    {assessment.kind==='legacy' ? <Hint>Для попереднього оцінювання деталізація за вимогами недоступна.</Hint> : <>
      <h3>Критерії оцінювання</h3>
      {assessment.criteria.map(c=><Criterion key={c.id} open={c.requirements.some(i => !!i.teacherComment?.trim())}>
        <summary><strong>{c.title}</strong> · {formatStudentPoints(c.approvedPoints)} / {formatStudentPoints(c.maxPoints)}</summary>
        <Progress value={c.approvedPoints} max={c.maxPoints} aria-label={c.title}/>
        {c.requirements.map(i=><Requirement key={i.id}><div>{i.requirement}{i.teacherComment?.trim() && <TeacherComment><strong>Коментар викладача</strong><br/>{i.teacherComment}</TeacherComment>}</div><strong>{formatStudentPoints(i.approvedPoints)} / {formatStudentPoints(i.maxPoints)}</strong></Requirement>)}
      </Criterion>)}
      <Hint>Бали за вимоги наведено з урахуванням ваги критеріїв.</Hint>
    </>}
    {assessment.teacherComment?.trim() && <section><h3>Підсумковий коментар викладача</h3><TeacherComment>{assessment.teacherComment}</TeacherComment></section>}
  </Panel>;
}
