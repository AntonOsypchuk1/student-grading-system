import {useId} from 'react';
import type {CreateCourseCommand} from '../../../types/CourseTypes.ts';
import {Field, Hint} from '../../assignments/setup/SetupStyles.ts';
import {CourseDescriptionField} from './CourseDescriptionField.tsx';

export function CourseFields({value, onChange, disabled}: {
  value: CreateCourseCommand;
  onChange: (value: CreateCourseCommand) => void;
  disabled: boolean;
}) {
  const hintId = useId();

  return (
    <>
      <div>
        <Field>Назва курсу
          <input maxLength={100} value={value.title} disabled={disabled} aria-describedby={hintId}
            onChange={event => onChange({...value, title: event.target.value})}/>
        </Field>
        <Hint id={hintId}>3–100 символів.</Hint>
      </div>
      <CourseDescriptionField value={value.description} disabled={disabled}
        onChange={description => onChange({...value, description})}/>
    </>
  );
}
