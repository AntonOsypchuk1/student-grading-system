using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class GradingCriteriaMapper
{
    public static partial GradingCriteriaDto ToDto(this GradingCriteria source);

    [MapperIgnoreTarget(nameof(GradingCriteria.Id))]
    [MapperIgnoreTarget(nameof(GradingCriteria.Assignment))]
    public static partial GradingCriteria ToEntity(this CreateGradingCriteriaCommand source);

    // The assignment update currently replaces the criterion collection rather than patching entities.
    // Keep that behavior and the old null-to-default conversion for numeric values.
    public static GradingCriteria ToEntity(this UpdateGradingCriteriaCommand source) => new()
    {
        Id = source.Id,
        Title = source.Title!,
        Description = source.Description!,
        MaxGrade = source.MaxGrade.GetValueOrDefault(),
        Weight = source.Weight.GetValueOrDefault()
    };
}
