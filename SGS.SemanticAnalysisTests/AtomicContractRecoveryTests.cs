using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicContractRecoveryTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Missing_references_are_allowed_only_for_insufficient_evidence()
    {
        var rubric = Rubric(new AtomicRubricItem("a", 10, "Requirement", "Proof"));
        var response = Read("""{"items":[{"id":"a","state":"InsufficientEvidence","explanation":"Not demonstrated."}]}""");
        var batch = await new AtomicEvidenceProvider(new StubRunner(response), TestEvaluationSettings.Default)
            .CollectAsync("Question.", "First event.", rubric);

        Assert.Empty(Assert.Single(batch.Judgments).EvidenceIds);
        Assert.Equal(10, new AtomicRubricScorer().Score(rubric, batch).UnresolvedCredit, 8);
    }

    [Theory]
    [InlineData("Supported")]
    [InlineData("Contradicted")]
    public async Task Missing_positive_or_negative_references_are_still_rejected(string state)
    {
        var rubric = Rubric(new AtomicRubricItem("a", 10, "Requirement", "Proof"));
        var response = Read("""{"items":[{"id":"a","state":"STATE","explanation":"Claim."}]}""".Replace("STATE", state, StringComparison.Ordinal));
        var provider = new AtomicEvidenceProvider(new StubRunner(response), TestEvaluationSettings.Default);

        await Assert.ThrowsAsync<InvalidDataException>(() => provider.CollectAsync("Question.", "First event.", rubric));
    }

    [Fact]
    public void Single_proof_array_is_normalized_without_rewriting_text()
    {
        var response = Read("""{"items":[{"id":"a","state":"Supported","evidenceIds":["E0001"],"explanation":"Claim.","distinctProof":[{"evidenceId":"E0001","text":"First event."}]}]}""");
        var proof = Assert.Single(response.Items).DistinctProof;

        Assert.Equal(new DistinctEvidenceProof("E0001", "First event."), proof);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{},{}]")]
    [InlineData("[null]")]
    [InlineData("\"proof\"")]
    public void Ambiguous_or_non_object_proofs_are_rejected(string proof)
    {
        string json = """{"items":[{"id":"a","state":"Supported","evidenceIds":["E0001"],"explanation":"Claim.","distinctProof":PROOF}]}"""
            .Replace("PROOF", proof, StringComparison.Ordinal);

        Assert.Throws<JsonException>(() => Read(json));
    }

    [Fact]
    public void Translated_or_ambiguous_quote_defers_credit_without_discarding_unrelated_judgments()
    {
        var rubric = Rubric(new AtomicRubricItem("a", 5, "Event", "Proof", DistinctEvidenceGroup: "events"),
            new AtomicRubricItem("b", 5, "Other", "Proof"));
        var batch = Batch(rubric, Supported("a", "Translated quote."), Supported("b"));
        var scorer = new AtomicRubricScorer();

        Assert.Throws<InvalidDataException>(() => scorer.Score(rubric, batch));
        var result = scorer.Score(rubric, batch, deferInvalidDistinctProofs: true);

        Assert.Equal(5, result.CandidateScore, 8);
        Assert.Equal(5, result.UnresolvedCredit, 8);
        var item = result.Criteria[0].Items[0];
        Assert.Equal(AtomicRubricScorer.InvalidDistinctProofIssue, item.Issue);
        Assert.Equal(AtomicEvidenceState.InsufficientEvidence, item.State);
        Assert.Equal("Translated quote.", item.Judgment.DistinctProof!.Text);
        Assert.Equal(1, new CreditRiskEstimator().Assess(result, false).Items.Single(i => i.ItemId == "a").Uncertainty, 8);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 10)]
    public async Task Only_a_complete_group_recheck_can_repair_an_invalid_exact_quote(int budget, double expected)
    {
        var rubric = Rubric(new AtomicRubricItem("a", 5, "First", "Proof", DistinctEvidenceGroup: "events"),
            new AtomicRubricItem("b", 5, "Second", "Proof", DistinctEvidenceGroup: "events"));
        var batch = Batch(rubric, Supported("a", "Translated quote."), Supported("b", "Second event."));
        var rows = new List<AtomicRubricRow> { Row("a", "First event.") };
        if (budget == 2)
        {
            rows.Add(Row("b", "Second event."));
        }

        var runner = new StubRunner(new AtomicRubricResponse { Items = rows });
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: budget, compactContext: true);

        Assert.Equal(0, result.InitialScore.CandidateScore, 8);
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(expected, result.FinalScore.CandidateScore, 8);
        Assert.Equal("full", result.VerificationContextMode);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Verifier_invalid_quote_is_not_treated_as_agreement()
    {
        var rubric = Rubric(new AtomicRubricItem("a", 10, "First", "Proof", DistinctEvidenceGroup: "events"));
        var batch = Batch(rubric, Supported("a", "First event."));
        var runner = new StubRunner(new AtomicRubricResponse { Items = [Row("a", "Translated quote.")] });
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false);

        Assert.Equal(AtomicVerificationStatus.Failed, result.Status);
        Assert.Empty(result.AgreedItemIds);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
    }

    private static AtomicRubricResponse Read(string json) => JsonSerializer.Deserialize<AtomicRubricResponse>(json, JsonOptions)!;

    private static AtomicRubric Rubric(params AtomicRubricItem[] items) => new("a", "v1", items.Sum(i => i.Points),
        [new AtomicRubricCriterion("c", items.Sum(i => i.Points), 1, items)]);

    private static AtomicEvidenceBatch Batch(AtomicRubric rubric, params AtomicEvidence[] judgments) =>
        new(rubric.Sha256, EvidenceFragmentCatalog.Create("First event. Second event."), judgments);

    private static AtomicEvidence Supported(string id, string? quote = null) =>
        new(id, AtomicEvidenceState.Supported, ["E0001"], "Observed event.")
        {
            DistinctProof = quote is null ? null : new DistinctEvidenceProof("E0001", quote)
        };

    private static AtomicRubricRow Row(string id, string quote) => new()
    {
        Id = id, State = "Supported", EvidenceIds = ["E0001"], Explanation = "Observed event.",
        DistinctProof = new DistinctEvidenceProof("E0001", quote)
    };

    private static AtomicEvidenceVerifier Verifier(StubRunner runner) => new(runner,
        new AtomicRubricScorer(), new CreditRiskEstimator(), new AdaptiveVerificationPolicy(),
        NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);

    private sealed class StubRunner(AtomicRubricResponse response) : IStructuredPromptRunner
    {
        public int Calls { get; private set; }

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new PromptOutput<T>((T)(object)response, false));
        }
    }
}
