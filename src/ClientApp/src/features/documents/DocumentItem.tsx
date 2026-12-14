import styled from "styled-components";
import {compactButton} from '../../styles/compactButton.ts';
import {DocumentDto} from "../../types/DocumentTypes.ts";
import {useDocuments} from "../../hooks/useDocuments.ts";

const ActionButton = styled.button`
    ${compactButton}
    border-radius: 4px;
    border: 1px solid ${props => props.theme.colors.gray[300]};
    background: white;
    cursor: pointer;

    &:hover {
        background: ${props => props.theme.colors.gray[50]};
    }
`;

const DocumentCard = styled.div`
    background: white;
    border-radius: 8px;
    padding: 1.5rem;
    border: 1px solid ${props => props.theme.colors.gray[300]};
    margin-bottom: 1rem;
`;

const DocumentActions = styled.div`
    display: flex;
    gap: 1rem;
    margin-top: 1rem;
`;

interface DocumentItemProps {
  documentDto: DocumentDto;
  onView?: () => void;
}

const DocumentItem = ({documentDto, onView}: DocumentItemProps) => {
  const {downloadDocumentQuery} = useDocuments({documentId: documentDto.id});

  const handleDownload = async () => {
    try {
      const result = await downloadDocumentQuery.refetch();
      if (result.data) {
        const blob = new Blob([result.data], {type: 'application/pdf'});
        const url = window.URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `document-${documentDto.id}.pdf`;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        window.URL.revokeObjectURL(url);
      }
    } catch (error) {
      console.error('Помилка завантаження документа:', error);
    }
  };

  return (
    <DocumentCard>
      <h3>Поданий документ</h3>
      <p>Подано: {new Date(documentDto.uploadedAt).toLocaleString()}</p>
      <DocumentActions>
        <ActionButton onClick={onView}>
          Переглянути
        </ActionButton>
        <ActionButton onClick={handleDownload}>
          Завантажити
        </ActionButton>
      </DocumentActions>
    </DocumentCard>
  );
};

export default DocumentItem;
