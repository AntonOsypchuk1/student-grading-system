using Riok.Mapperly.Abstractions;
using Contracts = SemanticAnalysis.Service.Protos;
using DomainResponses = SGS.Domain.Structures.PromptResponses;

namespace SGS.SemanticAnalysis.Client.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class PromptResponseMapper
{
    public static partial DomainResponses.EvaluateCriteriaResponse ToDomain(this Contracts.EvaluateCriteriaResponse source);

    public static partial DomainResponses.GenerateSummaryResponse ToDomain(this Contracts.GenerateSummaryResponse source);

    private static partial DomainResponses.CriterionResultResponse MapCriterion(Contracts.CriterionResultResponse source);
}
