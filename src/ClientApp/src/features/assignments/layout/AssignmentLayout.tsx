import {Outlet, useParams} from 'react-router-dom';
import {useNavigation} from '../../../context/NavigationContext.tsx';
import {useEffect} from 'react';
import {useAuthContext} from "../../../auth/AuthProvider.tsx";


export default function AssignmentLayout() {
  const {assignmentId: assignmentId} = useParams<{ assignmentId: string }>();
  const {setLinks} = useNavigation();

  const {user} = useAuthContext();
  const userRole = user.data?.role.toLowerCase();

  useEffect(() => {
    const links = [
      {title: 'Завдання', path: `/assignments/${assignmentId}`},
    ];
    if (userRole === 'teacher')
      links.push(
        {title: 'Рубрика', path: `/assignments/${assignmentId}/rubric`},
        {title: 'Оцінювання', path: `/assignments/${assignmentId}/evaluation`}
      );
    else if (userRole === 'student')
      links.push(
        {title: 'Подання', path: `/assignments/${assignmentId}/submission`}
      );

    setLinks(links);
  }, [assignmentId, setLinks, userRole]);

  return <Outlet/>;
};
