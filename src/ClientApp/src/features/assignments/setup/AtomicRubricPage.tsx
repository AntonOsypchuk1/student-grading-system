import {useState,useRef} from 'react';
import {useParams} from 'react-router-dom';
import {useQuery,useQueryClient} from '@tanstack/react-query';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {getRubric,listRubrics,publishRubric} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {Action,ErrorText,Hint,Panel,Row,SetupPage} from './SetupStyles.ts';
import {RubricEditor,RubricReadOnly} from './RubricEditor.tsx';
import {buildRubric,emptyRubric} from './rubricDraft.ts';
import axios from 'axios';
export default function AtomicRubricPage(){
  const {assignmentId=''}=useParams();const {user}=useAuthContext();const teacher=user.data?.role.toLowerCase()==='teacher';
  const {getAssignmentByIdQuery:assignment}=useAssignments({assignmentId:teacher?assignmentId:undefined});
  const cache=useQueryClient();const versions=useQuery({queryKey:['atomicRubrics',assignmentId],queryFn:()=>listRubrics(assignmentId),enabled:teacher&&!!assignmentId});
  const [selected,setSelected]=useState(''),[editingOverride,setEditing]=useState<boolean | null>(null),[draft,setDraft]=useState(emptyRubric),[confirm,setConfirm]=useState(false),[busy,setBusy]=useState(false),[error,setError]=useState(''),[uncertain,setUncertain]=useState(false);
  const hasPublishedVersions = !!versions.data?.length;
  const editing = editingOverride ?? (versions.isSuccess && !hasPublishedVersions);
  const gate=useRef(false);
  const version=useQuery({queryKey:['atomicRubrics',assignmentId,selected],queryFn:()=>getRubric(assignmentId,selected),enabled:teacher&&!!selected});
  const definition=buildRubric(assignment.data?.description??'',draft);
  async function save(){if(gate.current||!definition||uncertain)return;gate.current=true;setBusy(true);setError('');try{const v=await publishRubric(assignmentId,definition);setSelected(v.id);setEditing(false);setConfirm(false);await cache.invalidateQueries({queryKey:['atomicRubrics',assignmentId]});}catch(e){const status=axios.isAxiosError(e)?e.response?.status:undefined;setError('Публікацію не підтверджено. Перевірте список версій.');if(status!==400&&status!==401&&status!==403&&status!==404)setUncertain(true);await versions.refetch();}finally{gate.current=false;setBusy(false);}}
  if(!teacher)return <SetupPage>Доступно лише викладачам.</SetupPage>;
  if(versions.isPending||assignment.isPending)return <SetupPage>Завантаження...</SetupPage>;
  if(versions.isError||assignment.isError||!assignment.data)return <SetupPage>Не вдалося отримати рубрики або завдання.</SetupPage>;
  return <SetupPage><h2>Рубрика оцінювання</h2><Hint>{assignment.data.title}</Hint>
    {(hasPublishedVersions || !editing || uncertain) && <Panel><h3>Опубліковані версії</h3>{!versions.data?.length&&<Hint>Рубрику ще не опубліковано.</Hint>}{versions.data?.map(v=><Row key={v.id}><Action type="button" $secondary disabled={busy} onClick={()=>{setSelected(v.id);setEditing(false);setConfirm(false);}}>{new Date(v.publishedAtUtc).toLocaleString('uk-UA')} · {v.id.slice(0,8)}</Action></Row>)}
    {!editing&&!uncertain&&<Action type="button" onClick={()=>{setDraft(emptyRubric());setEditing(true);setConfirm(false);}}>+ Створити рубрику</Action>}</Panel>}
    {error&&<ErrorText role="alert">{error}</ErrorText>}{uncertain&&<><Hint>Щоб уникнути дублювання, повторна публікація заблокована до перевірки результату.</Hint><Action type="button" $secondary onClick={()=>void versions.refetch()}>Оновити список версій</Action></>}
    {editing&&!uncertain?(confirm&&definition?<><RubricReadOnly definition={definition} showQuestion/><Hint>Опублікована версія є незмінною. Підтвердіть публікацію.</Hint><Row><Action type="button" $secondary disabled={busy} onClick={()=>setConfirm(false)}>Назад</Action><Action type="button" disabled={busy} onClick={()=>void save()}>Опублікувати</Action></Row></>:<><RubricEditor draft={draft} onChange={setDraft}/><Row><Action type="button" $secondary onClick={()=>setEditing(false)}>Скасувати</Action><Action type="button" disabled={!definition} onClick={()=>setConfirm(true)}>Переглянути</Action></Row></>):selected&&<>{version.isLoading?<Hint>Завантаження версії...</Hint>:version.isError?<ErrorText>Не вдалося отримати версію.</ErrorText>:version.data?<RubricReadOnly definition={version.data.definition} showQuestion/>:null}</>}
  </SetupPage>;
}
