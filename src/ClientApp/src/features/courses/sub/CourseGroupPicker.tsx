import {useRef,useState} from 'react';
import {useQuery,useQueryClient} from '@tanstack/react-query';
import {getAllGroups,getGroupsByCourseId} from '../../../api/apiEndpoints/StudentsGroupApi.ts';
import {assignGroupToCourse} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {Action,ErrorText,Field,Hint} from '../../assignments/setup/SetupStyles.ts';
export function CourseGroupPicker({courseId,linkedIds}:{courseId:string;linkedIds:string[]}){
  const [open,setOpen]=useState(false),[selected,setSelected]=useState(''),[busy,setBusy]=useState(false),[error,setError]=useState('');const gate=useRef(false);const cache=useQueryClient();
  const query=useQuery({queryKey:['availableCourseGroups'],queryFn:getAllGroups,enabled:open});
  const available=(query.data??[]).filter(g=>!linkedIds.includes(g.id));
  async function add(){if(gate.current||!available.some(g=>g.id===selected))return;gate.current=true;setBusy(true);setError('');try{
    if(!(await getGroupsByCourseId(courseId)).some(g=>g.id===selected)) await assignGroupToCourse(courseId,selected);
    if(!(await getGroupsByCourseId(courseId)).some(g=>g.id===selected))throw new Error('not linked');
    setSelected('');setOpen(false);
  }catch{setError('Не вдалося підтвердити додавання групи. Перевірте список груп перед повторною спробою.');}finally{await Promise.all([cache.invalidateQueries({queryKey:['groups']}),cache.invalidateQueries({queryKey:['courses']})]);gate.current=false;setBusy(false);}}
  return <div><Action type="button" $secondary disabled={busy} onClick={()=>setOpen(!open)}>{open?'Закрити':'+ Додати групу'}</Action>{open&&<div style={{marginTop:8}}>{query.isLoading?<Hint>Завантаження груп...</Hint>:query.isError?<ErrorText>Не вдалося отримати групи.</ErrorText>:<Field>Доступні групи<select value={selected} disabled={busy} onChange={e=>setSelected(e.target.value)}><option value="">Оберіть групу</option>{available.map(g=><option key={g.id} value={g.id}>{g.name}</option>)}</select></Field>}{error&&<ErrorText role="alert">{error}</ErrorText>}<Action type="button" disabled={busy||!available.some(g=>g.id===selected)} onClick={()=>void add()}>Додати</Action></div>}</div>;
}
