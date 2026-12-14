import {useState} from 'react';
import {StudentsGroupDto} from '../../../types/GroupTypes.ts';
import {GroupSelection} from './GroupSelection.tsx';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {Action, Field, Hint, Row} from './SetupStyles.ts';

export interface AssignmentFieldsValue {
  title: string;
  description: string;
  dueDate: string;
  attempts: string;
  groupIds: string[];
}

export function validAssignmentFields({title, description, dueDate, attempts, groupIds}: AssignmentFieldsValue) {
  const maxAttempts = Number(attempts);
  return title.trim().length >= 3 && title.trim().length <= 100 &&
    description.trim().length >= 10 && description.length <= 1000 && !description.includes('\0') &&
    !!dueDate && Number.isInteger(maxAttempts) && maxAttempts >= 1 && maxAttempts <= 10 && groupIds.length > 0;
}

export function AssignmentFields({value, onChange, groups}: {
  value: AssignmentFieldsValue;
  onChange: (change: Partial<AssignmentFieldsValue>) => void;
  groups: StudentsGroupDto[];
}) {
  const {title, description, dueDate, attempts, groupIds} = value;
  const [preview, setPreview] = useState(false);

  return (
    <>
      <div>
        <Field>Назва завдання<input aria-describedby="assignment-title-hint" maxLength={100} value={title} onChange={e=>onChange({title: e.target.value})}/></Field>
        <Hint id="assignment-title-hint">3–100 символів.</Hint>
      </div>
      <Row><strong style={{flex:1}}>Опис завдання</strong><Action type="button" $secondary onClick={()=>setPreview(!preview)}>{preview?'Редагувати':'Перегляд Markdown'}</Action></Row>
      {preview?<MarkdownPreview text={description}/>:<Field><span className="sr-only">Текст завдання (Markdown)</span><textarea aria-label="Опис завдання" aria-describedby="assignment-description-hint" maxLength={1000} rows={10} value={description} onChange={e=>onChange({description: e.target.value})}/></Field>}
      <Hint id="assignment-description-hint">10–1000 символів. Markdown: заголовки, списки, виділення, код. {description.length}/1000 символів.</Hint>
      <Row style={{alignItems: 'flex-start'}}>
        <Field>Строк подання<input type="date" value={dueDate} onChange={e=>onChange({dueDate: e.target.value})}/></Field>
        <div style={{flex: 1}}>
          <Field>Макс. спроб<input aria-describedby="assignment-attempts-hint" type="number" min={1} max={10} step={1} value={attempts} onChange={e=>onChange({attempts: e.target.value})}/></Field>
          <Hint id="assignment-attempts-hint">1–10 спроб.</Hint>
        </div>
      </Row>
      <div>
        <GroupSelection groups={groups} value={groupIds} onChange={groupIds => onChange({groupIds})}/>
        <Hint>Виберіть щонайменше одну групу.</Hint>
      </div>
    </>
  );
}

export function isAssignmentFields(value: unknown): value is AssignmentFieldsValue {
  return typeof value === 'object' && value !== null &&
    'title' in value && typeof value.title === 'string' &&
    'description' in value && typeof value.description === 'string' &&
    'dueDate' in value && typeof value.dueDate === 'string' &&
    'attempts' in value && typeof value.attempts === 'string' &&
    'groupIds' in value && Array.isArray(value.groupIds) && value.groupIds.every(id => typeof id === 'string');
}
