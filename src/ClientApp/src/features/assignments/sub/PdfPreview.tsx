import styled from 'styled-components';
import {useEffect, useState} from 'react';
import {LoadingSpinner} from "../../../components/shared/StyledComponents.ts";
import {useDocuments} from "../../../hooks/useDocuments.ts";

const PreviewContainer = styled.div`
    padding: 24px;
    background: white;
    border-radius: 8px;
    box-shadow: 0 2px 4px rgba(0, 0, 0, 0.1);
    overflow: auto;
`;

const IframeContainer = styled.div`
    width: 100%;
    height: 500px;
    border: 1px solid ${props => props.theme.colors.gray[100]};
    border-radius: 4px;
    overflow: hidden;
`;

interface PdfPreviewProps {
  documentId: string;
  /** Optional physical PDF page; support depends on the browser PDF viewer. */
  page?: number;
  navigationToken?: number;
}

export const PdfPreview = ({documentId, page, navigationToken}: PdfPreviewProps) => {
  const [isLoading, setIsLoading] = useState(true);
  const [pdfUrl, setPdfUrl] = useState<string | null>(null);

  const {downloadDocumentQuery} = useDocuments({documentId});
  const {data: documentContent, isLoading: isDocumentLoading, isError} = downloadDocumentQuery;

  useEffect(() => {
    if (documentContent) {
      const url = URL.createObjectURL(documentContent);
      setPdfUrl(url);

      return () => {
        URL.revokeObjectURL(url);
      };
    }
  }, [documentContent]);

  if (isError) {
    return (
      <PreviewContainer>
        <div>Помилка завантаження документа: {downloadDocumentQuery.error.message}</div>
      </PreviewContainer>
    );
  }

  if (isDocumentLoading || !pdfUrl) {
    return (
      <PreviewContainer>
        <LoadingSpinner/>
      </PreviewContainer>
    );
  }


  return (
    <PreviewContainer>
      <h2>Попередній перегляд документа</h2>
      <IframeContainer>
        {isLoading && <LoadingSpinner/>}
        <iframe
          key={`${page ?? 0}:${navigationToken ?? 0}`}
          src={`${pdfUrl}#${page === undefined ? 'toolbar=0' : `page=${page}&toolbar=1`}`}
          width="100%"
          height="100%"
          onLoad={() => setIsLoading(false)}
          style={{border: 'none'}}
          title="Попередній перегляд PDF"
        />
      </IframeContainer>
    </PreviewContainer>
  );
};
