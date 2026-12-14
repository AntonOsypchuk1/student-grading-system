import {useId, useState} from 'react';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {Action, Field, Hint, Row} from '../../assignments/setup/SetupStyles.ts';

export function CourseDescriptionField({value, onChange, disabled}: {
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
}) {
  const [preview, setPreview] = useState(false);
  const hintId = useId();

  return (
    <>
      <Row style={{justifyContent: 'space-between'}}>
        <strong>Опис курсу</strong>
        <Action type="button" $secondary onClick={() => setPreview(current => !current)}>
          {preview ? 'Редагувати' : 'Перегляд Markdown'}
        </Action>
      </Row>
      {preview ? (
        value.trim() ? <MarkdownPreview text={value}/> : <Hint>Додайте текст, щоб побачити попередній перегляд.</Hint>
      ) : (
        <Field>
          <textarea aria-label="Опис курсу" aria-describedby={hintId} rows={5} maxLength={500}
            value={value} disabled={disabled} onChange={event => onChange(event.target.value)}/>
        </Field>
      )}
      <Hint id={hintId}>10–500 символів. Markdown: заголовки, списки, виділення, код. {value.length}/500 символів.</Hint>
    </>
  );
}
