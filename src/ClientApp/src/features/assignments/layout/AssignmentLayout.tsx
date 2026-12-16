import {Outlet, useMatch, useParams} from 'react-router-dom';
import {Breadcrumbs} from '../../../components/layout/Breadcrumbs.tsx';
import {useAssignments} from '../../../hooks/useAssignments.ts';
import {useCourses} from '../../../hooks/useCourses.ts';

const pageTitles: Record<string, string> = {
  rubric: 'Рубрика',
  evaluation: 'Оцінювання',
  submission: 'Подання',
  update: 'Редагування завдання',
};

export default function AssignmentLayout() {
  const {assignmentId} = useParams();
  const {getAssignmentByIdQuery} = useAssignments({assignmentId});
  const assignment = getAssignmentByIdQuery.data;
  const {getCourseByIdQuery} = useCourses(assignment?.courseId ?? '');
  const section = useMatch('/assignments/:assignmentId/*')?.params['*'] ?? '';
  const page = section.split('/')[0];
  const assignmentPath = `/assignments/${assignmentId}`;
  const reviewingSubmission = section.startsWith('evaluation/submissions/');
  const items: {label: string; to?: string}[] = [
    {
      label: getCourseByIdQuery.data?.title ?? 'Курс',
      to: assignment ? `/courses/${assignment.courseId}` : undefined,
    },
    {label: assignment?.title ?? 'Завдання', to: section ? assignmentPath : undefined},
  ];

  if (reviewingSubmission) {
    items.push({label: 'Оцінювання', to: `${assignmentPath}/evaluation`}, {label: 'Перевірка роботи'});
  } else {
    items.push({label: pageTitles[page] ?? 'Завдання'});
  }

  return (
    <>
      <Breadcrumbs items={items}/>
      <Outlet/>
    </>
  );
}
