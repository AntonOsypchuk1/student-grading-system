import {useForm} from 'react-hook-form';
import styled from 'styled-components';
import {Action, ErrorText, Hint, Panel, Row} from '../setup/SetupStyles.ts';
import {useRef, useState} from 'react';
import {useDocuments} from "../../../hooks/useDocuments.ts";
import {useNavigate} from "react-router-dom";

const UploadArea = styled.div<{ $isDragActive?: boolean; $hasError?: boolean }>`
    border: 2px dashed ${props =>
            props.$hasError
                    ? props.theme.colors.danger
                    : props.$isDragActive
                            ? props.theme.colors.primary
                            : props.theme.colors.gray[300]};
    border-radius: 8px;
    display: grid;
    gap: .25rem;
    padding: 1.5rem;
    text-align: center;
    background: ${props =>
            props.$isDragActive
                    ? `${props.theme.colors.primary}11`
                    : props.theme.colors.white};
    transition: all ${props => props.theme.transitions.default};
    cursor: pointer;

    &:hover {
        border-color: ${props => props.theme.colors.primary};
    }
`;

const HiddenInput = styled.input`
    display: none;
`;

const FileInfo = styled.div`
    padding: .75rem;
    background: ${props => props.theme.colors.gray[100]};
    border-radius: 4px;
    display: flex;
    align-items: center;
    gap: 12px;
`;

const FileIcon = styled.div`
    color: ${props => props.theme.colors.primary};
    font-size: 24px;
`;

const FileDetails = styled.div`
    flex: 1;
    min-width: 0;
    text-align: start;
`;

const FileName = styled.div`
    overflow-wrap: anywhere;
    font-weight: 500;
    color: ${props => props.theme.colors.gray[800]};
`;

const FileSize = styled.div`
    font-size: 0.875rem;
    color: ${props => props.theme.colors.gray[500]};
`;

interface SubmissionForm {
  file: FileList;
}

interface AssignmentSubmissionProps {
  assignmentId: string;
  userId: string | undefined;
}

const formatFileSize = (bytes: number) => {
  if (bytes === 0) return '0 Bytes';
  const k = 1024;
  const sizes = ['Bytes', 'KB', 'MB', 'GB'];
  const i = Math.floor(Math.log(bytes) / Math.log(k));
  return `${parseFloat((bytes / Math.pow(k, i)).toFixed(2))} ${sizes[i]}`;
};

const AssignmentSubmission = ({assignmentId, userId}: AssignmentSubmissionProps) => {
  const [dragActive, setDragActive] = useState(false);
  const [uploadError, setUploadError] = useState('');
  const [uncertainUpload, setUncertainUpload] = useState(false);
  const uploadGate = useRef(false);
  const {register, handleSubmit, formState: {errors, isSubmitting}, watch, setValue, resetField} = useForm<SubmissionForm>({mode: 'onChange'});
  const selectedFile = watch('file')?.[0];
  const {uploadDocumentMutation} = useDocuments({});
  const navigate = useNavigate();

  const onSubmit = async (data: SubmissionForm) => {
    if (!userId || uploadGate.current || uncertainUpload) return;
    uploadGate.current = true;
    setUploadError('');
    try {
      const formData = new FormData();
      formData.append('File', data.file[0]);
      formData.append('UserId', userId);
      formData.append('AssignmentId', assignmentId);
      const created = await uploadDocumentMutation.mutateAsync(formData);
      navigate(`/assignments/${assignmentId}/submission?document=${encodeURIComponent(created.id)}`);
    } catch {
      // Upload does not yet have an idempotency key. Never automatically replay an ambiguous write.
      setUncertainUpload(true);
      setUploadError('Не вдалося підтвердити завантаження. Перевірте список подань перед повторною спробою.');
    } finally {
      uploadGate.current = false;
    }
  };

  const handleDrag = (e: React.DragEvent) => {
    e.preventDefault();
    e.stopPropagation();
    if (e.type === "dragenter" || e.type === "dragover") {
      setDragActive(true);
    } else if (e.type === "dragleave" &&
      !(e.relatedTarget instanceof Node && e.currentTarget.contains(e.relatedTarget))) {
      setDragActive(false);
    }
  };

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    e.stopPropagation();
    setDragActive(false);
    if (e.dataTransfer.files.length) {
      setValue('file', e.dataTransfer.files, {shouldValidate: true});
    }
  };

  return (
    <Panel as="form" onSubmit={handleSubmit(onSubmit)}>
      <Row style={{justifyContent: 'space-between'}}>
        <h3>Здати роботу</h3>
        <Action type="submit" disabled={isSubmitting || !selectedFile || !!errors.file || !userId || uncertainUpload}>
          {isSubmitting ? 'Завантаження…' : 'Здати роботу'}
        </Action>
      </Row>
      <UploadArea
        $isDragActive={dragActive}
        $hasError={!!errors.file}
        onDragEnter={handleDrag}
        onDragLeave={handleDrag}
        onDragOver={handleDrag}
        onDrop={handleDrop}
        onClick={() => document.getElementById('file-upload')?.click()}
      >
        {selectedFile ? (
          <FileInfo>
            <FileIcon>📄</FileIcon>
            <FileDetails>
              <FileName>{selectedFile.name}</FileName>
              <FileSize>{formatFileSize(selectedFile.size)}</FileSize>
            </FileDetails>
            <Action type="button" $secondary onClick={event => {event.stopPropagation(); resetField('file');}}>
              Видалити
            </Action>
          </FileInfo>
        ) : (
          <>
            <span>Перетягніть PDF-файл сюди або клацніть, щоб вибрати</span>
            <Hint>Підтримувані формати: PDF</Hint>
          </>
        )}
      </UploadArea>
      <HiddenInput
        id="file-upload"
        type="file"
        accept=".pdf"
        {...register('file', {
          required: 'Будь-ласка, додайте файл',
          validate: {
            isPDF: files => {
              const file = files?.[0];
              return !file || file.type === 'application/pdf' ||
                (!file.type && /\.pdf$/i.test(file.name)) || 'Допускаються тільки PDF-файли';
            }
          }
        })}
      />
      {errors.file && (
        <ErrorText role="alert">{errors.file.message}</ErrorText>
      )}
      {uploadError && <ErrorText role="alert">{uploadError}</ErrorText>}
      {uncertainUpload && (
        <Row>
          <Action type="button" $secondary onClick={() => navigate(`/assignments/${assignmentId}/submission`)}>
            Перевірити подання
          </Action>
        </Row>
      )}
    </Panel>
  );
};

export default AssignmentSubmission;