using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Models;
using SGS.Application.Services.Grading;
using SGS.DbContext.Repositories.UnitOfWork;

namespace SGS.Application.Services.Document;

public class DocumentService(
    IFileStorageService fileStorageService,
    IUnitOfWork unitOfWork,
    ILogger<DocumentService> logger)
    : BaseService(unitOfWork, logger), IDocumentService
{
    public async Task<Result<DocumentDto>> UploadDocumentAsync(UploadDocumentCommand command,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Uploading document: {FileName} for assignment: {AssignmentId}",
                command.FileName, command.AssignmentId);

            try
            {
                var assignment = await UnitOfWork.Assignments.GetByIdAsync(command.AssignmentId, cancellationToken);
                if (assignment == null)
                {
                    return Result<DocumentDto>.Failure("Assignment not found");
                }

                var studentGroup = await UnitOfWork.StudentsGroups.GetByStudentIdAsync(command.UserId, cancellationToken);
                if (studentGroup is null || !assignment.AssignmentGroups.Any(g => g.GroupId == studentGroup.Id))
                    return Result<DocumentDto>.Failure("The student is not assigned to this assignment.");

                string filePath =
                    await fileStorageService.SaveFileAsync(command.FileName, command.FileContent, cancellationToken);
                Logger.LogInformation("File saved successfully at: {FilePath}", filePath);

                var document = command.ToEntity();
                document.Id = Guid.NewGuid();
                document.FilePath = filePath;
                document.UploadedAt = DateTime.UtcNow;

                await UnitOfWork.Documents.AddDocumentAsync(document, cancellationToken);
                Logger.LogInformation("Document record created with ID: {DocumentId}", document.Id);

                return Result<DocumentDto>.Success(document.ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error uploading document: {FileName}", command.FileName);
                return Result<DocumentDto>.Failure($"Failed to upload document: {ex.Message}");
            }
        }, cancellationToken);
    }

    public async Task<Result<DocumentDto?>> GetDocumentByIdAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving document with ID: {DocumentId}", id);

        try
        {
            var document = await UnitOfWork.Documents.GetByIdAsync(id, cancellationToken);

            if (document == null)
            {
                Logger.LogWarning("Document not found with ID: {DocumentId}", id);
                return Result<DocumentDto?>.Failure("Document not found.");
            }

            Logger.LogInformation("Successfully retrieved document with ID: {DocumentId}", id);
            return Result<DocumentDto?>.Success(document.ToDto());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving document with ID: {DocumentId}", id);
            return Result<DocumentDto?>.Failure($"Failed to retrieve document: {ex.Message}");
        }
    }

    public async Task<Result<byte[]>> GetDocumentContentBytesAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving content for document with ID: {DocumentId}", id);

        try
        {
            var document = await UnitOfWork.Documents.GetByIdAsync(id, cancellationToken);

            if (document == null)
            {
                Logger.LogWarning("Document not found with ID: {DocumentId}", id);
                return Result<byte[]>.Failure("Document not found.");
            }

            byte[] fileContent = await fileStorageService.GetFileAsync(document.FilePath, cancellationToken);
            Logger.LogInformation("Successfully retrieved content for document with ID: {DocumentId}", id);
        
            return Result<byte[]>.Success(fileContent);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving document content with ID: {DocumentId}", id);
            return Result<byte[]>.Failure($"Failed to retrieve document content: {ex.Message}");
        }
    }

    public async Task<Result<string>> GetDocumentContentTextAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving content for document with ID: {DocumentId}", id);
        
        try
        {
            var document = await UnitOfWork.Documents.GetByIdAsync(id, cancellationToken);

            if (document == null)
            {
                Logger.LogWarning("Document not found with ID: {DocumentId}", id);
                return Result<string>.Failure("Document not found.");
            }
                
            string filePath = document.FilePath;
                
            string fileContent = await fileStorageService.GetFileTextAsync(filePath, cancellationToken);
            Logger.LogInformation("Successfully retrieved content for document with ID: {DocumentId}", id);

            return Result<string>.Success(fileContent);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error extracting text from document {DocumentId}", id);
            return Result<string>.Failure($"Failed to retrieve document content: {ex.Message}");
        }
    }

    public async Task<Result<IEnumerable<DocumentDto>?>> GetDocumentsByUserIdAsync(Guid userId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving documents for user with ID: {UserId}", userId);

        try
        {
            var documents = await UnitOfWork.Documents.GetDocumentsByUserIdAsync(userId, cancellationToken);
            Logger.LogInformation("Successfully retrieved {Count} documents for user: {UserId}",
                documents.Count(), userId);
            
            var resultDocuments = documents.Select(DocumentMapper.ToDto).ToList();

            foreach (var document in resultDocuments)
            {
                var grades = await UnitOfWork.Grades.GetByDocumentIdAsync(document.Id, cancellationToken);
                var grade = grades.FirstOrDefault();

                if (grade == null)
                {
                    continue;
                }

                document.Grade = grade.EditedGrade ?? grade.GeneratedGrade;
                document.IsFinalized = grade.IsFinalized;
            }

            return Result<IEnumerable<DocumentDto>?>.Success(resultDocuments);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving documents for user with ID: {UserId}", userId);
            return Result<IEnumerable<DocumentDto>?>.Failure($"Failed to retrieve documents: {ex.Message}");
        }
    }

    public async Task<Result<IEnumerable<DocumentDto>>> GetDocumentsByUserIdAndAssignmentIdAsync(Guid userId, Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving documents for user with ID {UserId}, and assignment with ID {AssignmentId}", userId, assignmentId);

        try
        {
            var documents = await UnitOfWork.Documents
                .GetDocumentsByUserIdAndAssignmentIdAsync(userId, assignmentId, cancellationToken);
            Logger.LogInformation("Successfully retrieved {Count} documents for user: {UserId}",
                documents.Count(), userId);

            return Result<IEnumerable<DocumentDto>>.Success(documents.Select(DocumentMapper.ToDto).ToList());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving documents for user and assignment with IDs: {UserId}, {AssignmentId}", userId, assignmentId);
            return Result<IEnumerable<DocumentDto>>.Failure($"Failed to retrieve documents: {ex.Message}");
        }
    }

    public Task<Result<IEnumerable<DocumentDto>>> GetDocumentsByAssignmentIdAsync(Guid assignmentId, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving documents for assignment with ID: {AssignmentId}", assignmentId);

        return ExecuteInTransactionAsync(async () =>
        {
            try
            {
                var documents = await UnitOfWork.Documents.GetDocumentsByAssignmentIdAsync(assignmentId, cancellationToken);
                Logger.LogInformation("Successfully retrieved {Count} documents for assignment: {AssignmentId}",
                    documents.Count(), assignmentId);

                var resultDocuments = documents.Select(DocumentMapper.ToDto).ToList();

                foreach (var document in resultDocuments)
                {
                    var grades = await UnitOfWork.Grades.GetByDocumentIdAsync(document.Id, cancellationToken);
                    var grade = grades.FirstOrDefault();

                    if (grade == null)
                    {
                        continue;
                    }

                    document.Grade = grade.EditedGrade ?? grade.GeneratedGrade;
                    document.IsFinalized = grade.IsFinalized;
                }

                return Result<IEnumerable<DocumentDto>?>.Success(resultDocuments);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error retrieving documents for assignment with ID: {AssignmentId}", assignmentId);
                return Result<IEnumerable<DocumentDto>>.Failure($"Failed to retrieve documents: {ex.Message}");
            }
        }, cancellationToken);
    }

    public async Task<Result<DocumentDto?>> GetDocumentByUserIdAndAssignmentIdAsync(Guid userId, Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving document for user with ID {UserId}, and assignment with ID {AssignmentId}", userId, assignmentId);

        try
        {
            var document = await UnitOfWork.Documents.GetDocumentByUserIdAndAssignmentIdAsync(userId, assignmentId, cancellationToken);

            if (document == null)
            {
                Logger.LogWarning("Document not found for user and assignment with IDs: {UserId}, {AssignmentId}", userId, assignmentId);
                return Result<DocumentDto?>.Failure("Document not found.");
            }

            Logger.LogInformation("Successfully retrieved document for user and assignment with IDs: {UserId}, {AssignmentId}", userId, assignmentId);
            return Result<DocumentDto?>.Success(document.ToDto());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving document for user and assignment with IDs: {UserId}, {AssignmentId}", userId, assignmentId);
            return Result<DocumentDto?>.Failure($"Failed to retrieve document: {ex.Message}");
        }
    }

    public async Task<Result<bool>> DeleteDocumentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await AtomicEvaluationAdmission.Gate.WaitAsync(cancellationToken);
        try
        {
            return await ExecuteInTransactionAsync(async () =>
            {
                Logger.LogInformation("Deleting document with ID: {DocumentId}", id);

                try
                {
                    var document = await UnitOfWork.Documents.GetByIdAsync(id, cancellationToken);

                    if (document == null)
                    {
                        Logger.LogWarning("Document not found with ID: {DocumentId}", id);
                        return Result<bool>.Failure("Document not found.");
                    }
                
                    if (await UnitOfWork.Documents.HasAtomicEvaluationAsync(id, cancellationToken))
                    {
                        return Result<bool>.Failure("Documents with atomic evaluations must be retained for review.");
                    }

                    await fileStorageService.DeleteFileAsync(document.FilePath, cancellationToken);
                    Logger.LogInformation("File deleted successfully from path: {FilePath}", document.FilePath);
                
                    UnitOfWork.Documents.Delete(document);
                    Logger.LogInformation("Document record deleted with ID: {DocumentId}", document.Id);
                
                    return Result<bool>.Success(true);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Error deleting document with ID: {DocumentId}", id);
                    return Result<bool>.Failure($"Failed to delete document: {ex.Message}");
                }
            }, cancellationToken);
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }
}
