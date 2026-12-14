import {useState} from 'react';
import {useFieldArray, useForm} from 'react-hook-form';
import styled from 'styled-components';
import {Action, ErrorText, Field, Hint, Panel, Row} from './SetupStyles.ts';
import {cents, criterionTotal, DraftCriterion, newCriterion, newItem, RubricDraft, rubricTotal, validCriterion} from './rubricDraft.ts';
import {AtomicRubricDefinition} from '../../../types/AtomicRubricTypes.ts';
import {MarkdownPreview} from '../../../components/shared/MarkdownPreview.tsx';
import {Modal} from '../../../components/shared/Modal.tsx';
import {FormInput} from '../../../components/form/FormInput.tsx';
import {FormCheckboxOption} from '../../../components/form/FormCheckboxGroup.tsx';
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
      <ExampleLink type="button" disabled={draft.criteria.length > 0} onClick={() => onChange(createExampleRubric())}>
        Заповнити приклад
      </ExampleLink>
      <Action type="button" disabled={draft.criteria.length >= 50 || count >= 100} onClick={() => setEditing(newCriterion())}>
        + Додати критерій
      </Action>
    </Row>
    {draft.criteria.map(c=><Panel key={c.id}><Row><strong style={{flex:1}}>{c.title}</strong><strong>{points(criterionTotal(c))} б.</strong></Row>
      {c.items.map(i=><Row key={i.id}><span style={{flex:1}}>{i.requirement}</span><b>{i.points} б.</b></Row>)}
      <Row><Action type="button" $secondary onClick={()=>setEditing({...c,items:c.items.map(i=>({...i}))})}>Редагувати</Action><Action type="button" $secondary onClick={()=>onChange({...draft,criteria:draft.criteria.filter(x=>x.id!==c.id)})}>Видалити</Action></Row>
    </Panel>)}
    <Hint>Кожна вимога оцінюється усіма її балами або нулем. Вага критерію розраховується автоматично.</Hint>
    {editing && <CriterionDialog initial={editing} maxItems={100-count+originalCount} onCancel={()=>setEditing(null)} onSave={c=>{onChange({...draft,criteria:draft.criteria.some(x=>x.id===c.id)?draft.criteria.map(x=>x.id===c.id?c:x):[...draft.criteria,c]});setEditing(null);}}/>}
  </>;
}
const ExampleLink = styled.button`
  color: ${p => p.theme.colors.primary};
  font-size: .875rem;
  text-decoration: underline;
  text-underline-offset: .15em;

  &:hover:not(:disabled) {
    color: ${p => p.theme.colors.primaryHover};
  }

  &:disabled {
    color: ${p => p.theme.colors.gray[500]};
    cursor: not-allowed;
  }
`;

const AdvancedSettings = styled.details`
  summary {
    cursor: pointer;
    color: ${p => p.theme.colors.gray[700]};
  }

  > div {
    display: grid;
    gap: .5rem;
    margin-top: .5rem;
  }
`;

function CriterionDialog({initial, maxItems, onSave, onCancel}: {
  initial: DraftCriterion;
  maxItems: number;
  onSave: (criterion: DraftCriterion) => void;
  onCancel: () => void;
}) {
  const {register, control, watch, setValue, handleSubmit, formState: {errors}} = useForm<DraftCriterion>({
    defaultValues: initial,
  });
  const {fields, append, remove} = useFieldArray({control, name: 'items'});
  const criterion = watch();
  const canSave = validCriterion(criterion) && fields.length <= maxItems;

  return (
    <Modal title="Критерій оцінювання" onCancel={onCancel}>
      <Panel as="form" onSubmit={handleSubmit(draft => {
        if (validCriterion(draft) && draft.items.length <= maxItems) onSave(draft);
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
              <AdvancedSettings open={field.critical || !!field.distinctEvidenceGroup}>
                <summary>Розширені налаштування</summary>
                <div>
                  <FormCheckboxOption
                    label="Підвищений пріоритет перевірки"
                    checked={watch(`${path}.critical`)}
                    onChange={checked => setValue(`${path}.critical`, checked)}
                  />
                  <Hint>Невизначена критична вимога підвищує пріоритет перевірки, а не змінює бали.</Hint>
                  <FormInput label="Група незалежних доказів" name={`${path}.distinctEvidenceGroup`}
                    maxLength={128} register={register} errors={errors}/>
                </div>
              </AdvancedSettings>
            </Panel>
          );
        })}

        <Row>
          <Action type="button" $secondary disabled={fields.length >= maxItems} onClick={() => append(newItem())}>
            + Додати вимогу
          </Action>
          <strong>{points(criterionTotal(criterion))} б.</strong>
        </Row>
        <Row>
          <Action type="button" $secondary onClick={onCancel}>Скасувати</Action>
          <Action type="submit" disabled={!canSave}>Зберегти критерій</Action>
        </Row>
      </Panel>
    </Modal>
  );
}
export function RubricReadOnly({definition, showQuestion=false}:{definition:AtomicRubricDefinition;showQuestion?:boolean}) {
  return <Panel><h3>Рубрика · {definition.maxScore} б.</h3>{showQuestion&&<MarkdownPreview text={definition.question}/>}
    {definition.criteria.map(c=><Panel key={c.id}><strong>{c.title} · {(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</strong>{c.items.map(i=><div key={i.id}><Row><span style={{flex:1}}>{i.requirement}</span><b>{(definition.maxScore*c.weight/definition.criteria.reduce((n,x)=>n+x.weight,0)*i.points/c.maxScore).toLocaleString('uk-UA',{maximumFractionDigits:2})} б.</b></Row><Hint>{i.evidenceRule}{i.critical?' · Підвищений пріоритет перевірки':''}</Hint></div>)}</Panel>)}
  </Panel>;
}
