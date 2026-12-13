using System.Text.Json;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;

namespace SGS.SemanticAnalysisTests;

public sealed class TargetedRubricRepairTests
{
    [Theory]
    [InlineData("Скидання конфігурації через Winbox було виконано для першого роу-\n\nтера.",
        "Скидання конфігурації через Winbox було виконано для першого роутера.")]
    [InlineData("Налашту-\r\n  вання.", "Налаштування.")]
    [InlineData("Налашту\u00ADвання.", "Налаштування.")]
    [InlineData("configu\u00AD\n  ration", "configuration")]
    [InlineData("peer-to-peer", "peer-to-peer")]
    public async Task LayoutNormalizationPreservesOriginalEvidence(string document, string quote)
    {
        var runner = new StubRunner(Response(Row("meaning", 10, quote)));
        var batch = await new LlmRubricEvidenceProvider(runner)
            .CollectAsync(EvaluationTests.Request(document), default);

        var evidence = Assert.Single(batch.Items);
        Assert.Equal(document, Assert.Single(evidence.Quotes));
        Assert.False(evidence.HadRetry);
        Assert.Equal(new[] { "EvaluateRubric" }, runner.Prompts);
    }

    [Theory]
    [InlineData("no-\ndefaults=yes", "nodefaults=yes")]
    [InlineData("172.16.1.1", "172.16.1.2")]
    [InlineData("пів-острів", "півострів")]
    [InlineData("роу-\n\n\nтера", "роутера")]
    [InlineData("не налаштовано", "налаштовано успішно")]
    public async Task ChangedTechnicalOrNonLayoutTextIsRejected(string document, string quote)
    {
        var invalid = Response(Row("meaning", 10, quote));
        var runner = new StubRunner(invalid, invalid);
        await Assert.ThrowsAsync<InvalidDataException>(() => new LlmRubricEvidenceProvider(runner)
            .CollectAsync(EvaluationTests.Request(document), default));
        Assert.Equal(2, runner.Prompts.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyFailedOrMissingCriterionIsRepaired(bool missing)
    {
        const string Document = "Original evidence.";
        var request = TwoCriteria(Document);
        var first = Row("meaning", 8, Document);
        var initial = missing ? Response(first) : Response(first, Row("second", 10, "invented"));
        var runner = new StubRunner(initial, Response(Row("second", 7, Document)));
        var batch = await new LlmRubricEvidenceProvider(runner).CollectAsync(request, default);

        Assert.Equal(new[] { "EvaluateRubric", "RepairRubricEvidence" }, runner.Prompts);
        Assert.Equal(new[] { "second" }, runner.LastCriterionIds());
        Assert.Equal(new[] { "meaning", "second" }, batch.Items.Select(e => e.CriterionId));
        Assert.Equal(0.8, batch.Items[0].NormalizedScore, 8);
        Assert.Equal(0.7, batch.Items[1].NormalizedScore, 8);
        Assert.False(batch.Items[0].HadRetry);
        Assert.True(batch.Items[1].HadRetry);
    }

    [Fact]
    public async Task RepairCannotOverwriteAnAlreadyValidatedCriterion()
    {
        const string Document = "Original evidence.";
        var runner = new StubRunner(
            Response(Row("meaning", 8, Document), Row("second", 10, "invented")),
            Response(Row("second", 7, Document), Row("meaning", 10, Document)));
        await Assert.ThrowsAsync<InvalidDataException>(() => new LlmRubricEvidenceProvider(runner)
            .CollectAsync(TwoCriteria(Document), default));
        Assert.Equal(new[] { "second" }, runner.LastCriterionIds());
        Assert.Equal(2, runner.Prompts.Count);
    }

    [Fact]
    public async Task UnknownCriterionTriggersFullRepair()
    {
        const string Document = "Original evidence.";
        var runner = new StubRunner(
            Response(Row("meaning", 8, Document), Row("second", 7, Document), Row("unknown", 10, Document)),
            Response(Row("meaning", 8, Document), Row("second", 7, Document)));
        var batch = await new LlmRubricEvidenceProvider(runner).CollectAsync(TwoCriteria(Document), default);
        Assert.Equal(new[] { "meaning", "second" }, runner.LastCriterionIds());
        Assert.All(batch.Items, item => Assert.True(item.HadRetry));
    }

    private static EvaluationRequest TwoCriteria(string document)
    {
        var request = EvaluationTests.Request(document);
        return request with { Criteria = [request.Criteria[0], request.Criteria[0] with { Id = "second" }] };
    }

    private static RubricResponse Response(params RubricRow[] rows) => new() { Criteria = [.. rows] };
    private static RubricRow Row(string id, double score, string quote) =>
        new() { Id = id, Score = score, Explanation = "Explanation", Quotes = [quote] };

    private sealed class StubRunner(params RubricResponse[] responses) : IStructuredPromptRunner
    {
        public List<string> Prompts { get; } = [];
        private string _lastInput = "";

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = responses[Prompts.Count];
            Prompts.Add(prompt);
            _lastInput = JsonSerializer.Serialize(input);
            return Task.FromResult(new PromptOutput<T>((T)(object)response, false));
        }

        public string[] LastCriterionIds()
        {
            using var json = JsonDocument.Parse(_lastInput);
            return json.RootElement.GetProperty("Criteria").EnumerateArray()
                .Select(c => c.GetProperty("Id").GetString()!).ToArray();
        }
    }
}
