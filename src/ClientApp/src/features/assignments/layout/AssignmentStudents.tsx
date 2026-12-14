import {useParams, useSearchParams} from "react-router-dom";
import {assignmentGroupIds} from "../../../types/AssignmentTypes.ts";
import {useQuery} from "@tanstack/react-query";
import {listRubrics} from "../../../api/apiEndpoints/AtomicRubricApi.ts";
import {useAuthContext} from "../../../auth/AuthProvider.tsx";
import {useGroups} from "../../../hooks/useGroups.ts";
import {useAssignments} from "../../../hooks/useAssignments.ts";
import {useDocuments} from "../../../hooks/useDocuments.ts";
import {
  FallbackItem,
  MainContent,
  Sidebar,
  SidebarItem,
  SidebarList,
} from "../../../components/shared/StyledComponents.ts";
import {useState} from "react";
import styled from "styled-components";
import DocumentItem from "../../documents/DocumentItem.tsx";
import {PdfPreview} from "../sub/PdfPreview.tsx";


const Container = styled.div`
    display: grid;
    grid-template-columns: 250px 1fr;
    gap: 2rem;
`;

const BackButton = styled.button`
    display: flex;
    align-items: center;
    gap: 0.5rem;
    padding: 0.5rem 1rem;
    margin-bottom: 1rem;
    background: none;
    border: none;
    color: ${props => props.theme.colors.primary};
    cursor: pointer;
    font-weight: 500;

    &:hover {
        text-decoration: underline;
    }
`;

const AssignmentStudents = () => {
  const {assignmentId} = useParams<{ assignmentId: string }>();
  const [searchParams, setSearchParams] = useSearchParams();
  const selectedStudentId = searchParams.get('student');
  const [isPreviewMode, setIsPreviewMode] = useState(false);

  const {getAssignmentByIdQuery} = useAssignments({assignmentId});
  const assignment = getAssignmentByIdQuery.data;
  const {user} = useAuthContext();
  const teacher = user.data?.role.toLowerCase() === 'teacher';
  const versions = useQuery({queryKey: ['atomicRubrics', assignmentId], queryFn: () => listRubrics(assignmentId!), enabled: teacher && !!assignmentId});
  const allowLegacyActions = teacher && !!assignment?.gradingCriteria?.length && versions.isSuccess && versions.data.length === 0;
  const {getGroupsByCourseIdQuery} = useGroups({courseId: assignment?.courseId});
  const groups = (getGroupsByCourseIdQuery.data ?? []).filter(g => assignment && assignmentGroupIds(assignment).includes(g.id));
  const students = groups.flatMap(g => (g.students ?? []).map(student => ({...student, groupName: g.name})));
  const activeStudentId = students.some(s => s.id === selectedStudentId) ? selectedStudentId : null;

  const {
    getDocumentByUserIdAndAssignmentId,
  } = useDocuments({
    userId: activeStudentId ?? undefined,
    assignmentId: assignmentId
  });

  const {data: document, isLoading: isDocumentLoading} = getDocumentByUserIdAndAssignmentId;

  if (getAssignmentByIdQuery.isLoading || getGroupsByCourseIdQuery.isLoading) return <FallbackItem>Завантаження інформації про групи...</FallbackItem>;
  if (getAssignmentByIdQuery.isError || getGroupsByCourseIdQuery.isError) return <FallbackItem>Помилка завантаження груп</FallbackItem>;
  if (!students.length) return <FallbackItem>Немає студентів у вибраних групах</FallbackItem>;

  return (
    <Container>
      <Sidebar>
        <h3>Студенти</h3>
        <SidebarList>
          {students.map(student => (
            <SidebarItem
              key={student.id}
              isActive={selectedStudentId === student.id}
              onClick={() => { setIsPreviewMode(false); setSearchParams({student: student.id}); }}
            >
              {student.fullName} <small>({student.groupName})</small>
            </SidebarItem>
          ))}
        </SidebarList>
      </Sidebar>

      <MainContent>
        {!activeStudentId ? (
          <FallbackItem>
            <svg width="64" height="64" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/>
              <circle cx="9" cy="7" r="4"/>
              <path d="M23 21v-2a4 4 0 0 0-3-3.87"/>
              <path d="M16 3.13a4 4 0 0 1 0 7.75"/>
            </svg>
            <p>Виберіть студента щоб передивитись його подання та результат аналізу</p>
          </FallbackItem>
        ) : isDocumentLoading ? (
          <FallbackItem>Завантаження роботи студента...</FallbackItem>
        ) : !document ? (
          <FallbackItem>Не знайдено подань для цього студента</FallbackItem>
        ) : isPreviewMode ? (
          <>
            <BackButton onClick={() => setIsPreviewMode(false)}>
              ← Назад до списку студентів
            </BackButton>
            <PdfPreview documentId={document.id}/>
          </>
        ) : (
          <DocumentItem
            documentDto={document}
            maxGrade={100}
            allowLegacyActions={allowLegacyActions}
            onView={() => setIsPreviewMode(true)}
          />
        )}
      </MainContent>

    </Container>
  );
};

export default AssignmentStudents;