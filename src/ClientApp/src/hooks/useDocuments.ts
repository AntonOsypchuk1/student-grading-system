import {useMutation, useQuery, useQueryClient} from "@tanstack/react-query";
import * as documentApi from "../api/apiEndpoints/DocumentsApi.ts";
import type {DocumentDto} from "../types/DocumentTypes.ts";

interface UseDocumentProps {
  userId?: string;
  documentId?: string;
  assignmentId?: string;
}

export const useDocuments = (props: UseDocumentProps) => {
  const queryClient = useQueryClient();

  const getDocumentsByUserId = useQuery({
    queryKey: ["documents", props?.userId],
    queryFn: async () => {
      if (!props?.userId) {
        throw new Error("User ID is required");
      }
      return await documentApi.getDocumentsByUser(props.userId)
    },
    enabled: !!props?.userId
  });

  const getDocumentById = useQuery({
    queryKey: ["document", props?.documentId],
    queryFn: async () => {
      if (!props?.documentId) {
        throw new Error("Document ID is required");
      }
      return await documentApi.getDocumentById(props.documentId)
    },
    enabled: !!props?.documentId
  });

  const getDocumentsByAssignmentIdQuery = useQuery({
    queryKey: ["documentsByAssignment", props?.assignmentId],
    queryFn: async () => {
      if (!props?.assignmentId) {
        throw new Error("Assignment ID is required");
      }
      return await documentApi.getDocumentsByAssignmentId(props.assignmentId);
    },
    enabled: !!props?.assignmentId,
  });

  const getDocumentByUserIdAndAssignmentId = useQuery({
    queryKey: ["documentByUser", props.userId, props.assignmentId],
    queryFn: async () => {
      if (!props?.userId || !props?.assignmentId) {
        throw new Error("User ID and Assignment ID are required");
      }
      return await documentApi.getDocumentByUserIdAndAssignmentId(props.userId, props.assignmentId);
    },
    enabled: !!props?.userId && !!props?.assignmentId,
  });

  const downloadDocumentQuery = useQuery({
    queryKey: ["documentContent", props?.documentId],
    queryFn: async () => {
      if (!props?.documentId) {
        throw new Error("Document ID is required");
      }
      return await documentApi.downloadDocument(props.documentId);
    },
    enabled: !!props?.documentId,
    staleTime: 5 * 60 * 1000
  });

  function refreshSubmissions(document?: DocumentDto, deletedId?: string) {
    const userId = document?.userId;
    const assignmentId = document?.assignmentId;
    return Promise.all([
      queryClient.invalidateQueries({queryKey: userId ? ["studentSubmissions", userId] : ["studentSubmissions"]}),
      queryClient.invalidateQueries({queryKey: userId ? ["documents", userId] : ["documents"]}),
      queryClient.invalidateQueries({queryKey: assignmentId ? ["documentsByAssignment", assignmentId] : ["documentsByAssignment"]}),
      queryClient.invalidateQueries({
        queryKey: ["documentByUser"],
        predicate: query => !assignmentId || query.queryKey[2] === assignmentId,
      }),
      queryClient.invalidateQueries({queryKey: assignmentId ? ["analysisResults", assignmentId] : ["analysisResults"]}),
      queryClient.invalidateQueries({queryKey: ["grades"]}),
      ...(deletedId ? [
        queryClient.invalidateQueries({queryKey: ["document", deletedId]}),
        queryClient.invalidateQueries({queryKey: ["documentContent", deletedId]}),
        queryClient.invalidateQueries({queryKey: ["analysisResults", deletedId]}),
      ] : []),
    ]);
  }

  const deleteDocumentMutation = useMutation({
    mutationFn: documentApi.deleteDocument,
    onSuccess: (deleted, documentId) => {
      if (!deleted) return;
      const document = queryClient.getQueryData<DocumentDto>(["document", documentId]);
      return refreshSubmissions(document, documentId);
    },
  });

  const uploadDocumentMutation = useMutation({
    mutationFn: documentApi.uploadDocument,
    onSuccess: document => refreshSubmissions(document),
  });

  return {
    getDocumentsByUserId,
    getDocumentById,
    getDocumentsByAssignmentIdQuery,
    getDocumentByUserIdAndAssignmentId,
    uploadDocumentMutation,
    downloadDocumentQuery,
    deleteDocumentMutation
  };
};
