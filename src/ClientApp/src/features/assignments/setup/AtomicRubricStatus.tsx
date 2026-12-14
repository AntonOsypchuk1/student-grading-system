import {useQuery} from '@tanstack/react-query';
import {Link} from 'react-router-dom';
import {listRubrics} from '../../../api/apiEndpoints/AtomicRubricApi.ts';
import {ErrorText, Hint, Panel, Row, Action} from './SetupStyles.ts';

export function AtomicRubricStatus({assignmentId}: {assignmentId: string}) {
  const versions = useQuery({queryKey: ['atomicRubrics', assignmentId], queryFn: () => listRubrics(assignmentId)});
  return <Panel>
    <Row style={{justifyContent: 'space-between'}}>
      <h3>Рубрика ШІ-оцінювання</h3>
      <Action as={Link} $secondary to={`/assignments/${assignmentId}/rubric`}>Перейти до рубрики</Action>
    </Row>
    {versions.isPending ? <Hint>Завантаження...</Hint> : versions.isError ? <ErrorText>Не вдалося отримати статус рубрики.</ErrorText> : versions.data.length ? <Hint>Опубліковано версій: {versions.data.length}</Hint> : <Hint>Рубрику ще не опубліковано. Студенти можуть подавати роботи.</Hint>}
  </Panel>;
}
