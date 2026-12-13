using SGS.Application.Mappings;
using Contracts = SemanticAnalysis.Service.Protos;
using DomainRequests = SGS.Domain.Structures.PromptRequests;

namespace SGS.ServicesTests.Mappings;

public class PromptMappingTests
{
    [Fact]
    public void Criteria_request_preserves_order_and_weights()
    {
        var source = new DomainRequests.EvaluateCriteriaRequest
        {
            DocumentText = "submission",
            Criteria = [
                new() { Id = "a", Title = "A", Description = "first", MaxGrade = 20, Weight = 0.25 },
                new() { Id = "b", Title = "B", Description = "second", MaxGrade = 80, Weight = 0.75 }
            ]
        };

        var mapped = source.ToGrpc();

        Assert.Equal(source.DocumentText, mapped.DocumentText);
        Assert.Equal(new[] { "a", "b" }, mapped.Criteria.Select(c => c.Id));
        Assert.Equal("A", mapped.Criteria[0].Title);
        Assert.Equal("first", mapped.Criteria[0].Description);
        Assert.Equal(20d, mapped.Criteria[0].MaxGrade);
        Assert.Equal(0.75, mapped.Criteria[1].Weight);
    }

    [Fact]
    public void Criteria_response_preserves_all_fields_and_copies_lists()
    {
        var source = new Contracts.EvaluateCriteriaResponse
        {
            CriteriaResults = { new Contracts.CriterionResultResponse
            {
                Id = "a", Title = "A", Score = 42, Weight = 0.25, Justification = "reason",
                Strengths = { "clear" }, Improvements = { "detail" }
            } }
        };

        var mapped = Assert.Single(source.ToDomain().CriteriaResults);
        Assert.Equal("a", mapped.Id);
        Assert.Equal("A", mapped.Title);
        Assert.Equal(42d, mapped.Score);
        Assert.Equal(0.25, mapped.Weight);
        Assert.Equal("reason", mapped.Justification);
        Assert.Equal("clear", Assert.Single(mapped.Strengths));
        Assert.Equal("detail", Assert.Single(mapped.Improvements));
        mapped.Strengths.Add("extra");
        Assert.Single(source.CriteriaResults[0].Strengths);
    }

    [Fact]
    public void Summary_mapping_preserves_scale_and_feedback()
    {
        var request = new DomainRequests.GenerateSummaryRequest { EvaluationResult = "details", Score = 4, MaxScore = 5 };
        var mappedRequest = request.ToGrpc();
        Assert.Equal("details", mappedRequest.EvaluationResult);
        Assert.Equal(4d, mappedRequest.Score);
        Assert.Equal(5d, mappedRequest.MaxScore);

        var response = new Contracts.GenerateSummaryResponse
        {
            Summary = "summary", Strengths = { "strength" }, Improvements = { "improvement" }
        };
        var mapped = response.ToDomain();
        Assert.Equal("summary", mapped.Summary);
        Assert.Equal("strength", Assert.Single(mapped.Strengths));
        Assert.Equal("improvement", Assert.Single(mapped.Improvements));
        mapped.Improvements.Clear();
        Assert.Single(response.Improvements);
    }

}
