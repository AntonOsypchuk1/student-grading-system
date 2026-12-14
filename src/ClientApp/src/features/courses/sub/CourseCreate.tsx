import {useEffect,useRef,useState} from 'react';
import {Link,useNavigate} from 'react-router-dom';
import {useQueryClient} from '@tanstack/react-query';
import {useAuthContext} from '../../../auth/AuthProvider.tsx';
import {useNavigation} from '../../../context/NavigationContext.tsx';
import {assignTeacherToCourse,createCourse,getCoursesByTeacher} from '../../../api/apiEndpoints/AssignmentAndCourseApi.ts';
import {Action,ErrorText,Field,Hint,Panel,Row,SetupPage} from '../../assignments/setup/SetupStyles.ts';
import axios from 'axios';
import {CourseDescriptionField} from './CourseDescriptionField.tsx';
export default function CourseCreate(){
  const {user}=useAuthContext();const {setLinks}=useNavigation();const navigate=useNavigate();const cache=useQueryClient();
  const [title,setTitle]=useState(''),[description,setDescription]=useState(''),[courseId,setCourseId]=useState<string|null>(null),[busy,setBusy]=useState(false),[error,setError]=useState(''),[uncertain,setUncertain]=useState(false);
  const gate=useRef(false);useEffect(()=>{setLinks([]);},[setLinks]);
  const valid=title.trim().length>=3&&title.trim().length<=100&&description.trim().length>=10&&description.trim().length<=500;
  async function save(){if(gate.current||!valid||uncertain||!user.data||user.data.role.toLowerCase()!=='teacher')return;gate.current=true;setBusy(true);setError('');let id=courseId;
    try{
      if(!id){const created=await createCourse({title:title.trim(),description:description.trim()});id=created.id;setCourseId(id);}
      // Course creation and linking are separate existing endpoints. Reconcile membership before retrying the link.
      if(!(await getCoursesByTeacher(user.data.id)).some(c=>c.id===id)) await assignTeacherToCourse(id,user.data.id);
      if(!(await getCoursesByTeacher(user.data.id)).some(c=>c.id===id)) throw new Error('membership not confirmed');
      await cache.invalidateQueries({queryKey:['courses']});navigate(`/courses/${id}`,{replace:true});
    }catch(e){if(id){setError('Курс створено. Не вдалося підтвердити прив’язку викладача. Повторна спроба перевірить прив’язку, не створюючи новий курс.');}else{const status=axios.isAxiosError(e)?e.response?.status:undefined;if(status===400||status===401||status===403)setError('Не вдалося створити курс. Перевірте дані та доступ.');else{setUncertain(true);setError('Результат створення невідомий. Перевірте існування курсу перед повторною спробою.');}}}finally{gate.current=false;setBusy(false);}}
  if(user.data?.role.toLowerCase()!=='teacher')return <SetupPage>Доступно лише викладачам.</SetupPage>;
  return <SetupPage><Link to="/">Мої курси</Link><h2>Створення курсу</h2><Panel>
    <div>
      <Field>Назва курсу<input value={title} maxLength={100} aria-describedby="course-create-title-hint" disabled={busy||!!courseId||uncertain} onChange={e=>setTitle(e.target.value)}/></Field>
      <Hint id="course-create-title-hint">3–100 символів.</Hint>
    </div>
    <CourseDescriptionField value={description} onChange={setDescription} disabled={busy||!!courseId||uncertain}/>
    <Hint>Навчальні групи можна додати після створення.</Hint>{error&&<ErrorText role="alert">{error}</ErrorText>}
    {courseId&&<Hint>Ідентифікатор створеного курсу: {courseId}</Hint>}
    <Row><Action type="button" $secondary disabled={busy} onClick={()=>navigate('/')}>До курсів</Action><Action type="button" disabled={!valid||busy||uncertain} onClick={()=>void save()}>{busy?'Збереження...':courseId?'Перевірити та прив’язати викладача':'Створити курс'}</Action></Row>
  </Panel></SetupPage>;
}
