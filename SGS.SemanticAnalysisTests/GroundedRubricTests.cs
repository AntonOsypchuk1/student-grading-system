using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SGS.Evidence;
using SGS.Grading;
using SemanticAnalysis.Service.Validation;

namespace SGS.SemanticAnalysisTests;

public sealed class GroundedRubricTests
{
    [Fact]
    public void Catalog_preserves_original_text_and_order()
    {
        const string Document = "Скидання конфігурації роу-\r\nтера.\r\n\r\n194.254.13.0 ether1 main";
        var fragments = EvidenceFragmentCatalog.Create(Document);
        Assert.Equal(2, fragments.Count);
        Assert.Equal("E0001", fragments[0].Id);
        Assert.Equal("Скидання конфігурації роу-\r\nтера.", fragments[0].Text);
        Assert.All(fragments, fragment => Assert.Equal(fragment.Text,
            Document.Substring(fragment.StartOffset, fragment.Text.Length)));
    }

    [Fact]
    public void Long_lines_are_not_truncated_and_blank_lines_separate_fragments()
    {
        string line = new string('x', 500);
        var fragments = EvidenceFragmentCatalog.Create(line + "\n\n" + "another line");
        Assert.Equal(2, fragments.Count);
        Assert.Equal(line, fragments[0].Text);
        Assert.Equal("another line", fragments[1].Text);
    }

    [Fact]
    public async Task Valid_ids_return_original_evidence_without_transcription_or_retry()
    {
        const string Text = "роу-\n\nтера.\n\n© 194.254.13.0 ether1 main";
        var runner = new StubRunner(Response(Row("meaning", 10, "E0001", "E0002", "E0003")));
        var batch = await new GroundedRubricEvidenceProvider(runner).CollectAsync(EvaluationTests.Request(Text), default);
        var item = Assert.Single(batch.Items);
        Assert.Equal(1d, item.NormalizedScore);
        Assert.Equal(new[] { "E0001", "E0002", "E0003" }, item.EvidenceIds);
        Assert.Equal(new[] { "роу-", "тера.", "© 194.254.13.0 ether1 main" }, item.Quotes);
        Assert.False(item.HadRetry);
        Assert.Single(runner.Inputs);
    }

    [Fact]
    public async Task Repairs_only_the_failed_criterion_and_retains_valid_scores()
    {
        var request = EvaluationTests.Request("First.\n\nSecond.");
        request = request with { Criteria = [request.Criteria[0], request.Criteria[0] with { Id = "second" }] };
        var runner = new StubRunner(Response(Row("meaning", 8, "E0001"), Row("second", 7, "invented")),
            Response(Row("second", 6, "E0002")));
        var batch = await new GroundedRubricEvidenceProvider(runner).CollectAsync(request, default);
        Assert.Equal(0.8, batch.Items[0].NormalizedScore, 8);
        Assert.Equal(0.6, batch.Items[1].NormalizedScore, 8);
        Assert.False(batch.Items[0].HadRetry);
        Assert.True(batch.Items[1].HadRetry);
        var repair = runner.Inputs[1];
        Assert.Equal("second", repair.GetProperty("Criteria")[0].GetProperty("Id").GetString());
        Assert.Equal(1, repair.GetProperty("Criteria").GetArrayLength());
        Assert.Equal("Second.", repair.GetProperty("EvidenceFragments").GetProperty("E0002").GetString());
    }

    [Theory]
    [InlineData("unknown", "unknown_evidence_id")]
    [InlineData("e0001", "unknown_evidence_id")]
    [InlineData("", "unknown_evidence_id")]
    [InlineData("duplicate", "duplicate_evidence_id")]
    [InlineData("missing", "missing_evidence_ids")]
    public async Task Invalid_ids_never_turn_into_a_grade(string kind, string expectedIssue)
    {
        string[] ids = kind switch
        {
            "duplicate" => new[] { "E0001", "E0001" },
            "missing" => Array.Empty<string>(),
            _ => new[] { kind }
        };
        var invalid = Response(Row("meaning", 10, ids));
        var runner = new StubRunner(invalid, invalid);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GroundedRubricEvidenceProvider(runner).CollectAsync(EvaluationTests.Request(), default));
        Assert.Contains(expectedIssue, error.Message);
        Assert.Equal(2, runner.Inputs.Count);
    }

    [Fact]
    public async Task Valid_zero_without_ids_remains_a_candidate_score()
    {
        var runner = new StubRunner(Response(Row("meaning", 0)));
        var batch = await new GroundedRubricEvidenceProvider(runner).CollectAsync(EvaluationTests.Request(), default);
        Assert.Equal(0d, Assert.Single(batch.Items).NormalizedScore);
        Assert.Empty(batch.Items[0].EvidenceIds);
    }

    [Fact]
    public async Task Grounded_strategy_uses_existing_weighted_grading_and_partial_review()
    {
        var runner = new StubRunner(Response(Row("meaning", 8, "E0001")));
        string method = GradingStrategies.EvidenceGrounded;
        var pipeline = new OpenAnswerEvaluationPipeline([new GroundedRubricEvidenceProvider(runner)],
            new ComparativeGradeFusion(method), new HeuristicRiskEstimator(),
            NullLogger<OpenAnswerEvaluationPipeline>.Instance,
            new EvaluationRequestValidator(TestEvaluationSettings.Default), method);
        var result = await pipeline.EvaluateAsync(EvaluationTests.Request() with { PartialExtraction = true });
        Assert.Equal(80d, result.Score!.Value, 8);
        Assert.Equal(method, result.MethodVersion);
        Assert.True(result.Risk.RequiresTeacherReview);
    }

    [Fact]
    public async Task Missing_output_budget_is_classified_without_a_grade()
    {
        string method = GradingStrategies.EvidenceGrounded;
        var runner = new StubRunner() { Failure = new PromptOutputLimitException("EvaluateGroundedRubric") };
        var pipeline = new OpenAnswerEvaluationPipeline([new GroundedRubricEvidenceProvider(runner)],
            new ComparativeGradeFusion(method), new HeuristicRiskEstimator(),
            NullLogger<OpenAnswerEvaluationPipeline>.Instance,
            new EvaluationRequestValidator(TestEvaluationSettings.Default), method);
        var result = await pipeline.EvaluateAsync(EvaluationTests.Request());
        Assert.Null(result.Score);
        Assert.Contains("provider_reason:llm-evidence-ids-v1:output_limit", result.Risk.Factors);
    }

    private static GroundedRubricResponse Response(params GroundedRubricRow[] rows) => new() { Criteria = [.. rows] };
    private static GroundedRubricRow Row(string id, double score, params string[] ids) =>
        new() { Id = id, Score = score, Explanation = "Fixture explanation.", EvidenceIds = [.. ids] };

    private sealed class StubRunner(params GroundedRubricResponse[] responses) : IStructuredPromptRunner
    {
        public List<JsonElement> Inputs { get; } = [];
        public Exception? Failure { get; init; }
        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null)
            {
                throw Failure;
            }

            var response = responses[Inputs.Count];
            Assert.Equal("EvaluateGroundedRubric", prompt);
            Inputs.Add(JsonSerializer.SerializeToElement(input));
            return Task.FromResult(new PromptOutput<T>((T)(object)response, false));
        }
    }
}
