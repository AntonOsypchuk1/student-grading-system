using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class GradingMapper
{
    public static partial GradeDto ToDto(this Grade source);

    public static AnalysisResultDto ToDto(this AnalysisResults source) => new()
    {
        Id = source.Id,
        DocumentId = source.DocumentId,
        GradeId = source.GradeId,
        GeneratedSummary = source.GeneratedSummary,
        IsApproved = source.IsApproved,
        CreatedAt = source.CreatedAt,
        Strengths = source.Strengths?.ToList() ?? [],
        AreasForImprovement = source.AreasForImprovement?.ToList() ?? [],
        Grade = source.Grade?.ToDto()
    };
}
