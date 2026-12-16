import {Outlet, useMatch, useParams} from 'react-router-dom';
import {Breadcrumbs} from '../../../components/layout/Breadcrumbs.tsx';
import {useCourses} from '../../../hooks/useCourses.ts';

export default function CourseLayout() {
  const {courseId = ''} = useParams();
  const {getCourseByIdQuery} = useCourses(courseId);
  const section = useMatch('/courses/:courseId/*')?.params['*'];
  const courseTitle = getCourseByIdQuery.data?.title ?? 'Курс';
  const creatingAssignment = section === 'assignments/new';
  const coursePath = `/courses/${courseId}`;
  const items: {label: string; to?: string}[] = [
    {label: 'Інформаційна панель', to: '/'},
    {label: courseTitle, to: section ? coursePath : undefined},
  ];
  if (section) {
    items.push({label: 'Завдання', to: creatingAssignment ? `${coursePath}/assignments` : undefined});
  }
  if (creatingAssignment) items.push({label: 'Створення завдання'});

  return (
    <>
      <Breadcrumbs items={items}/>
      <Outlet/>
    </>
  );
}
