using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Validation;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class EvaluationTests
{
    internal static EvaluationRequest Request(string text = "Independent encoding and vector similarity.") => new(text,
        "Explain a bi-encoder.", [new("meaning", "Explain the mechanism.", 10, 1,
            [new("encoding", ["independent encoding"], true), new("similarity", ["vector similarity"])])],
        Pipeline: GradingStrategies.PageEvidence) { PageCount = 1 };

    private static PageEvaluationPipeline Pipeline(IGradingEvidenceProvider provider) => new(provider,
        NullLogger<PageEvaluationPipeline>.Instance, new EvaluationRequestValidator(TestEvaluationSettings.Default));

    [Theory]
    [InlineData(false, false, 0.3)]
    [InlineData(true, false, 0.4)]
    [InlineData(false, true, 0.4)]
    public async Task PageBaselinePreservesWeightedScoreAndReviewRisk(bool partial, bool citationIssue, double risk)
    {
        var request = Request() with { PartialExtraction = partial, Criteria =
            [new("meaning", "Mechanism", 10, 3, []), new("second", "Limitations", 5, 1, [])] };
        var result = await Pipeline(new TestProvider(_ => new(GradingStrategies.PageSource,
            [new global::SemanticAnalysis.Service.Evaluation.Models.Evidence("meaning", GradingStrategies.PageSource, .8, [], [], "Observed")
                { CitationIssues = citationIssue ? ["missing_observation"] : [] },
             new global::SemanticAnalysis.Service.Evaluation.Models.Evidence("second", GradingStrategies.PageSource, .4, [], [], "Observed")]))).EvaluateAsync(request);
        Assert.Equal(70, result.Score!.Value, 8);
        Assert.Equal(risk, result.Risk.Indicator, 8);
        Assert.True(result.Risk.RequiresTeacherReview);
        Assert.Contains("page_observations_unverified", result.Risk.Factors);
        Assert.Equal(partial, result.Risk.Factors.Contains("partial_extraction"));
        Assert.Equal(citationIssue, result.Risk.Factors.Contains("page_evidence_format_issue"));
    }

    [Fact]
    public async Task FailedProviderReturnsNoGradeAndKeepsDiagnosticFactors()
    {
        var result = await Pipeline(new TestProvider(_ => throw new HttpRequestException())).EvaluateAsync(Request());
        Assert.Null(result.Score);
        Assert.Equal(1, result.Risk.Indicator);
        Assert.True(result.Risk.RequiresTeacherReview);
        Assert.Equal(new[] { "provider_failed:" + GradingStrategies.PageSource,
            "provider_reason:" + GradingStrategies.PageSource + ":provider_error",
            "required_evidence_unavailable:" + GradingStrategies.PageSource }, result.Risk.Factors);
    }

    [Fact]
    public async Task InvalidEvidenceIsNotConvertedIntoAGrade()
    {
        var result = await Pipeline(new TestProvider(_ => new(GradingStrategies.PageSource,
            [new global::SemanticAnalysis.Service.Evaluation.Models.Evidence("meaning", GradingStrategies.PageSource, double.NaN, [], [], "Invalid")]))).EvaluateAsync(Request());
        Assert.Null(result.Score);
        Assert.Contains("provider_reason:" + GradingStrategies.PageSource + ":invalid_evidence", result.Risk.Factors);
    }

    private sealed class TestProvider(Func<EvaluationRequest, EvidenceBatch> collect) : IGradingEvidenceProvider
    {
        public string Source => GradingStrategies.PageSource;
        public Task<EvidenceBatch> CollectAsync(EvaluationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(collect(request));
    }
}
