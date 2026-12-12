using Riok.Mapperly.Abstractions;
using Contracts = SemanticAnalysis.Service.Protos;
using DomainRequests = SGS.Domain.Structures.PromptRequests;

namespace SGS.SemanticAnalysis.Client.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class PromptRequestMapper
{
    public static Contracts.EvaluateCriteriaRequest ToGrpc(this DomainRequests.EvaluateCriteriaRequest source) => new()
    {
        DocumentText = source.DocumentText,
        Criteria = { source.Criteria.Select(MapCriterion) }
    };

    public static partial Contracts.GenerateSummaryRequest ToGrpc(this DomainRequests.GenerateSummaryRequest source);

    private static partial Contracts.CriterionInfoRequest MapCriterion(DomainRequests.CriterionInfoRequest source);
}
