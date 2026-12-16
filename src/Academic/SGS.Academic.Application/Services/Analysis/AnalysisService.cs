using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Models;
using SGS.Application.Services.Grading;
using SGS.Domain.Entities;
using SGS.DbContext.Repositories.UnitOfWork;

namespace SGS.Application.Services.Analysis;

public class AnalysisService(
    IUnitOfWork unitOfWork,
    ILogger<GradingService> logger)
    : BaseService(unitOfWork, logger), IAnalysisService
{
    public async Task<Result<AnalysisResultDto?>> GetAnalysisResultByDocumentIdAsync(Guid documentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving analysis result for document ID: {DocumentId}", documentId);

        try
        {
            var results = await UnitOfWork.AnalysisResults.GetByDocumentIdAsync(documentId, cancellationToken);
            var analysisResult = results?.FirstOrDefault();
            if (analysisResult == null)
            {
                Logger.LogWarning("No analysis result found for document ID: {DocumentId}", documentId);
                return Result<AnalysisResultDto?>.Success(null);
            }
            
            var grade = await UnitOfWork.Grades.GetByIdAsync(analysisResult.GradeId, cancellationToken);
            if (grade == null)
            {
                Logger.LogWarning("No grade found for analysis result ID: {AnalysisId}", analysisResult.Id);
                return Result<AnalysisResultDto?>.Failure("Grade not found for the analysis result.");
            }

            var analysisDto = new AnalysisResultDto
            {
                Id = analysisResult.Id,
                DocumentId = analysisResult.DocumentId,
                GradeId = grade.Id,
                GeneratedSummary = analysisResult.GeneratedSummary,
                Strengths = analysisResult.Strengths,
                AreasForImprovement = analysisResult.AreasForImprovement,
                IsApproved = analysisResult.IsApproved,
                CreatedAt = analysisResult.CreatedAt,
                Grade = grade.ToDto()
            };
            
            if (analysisDto.Grade == null)
            {
                Logger.LogWarning("Grade mapping failed for analysis result ID: {AnalysisId}", analysisResult.Id);
            }

            Logger.LogInformation("Successfully retrieved analysis result for document ID: {DocumentId}", documentId);
            return Result<AnalysisResultDto?>.Success(analysisDto);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving analysis result for document ID: {DocumentId}", documentId);
            return Result<AnalysisResultDto?>.Failure($"Failed to retrieve analysis result: {ex.Message}");
        }
    }

    public async Task<Result<AnalysisResultDto?>> GetAnalysisResultByIdAsync(Guid analysisId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving analysis result by ID: {AnalysisId}", analysisId);

        try
        {
            var result = await UnitOfWork.AnalysisResults.GetByIdAsync(analysisId, cancellationToken);
            if (result == null)
            {
                Logger.LogWarning("No analysis result found with ID: {AnalysisId}", analysisId);
                return Result<AnalysisResultDto?>.Success(null);
            }
            
            Logger.LogInformation("Successfully retrieved analysis result with ID: {AnalysisId}", analysisId);
            return Result<AnalysisResultDto?>.Success(result.ToDto());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving analysis result with ID: {AnalysisId}", analysisId);
            return Result<AnalysisResultDto?>.Failure($"Failed to retrieve analysis result: {ex.Message}");
        }
    }
}