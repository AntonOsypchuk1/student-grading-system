using System.Text.Json;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicEvidenceProviderTests
{
    [Fact]
    public async Task Classifies_all_items_in_one_call_and_scores_only_validated_judgments()
    {
        const string Document = "Router 1: reset without defaults.\r\n\r\nRouter 2: no reset evidence.";
        var rubric = Rubric();
        var runner = new StubRunner(Response(
            Row("reset-1", "Supported", "E0001"),
            Row("reset-2", "InsufficientEvidence")));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default)
            .CollectAsync("Reset both routers.", Document, rubric);
        var result = new AtomicRubricScorer().Score(rubric, batch);

        Assert.Equal(1, runner.Calls);
        Assert.Equal("EvaluateAtomicRubric", runner.Prompt);
        Assert.Equal(rubric.Sha256, batch.RubricSha256);
        Assert.Equal(5, result.CandidateScore, 8);
        Assert.Equal(5, result.UnresolvedCredit, 8);
        Assert.True(result.RequiresReview);
        Assert.All(batch.Fragments, f => Assert.Equal(f.Text, Document.Substring(f.StartOffset, f.Text.Length)));
        var input = runner.Input;
        Assert.Equal("Reset both routers.", input.GetProperty("question").GetString());
        Assert.Equal("Router 1: reset without defaults.", input.GetProperty("evidenceFragments").GetProperty("E0001").GetString());
        var items = input.GetProperty("criteria")[0].GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("reset-1", items[0].GetProperty("id").GetString());
        Assert.False(items[0].TryGetProperty("points", out _));
        Assert.False(items[0].TryGetProperty("score", out _));
        Assert.False(input.TryGetProperty("reference", out _));
    }

    [Theory]
    [InlineData("supported")]
    [InlineData("0")]
    [InlineData("Unknown")]
    [InlineData("")]
    public async Task Rejects_unknown_or_noncanonical_states_without_repair(string state)
    {
        var runner = new StubRunner(Response(Row("reset-1", state, "E0001"), Row("reset-2", "InsufficientEvidence")));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Evidence.", Rubric()));
        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData("invented")]
    [InlineData("")]
    public async Task Invalid_references_cannot_be_converted_to_credit(string id)
    {
        var rubric = Rubric();
        var runner = new StubRunner(Response(Row("reset-1", "Supported", id), Row("reset-2", "InsufficientEvidence")));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Evidence.", rubric);
        Assert.Throws<InvalidDataException>(() => new AtomicRubricScorer().Score(rubric, batch));
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Missing_judgments_abstain_instead_of_receiving_zero()
    {
        var rubric = Rubric();
        var runner = new StubRunner(Response(Row("reset-1", "Supported", "E0001")));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Evidence.", rubric);
        Assert.Throws<InvalidDataException>(() => new AtomicRubricScorer().Score(rubric, batch));
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Cannot_score_batch_against_a_modified_rubric()
    {
        var runner = new StubRunner(Response(Row("reset-1", "Supported", "E0001"), Row("reset-2", "InsufficientEvidence")));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Evidence.", Rubric());
        Assert.Throws<InvalidDataException>(() => new AtomicRubricScorer().Score(Rubric("v2"), batch));
    }

    [Fact]
    public async Task Unexpected_prompt_retry_is_rejected()
    {
        var runner = new StubRunner(Response(Row("reset-1", "Supported", "E0001"), Row("reset-2", "InsufficientEvidence"))) { HadRetry = true };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Evidence.", Rubric()));
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Invalid_or_cancelled_input_does_not_invoke_model()
    {
        var runner = new StubRunner(Response());
        var provider = new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default);
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CollectAsync("Reset.", " \n ", Rubric()));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CollectAsync("Reset.", new string('x', 100_001), Rubric()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.CollectAsync("Reset.", "Evidence.", Rubric(), new CancellationToken(true)));
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Shared_reset_evidence_cannot_confirm_two_distinct_routers()
    {
        var rubric = Rubric();
        var runner = new StubRunner(Response(Row("reset-1", "Supported", "E0001"), Row("reset-2", "Supported", "E0001")));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset both routers.", "One reset dialog.", rubric);
        var result = new AtomicRubricScorer().Score(rubric, batch);
        Assert.Equal(0, result.CandidateScore, 8);
        Assert.Equal(10, result.UnresolvedCredit, 8);
        Assert.All(result.Criteria.Single().Items, item => Assert.Equal("shared_distinct_evidence", item.Issue));
        Assert.All(batch.Judgments, item => Assert.Equal(AtomicEvidenceState.Supported, item.State));
    }

    private static AtomicRubric Rubric(string version = "v1") => new("reset", version, 10,
    [new AtomicRubricCriterion("reset", 10, 1,
        [new AtomicRubricItem("reset-1", 5, "First router reset", "Actual reset evidence", DistinctEvidenceGroup: "resets"),
         new AtomicRubricItem("reset-2", 5, "Other router reset", "Distinct reset evidence", DistinctEvidenceGroup: "resets")])]);

    private static AtomicRubricResponse Response(params AtomicRubricRow[] rows) => new() { Items = rows.ToList() };
    private static AtomicRubricRow Row(string id, string state, params string[] ids) => new()
    {
        Id = id, State = state, EvidenceIds = ids.ToList(), Explanation = "Fixture observation."
    };

    private sealed class StubRunner(AtomicRubricResponse response) : IStructuredPromptRunner
    {
        public int Calls { get; private set; }
        public bool HadRetry { get; init; }
        public string? Prompt { get; private set; }
        public JsonElement Input { get; private set; }

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            Calls++;
            Prompt = prompt;
            Input = JsonSerializer.SerializeToElement(input, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return Task.FromResult(new PromptOutput<T>((T)(object)response, HadRetry));
        }
    }
}
