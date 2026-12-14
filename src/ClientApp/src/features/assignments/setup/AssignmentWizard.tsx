import {useState, useRef} from 'react';
import {Link, useNavigate, useParams} from 'react-router-dom';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useCoursesByTeacher} from '../../../hooks/useCourses.ts';
import {useGroups} from '../../../hooks/useGroups.ts';
import {useAssignmentsMutation} from '../../../hooks/useAssignments.ts';
import {useQueryClient} from '@tanstack/react-query';
import {publishRubric} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {Action, ErrorText, Field, Hint, Panel, Row, SetupPage} from './SetupStyles.ts';
import {GroupSelection} from './GroupSelection.tsx';
import {MarkdownPreview} from './MarkdownPreview.tsx';
import {buildRubric, emptyRubric} from './rubricDraft.ts';
import {RubricEditor, RubricReadOnly} from './RubricEditor.tsx';
import styled from 'styled-components';
import axios from 'axios';
const Steps = styled.ol`
  display: flex; gap: .75rem; padding: 0; list-style: none;
  li { flex: 1; border-bottom: 3px solid ${p=>p.theme.colors.gray[300]}; padding: .5rem 0; color: ${p=>p.theme.colors.gray[500]}; }
  li[aria-current], li[data-complete='true'] { color: ${p=>p.theme.colors.primary}; border-color: ${p=>p.theme.colors.primary}; font-weight: 500; }
  li[data-skipped='true'] { border-bottom-style: dashed; }
`;
const SkippedStepLabel = styled.span`
  display: inline-block;
  margin-inline-start: .5rem;
  padding: .125rem .375rem;
  border-radius: .25rem;
  background: ${p => p.theme.colors.gray[100]};
  color: ${p => p.theme.colors.gray[700]};
  font-size: ${p => p.theme.typography.fontSize.xs};
`;
export default function AssignmentWizard() {
  const {courseId=''}=useParams(); const {user}=useAuthContext(); const navigate=useNavigate();
  const teacher=user.data?.role.toLowerCase()==='teacher';
  const courses=useCoursesByTeacher(teacher?user.data?.id:undefined);
  const course=courses.data?.find(c=>c.id===courseId);
  const {getGroupsByCourseIdQuery:groupQuery}=useGroups({courseId:course?.id});
  const groups=groupQuery.data??[];
  const [selection,setSelection]=useState<string[]|null>(null);
  const groupIds=selection===null?groups.map(g=>g.id):selection.filter(id=>groups.some(g=>g.id===id));
  const [title,setTitle]=useState(''), [description,setDescription]=useState(''), [dueDate,setDueDate]=useState(''), [attempts,setAttempts]=useState('3');
  const [step,setStep]=useState(0), [preview,setPreview]=useState(false), [withRubric,setWithRubric]=useState(true), [draft,setDraft]=useState(emptyRubric);
  const [busy,setBusy]=useState(false), [error,setError]=useState(''), [createdId,setCreatedId]=useState<string|null>(null), [uncertain,setUncertain]=useState(false);
  const gate=useRef(false); const {createAssignmentMutation}=useAssignmentsMutation(); const cache=useQueryClient();
  const valid=title.trim().length>=3&&title.trim().length<=100&&description.trim().length>=10&&description.length<=1000&&!description.includes('\0')&&!!dueDate&&Number.isInteger(Number(attempts))&&Number(attempts)>=1&&Number(attempts)<=10&&groupIds.length>0;
  const definition=buildRubric(description,draft);
  async function save() {
    if(gate.current||!valid||uncertain||createdId|| (withRubric&&!definition))return;
    gate.current=true;setBusy(true);setError('');
    try {
      const a=await createAssignmentMutation.mutateAsync({courseId,groupIds,title:title.trim(),description,maxAttempts:Number(attempts),dueDate});
      setCreatedId(a.id);
      if(withRubric&&definition) {
        try { await publishRubric(a.id,definition); }
        catch { setError('Завдання створено, але публікацію рубрики не підтверджено. Відкрийте рубрику, перевірте версії перед повторною публікацією.'); return; }
        finally { void cache.invalidateQueries({queryKey:['atomicRubrics',a.id]}); }
      }
      navigate(`/assignments/${a.id}`,{replace:true});
    } catch(e) {
      const status=axios.isAxiosError(e)?e.response?.status:undefined;
      if(status===400||status===401||status===403) setError('Не вдалося створити завдання. Перевірте дані та доступ.');
      else {setUncertain(true);setError('Результат створення невідомий. Перевірте список завдань перед повторною спробою.');}
    } finally {gate.current=false;setBusy(false);}
  }
  if(!teacher)return <SetupPage>Доступно лише викладачам.</SetupPage>;
  if(courses.isPending||groupQuery.isLoading)return <SetupPage>Завантаження...</SetupPage>;
  if(courses.isError||!course||groupQuery.isError)return <SetupPage>Не вдалося завантажити доступний курс або групи.</SetupPage>;
  if(!groups.length)return <SetupPage><Hint>Спочатку додайте навчальні групи до курсу.</Hint><Link to={`/courses/${courseId}`}>До курсу</Link></SetupPage>;
  return <SetupPage><Link to={`/courses/${courseId}`}>{course.title}</Link><h2>Створення завдання</h2>
    <Steps>
      {['Завдання', 'Рубрика', 'Перегляд'].map((label, index) => {
        const skipped = index === 1 && step === 2 && !withRubric;
        return (
          <li
            key={label}
            aria-current={index === step ? 'step' : undefined}
            data-complete={index < step && !skipped}
            data-skipped={skipped}
          >
            {index + 1}. {label}
            {skipped && <SkippedStepLabel>Пропущено</SkippedStepLabel>}
          </li>
        );
      })}
    </Steps>
    {step===0&&<Panel>
      <div>
        <Field>Назва завдання<input aria-describedby="assignment-title-hint" maxLength={100} value={title} onChange={e=>setTitle(e.target.value)}/></Field>
        <Hint id="assignment-title-hint">3–100 символів.</Hint>
      </div>
      <Row><strong style={{flex:1}}>Опис завдання</strong><Action type="button" $secondary onClick={()=>setPreview(!preview)}>{preview?'Редагувати':'Перегляд Markdown'}</Action></Row>
      {preview?<MarkdownPreview text={description}/>:<Field><span className="sr-only">Текст завдання (Markdown)</span><textarea aria-label="Опис завдання" aria-describedby="assignment-description-hint" maxLength={1000} rows={10} value={description} onChange={e=>setDescription(e.target.value)}/></Field>}
      <Hint id="assignment-description-hint">10–1000 символів. Markdown: заголовки, списки, виділення, код. {description.length}/1000 символів.</Hint>
      <Row style={{alignItems: 'flex-start'}}>
        <Field>Строк подання<input type="date" value={dueDate} onChange={e=>setDueDate(e.target.value)}/></Field>
        <div style={{flex: 1}}>
          <Field>Макс. спроб<input aria-describedby="assignment-attempts-hint" type="number" min={1} max={10} step={1} value={attempts} onChange={e=>setAttempts(e.target.value)}/></Field>
          <Hint id="assignment-attempts-hint">1–10 спроб.</Hint>
        </div>
      </Row>
      <div>
        <GroupSelection groups={groups} value={groupIds} onChange={setSelection}/>
        <Hint>Виберіть щонайменше одну групу.</Hint>
      </div>
      <Row><Action type="button" disabled={!valid} onClick={()=>{setWithRubric(true);setStep(1);}}>Далі: рубрика</Action><Action type="button" $secondary disabled={!valid} onClick={()=>{setWithRubric(false);setStep(2);}}>Без рубрики</Action></Row>
    </Panel>}
    {step===1&&<><RubricEditor draft={draft} onChange={setDraft}/><Row><Action type="button" $secondary onClick={()=>setStep(0)}>Назад</Action><Action type="button" $secondary onClick={()=>{setWithRubric(false);setStep(2);}}>Пропустити рубрику</Action><Action type="button" disabled={!definition} onClick={()=>{setWithRubric(true);setStep(2);}}>Переглянути</Action></Row></>}
    {step===2&&<><Panel><h2>{title}</h2><Hint>{groups.filter(g=>groupIds.includes(g.id)).map(g=>g.name).join(', ')} · до {dueDate} · спроб: {attempts}</Hint><MarkdownPreview text={description}/></Panel>
      {withRubric&&definition?<RubricReadOnly definition={definition}/>:<Hint>Завдання буде створено без рубрики. Її можна опублікувати пізніше.</Hint>}
      {withRubric&&<Hint>Публікація створить незмінну версію рубрики. ШІ-оцінювання не запускається.</Hint>}
      {error&&<ErrorText role="alert">{error}</ErrorText>}
      {createdId?<Link to={`/assignments/${createdId}/rubric`}>Перейти до рубрики створеного завдання</Link>:uncertain?<Link to={`/courses/${courseId}/assignments`}>Перевірити завдання курсу</Link>:<Row><Action type="button" $secondary disabled={busy} onClick={()=>setStep(withRubric?1:0)}>Назад</Action><Action type="button" disabled={busy||!valid||(withRubric&&!definition)} onClick={()=>void save()}>{busy?'Збереження...':withRubric?'Створити та опублікувати рубрику':'Створити завдання'}</Action></Row>}
    </>}
  </SetupPage>;
}
