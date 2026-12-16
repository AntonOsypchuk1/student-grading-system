import {useState} from 'react';
import {useFieldArray, useForm} from 'react-hook-form';
import styled from 'styled-components';
import {Action, ErrorText, Field, Hint, Panel, Row} from './SetupStyles.ts';
import {cents, criterionTotal, DraftCriterion, DraftItem, newCriterion, newItem, RubricDraft, rubricTotal, validCriterion} from './rubricDraft.ts';
import {AtomicRubricDefinition} from '../../../types/AtomicRubricTypes.ts';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {Modal} from '../../../components/shared/Modal.tsx';
import {FillExampleButton} from '../../../components/form/DraftStatus.tsx';
import {FormInput} from '../../../components/form/FormInput.tsx';
import {createExampleRubric} from './exampleRubric.ts';
const points = (value: number) => (value/100).toLocaleString('uk-UA',{maximumFractionDigits:2});

export function RubricEditor({draft, onChange}: {draft: RubricDraft; onChange:(d: RubricDraft)=>void}) {
  const [editing,setEditing] = useState<DraftCriterion|null>(null);
  const count = draft.criteria.reduce((n,c)=>n+c.items.length,0);
  const max = cents(draft.maxScore), total = rubricTotal(draft);
  const originalCount = draft.criteria.find(c=>c.id===editing?.id)?.items.length ?? 0;
  return <>
    <Panel><Field>Максимальна оцінка<input inputMode="decimal" value={draft.maxScore} onChange={e=>onChange({...draft,maxScore:e.target.value})}/></Field>
      <Row><strong>Розподілено: {points(total)} / {Number.isFinite(max)?points(max):'—'}</strong></Row>
      {total!==max ? <ErrorText>{!Number.isFinite(max)?'Вкажіть додатний бал (до двох десяткових знаків).':total>max?`Перевищення на ${points(total-max)} б.`:`Залишилося ${points(max-total)} б.`}</ErrorText>:<Hint>Усі бали розподілено.</Hint>}
    </Panel>
    <Row>
      <h3 style={{flex: 1}}>Критерії</h3>
      <FillExampleButton disabled={draft.criteria.length > 0} onClick={() => onChange(createExampleRubric())}>
        Заповнити приклад
      </FillExampleButton>
      <Action type="button" disabled={draft.criteria.length >= 50 || count >= 100} onClick={() => setEditing(newCriterion())}>
        + Додати критерій
      </Action>
    </Row>
    {draft.criteria.map(c=><Panel key={c.id}><Row><strong style={{flex:1}}>{c.title}</strong><strong>{points(criterionTotal(c))} б.</strong></Row>
      {c.items.map(item => (
        <Row key={item.id}><span style={{flex: 1}}>{item.requirement}</span><b>{item.points} б.</b></Row>
      ))}
      <Row><Action type="button" $secondary onClick={()=>setEditing({...c,items:c.items.map(i=>({...i}))})}>Редагувати</Action><Action type="button" $secondary onClick={()=>onChange({...draft,criteria:draft.criteria.filter(x=>x.id!==c.id)})}>Видалити</Action></Row>
    </Panel>)}
    <Hint>Кожна вимога оцінюється усіма її балами або нулем. Вага критерію розраховується автоматично.</Hint>
    {editing && <CriterionDialog initial={editing} maxItems={100-count+originalCount} onCancel={()=>setEditing(null)} onSave={c=>{onChange({...draft,criteria:draft.criteria.some(x=>x.id===c.id)?draft.criteria.map(x=>x.id===c.id?c:x):[...draft.criteria,c]});setEditing(null);}}/>}
  </>;
}
const CriterionForm = styled(Panel)`
  font-size: ${p => p.theme.typography.fontSize.sm};
  line-height: ${p => p.theme.typography.lineHeight.relaxed};

  h3 {
    margin: 0;
    font-size: ${p => p.theme.typography.fontSize.base};
    font-weight: ${p => p.theme.typography.fontWeight.semibold};
    line-height: ${p => p.theme.typography.lineHeight.tight};
  }

  input:not([type='checkbox']), textarea {
    font: inherit;
  }
`;

function RepeatableRequirement({maxExecutions, onAdd, onCancel}: {
  maxExecutions: number;
  onAdd: (items: DraftItem[]) => void;
  onCancel: () => void;
}) {
  const [description, setDescription] = useState('');
  const [evidenceRule, setEvidenceRule] = useState('');
  const [executions, setExecutions] = useState('2');
  const [pointsPerExecution, setPointsPerExecution] = useState('');
  const count = Number(executions);
  const perExecution = cents(pointsPerExecution.trim().replace(',', '.'));
  const total = count * perExecution;
  const validCount = /^\d+$/.test(executions) && count >= 2 && count <= maxExecutions;
  const requirement = description.trim();
  const evidence = evidenceRule.trim();
  const executionLabel = (index: number) => `Виконання ${index} з ${count}. `;
  const descriptionFits = executionLabel(count).length + requirement.length <= 4000;
  const canAdd = validCount && Number.isSafeInteger(total) && total > 0 && descriptionFits &&
    Boolean(requirement && evidence) && !requirement.includes('\0') && !evidence.includes('\0');

  function addRequirements() {
    if (!canAdd) return;

    const distinctEvidenceGroup = crypto.randomUUID();
    onAdd(Array.from({length: count}, (_, index) => ({
      ...newItem(),
      requirement: executionLabel(index + 1) + requirement,
      evidenceRule: evidence,
      points: String(perExecution / 100),
      distinctEvidenceGroup,
    })));
  }

  return (
    <Panel as="section">
      <h3>Повторювана вимога</h3>
      <Field>
        Що має виконати студент?
        <textarea rows={2} maxLength={4000} value={description} onChange={event => setDescription(event.target.value)}/>
      </Field>
      {!descriptionFits && <ErrorText>Скоротіть опис, щоб умістити номер виконання.</ErrorText>}
      <Field>
        Умова зарахування одного виконання
        <textarea rows={2} maxLength={4000} value={evidenceRule} onChange={event => setEvidenceRule(event.target.value)}/>
      </Field>
      <Row>
        <Field>
          Кількість виконань
          <input inputMode="numeric" value={executions} onChange={event => setExecutions(event.target.value)}/>
        </Field>
        <Field>
          Бали за одне виконання
          <input inputMode="decimal" value={pointsPerExecution} onChange={event => setPointsPerExecution(event.target.value)}/>
        </Field>
      </Row>
      <Hint>Від 2 до {maxExecutions} виконань. Кожне виконання потребує окремого доказу.</Hint>
      <strong aria-live="polite">Разом: {validCount && Number.isSafeInteger(total) ? `${points(total)} б.` : '—'}</strong>
      <Row>
        <Action type="button" $secondary onClick={onCancel}>Скасувати</Action>
        <Action type="button" disabled={!canAdd} onClick={addRequirements}>Додати виконання</Action>
      </Row>
    </Panel>
  );
}

function CriterionDialog({initial, maxItems, onSave, onCancel}: {
  initial: DraftCriterion;
  maxItems: number;
  onSave: (criterion: DraftCriterion) => void;
  onCancel: () => void;
}) {
  const {register, control, watch, handleSubmit, formState: {errors}} = useForm<DraftCriterion>({
    defaultValues: initial,
  });
  const [addingRepeated, setAddingRepeated] = useState(false);
  const {fields, append, remove, replace} = useFieldArray({control, name: 'items'});
  const criterion = watch();
  const first = criterion.items[0];
  const replaceBlank = fields.length === 1 && !first?.requirement && !first?.evidenceRule &&
    !first?.points && !first?.critical && !first?.distinctEvidenceGroup && !first?.deterministicCheck;
  const availableExecutions = maxItems - fields.length + Number(replaceBlank);
  const canSave = !addingRepeated && validCriterion(criterion) && fields.length <= maxItems;

  return (
    <Modal title="Критерій оцінювання" onCancel={onCancel}>
      <CriterionForm as="form" onSubmit={handleSubmit(draft => {
        if (!addingRepeated && validCriterion(draft) && draft.items.length <= maxItems) onSave(draft);
      })}>
        <FormInput label="Назва" name="title" maxLength={200} register={register} errors={errors}/>

        {fields.map((field, index) => {
          const path = `items.${index}` as const;

          return (
            <Panel as="section" key={field.id}>
              <Row style={{justifyContent: 'space-between'}}>
                <h3>Вимога {index + 1}</h3>
                <Action type="button" $secondary disabled={fields.length === 1} onClick={() => remove(index)}>
                  Видалити
                </Action>
              </Row>
              <FormInput label="Що має виконати студент?" name={`${path}.requirement`} type="textarea"
                rows={2} maxLength={4000} register={register} errors={errors}/>
              <FormInput label="Умова зарахування" name={`${path}.evidenceRule`} type="textarea"
                rows={2} maxLength={4000} register={register} errors={errors}/>
              <FormInput label="Бали" name={`${path}.points`} inputMode="decimal"
                register={register} errors={errors}/>
            </Panel>
          );
        })}

        <Row>
          <Action type="button" $secondary disabled={fields.length >= maxItems} onClick={() => append(newItem())}>
            + Додати вимогу
          </Action>
          <Action type="button" $secondary disabled={addingRepeated || availableExecutions < 2}
            onClick={() => setAddingRepeated(true)}>
            + Додати повторювану вимогу
          </Action>
          <strong>{points(criterionTotal(criterion))} б.</strong>
        </Row>
        {addingRepeated && (
          <RepeatableRequirement
            maxExecutions={availableExecutions}
            onCancel={() => setAddingRepeated(false)}
            onAdd={items => {
              if (replaceBlank) replace(items);
              else append(items);
              setAddingRepeated(false);
            }}
          />
        )}
        <Row>
          <Action type="button" $secondary onClick={onCancel}>Скасувати</Action>
          <Action type="submit" disabled={!canSave}>Зберегти критерій</Action>
        </Row>
      </CriterionForm>
    </Modal>
  );
}
export function RubricReadOnly({definition, showQuestion=false}:{definition:AtomicRubricDefinition;showQuestion?:boolean}) {
  return <Panel><h3>Рубрика · {definition.maxScore} б.</h3>{showQuestion&&<MarkdownPreview text={definition.question}/>}
    {definition.criteria.map(c=><Panel key={c.id}><strong>{c.title} · {(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</strong>{c.items.map(i=><div key={i.id}><Row><span style={{flex:1}}>{i.requirement}</span><b>{(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)*i.points/c.maxScore).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</b></Row><Hint>{i.evidenceRule}</Hint></div>)}</Panel>)}
  </Panel>;
}
