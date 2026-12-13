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

public sealed class AtomicResponseResilienceTests
{
    [Fact]
    public async Task Redundant_zeroes_and_duplicate_references_are_normalized_before_scoring()
    {
        var rubric = Rubric(Item("a", 10));
        var row = Row("a", "Supported", "E00001", "E0001", "E00001");
        var runner = new StubRunner(row);
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default)
            .CollectAsync("Question.", "Observed proof.", rubric);

        Assert.Equal("E0001", Assert.Single(Assert.Single(batch.Judgments).EvidenceIds));
        Assert.Equal(10, new AtomicRubricScorer().Score(rubric, batch).CandidateScore, 8);
        Assert.Equal(new[] { "E00001", "E0001", "E00001" }, row.EvidenceIds);
        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData("E00002")]
    [InlineData("E00000")]
    [InlineData("E01")]
    [InlineData("e00001")]
    [InlineData("E+0001")]
    public async Task Unknown_or_nonalias_reference_remains_invalid(string reference)
    {
        var rubric = Rubric(Item("a", 10));
        var runner = new StubRunner(Row("a", "Supported", reference));
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default)
            .CollectAsync("Question.", "Observed proof.", rubric);

        Assert.Equal(reference, Assert.Single(Assert.Single(batch.Judgments).EvidenceIds));
        Assert.Throws<InvalidDataException>(() => new AtomicRubricScorer().Score(rubric, batch));
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Distinct_proof_reference_is_normalized_without_changing_proof_text()
    {
        var rubric = Rubric(new AtomicRubricItem("a", 10, "Distinct event", "Documented proof", DistinctEvidenceGroup: "events"));
        var runner = new StubRunner(new AtomicRubricRow
        {
            Id = "a", State = "Supported", EvidenceIds = ["E00001"], Explanation = "Observed event.",
            DistinctProof = new DistinctEvidenceProof("E00001", "Observed event.")
        });
        var batch = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default)
            .CollectAsync("Question.", "Observed event.", rubric);

        var proof = Assert.Single(batch.Judgments).DistinctProof!;
        Assert.Equal("E0001", proof.EvidenceId);
        Assert.Equal("Observed event.", proof.Text);
        Assert.Equal(10, new AtomicRubricScorer().Score(rubric, batch).CandidateScore, 8);
    }

    [Fact]
    public async Task Surplus_known_context_row_cannot_change_an_unselected_judgment()
    {
        var rubric = Rubric(Item("a", 10, critical: true), Item("b", 5), Item("c", 5));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Contradicted),
            Judgment("b", AtomicEvidenceState.Supported), Judgment("c", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Row("a", "Contradicted", "E0001"),
            Row("b", "Supported", "E00001", "E0001"), Row("c", "Contradicted", "E0001"));

        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: 2);

        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(new[] { "a", "b" }, result.Selections.Select(s => s.ItemId));
        Assert.Equal(new[] { "a", "b" }, result.VerifierJudgments.Select(j => j.ItemId));
        Assert.Equal(AtomicEvidenceState.Supported, result.FinalBatch.Judgments.Single(j => j.ItemId == "c").State);
        Assert.Equal(10, result.FinalScore.CandidateScore, 8);
        Assert.Empty(result.DisputedItemIds);
        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    public async Task Missing_selected_duplicate_or_unknown_rows_still_fail_verification(string defect)
    {
        var rubric = Rubric(Item("a", 10, critical: true), Item("b", 5), Item("c", 5));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Contradicted),
            Judgment("b", AtomicEvidenceState.Supported), Judgment("c", AtomicEvidenceState.Supported));
        var a = Row("a", "Contradicted", "E0001");
        var b = Row("b", "Supported", "E0001");
        var c = Row("c", "Supported", "E0001");
        AtomicRubricRow[] rows = defect switch
        {
            "unknown" => [a, b, Row("unknown", "Supported", "E0001")],
            "duplicate" => [a, b, c, c],
            _ => [a, c]
        };
        var runner = new StubRunner(rows);

        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: 2);

        Assert.Equal(AtomicVerificationStatus.Failed, result.Status);
        Assert.Equal(5, result.FinalScore.CandidateScore, 8);
        Assert.Equal(15, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Normalization_cannot_resolve_evidence_outside_compact_context()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported)) with
        {
            Fragments = Enumerable.Range(1, 6).Select(i => new EvidenceFragment($"E{i:0000}", $"Proof {i}.", i * 20)).ToArray()
        };
        var runner = new StubRunner(Row("a", "Supported", "E00006"));

        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, compactContext: true);

        Assert.Equal("compact", result.VerificationContextMode);
        Assert.Equal(AtomicVerificationStatus.Failed, result.Status);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public void Ordinary_selection_covers_distinct_criteria_before_repeating_a_criterion()
    {
        var rubric = new AtomicRubric("a", "v1", 100,
        [
            new AtomicRubricCriterion("first", 70, 7, [Item("a", 30), Item("b", 25), Item("c", 15)]),
            new AtomicRubricCriterion("second", 20, 2, [Item("d", 20)]),
            new AtomicRubricCriterion("third", 10, 1, [Item("e", 10)])
        ]);
        var batch = Batch(rubric, new[] { "a", "b", "c", "d", "e" }
            .Select(id => Judgment(id, AtomicEvidenceState.Supported)).ToArray());
        var risk = new CreditRiskEstimator().Assess(new AtomicRubricScorer().Score(rubric, batch), false);
        var selected = new AdaptiveVerificationPolicy().Select(risk, 3, rubric);

        Assert.Equal(new[] { "a", "d", "e" }, selected.Select(s => s.ItemId));
        Assert.Equal("supported_audit", selected[^1].Reason);
    }

    private static AtomicEvidenceVerifier Verifier(StubRunner runner) => new(runner,
        new AtomicRubricScorer(), new CreditRiskEstimator(), new AdaptiveVerificationPolicy(),
        NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);

    private static AtomicRubricItem Item(string id, double points, bool critical = false) =>
        new(id, points, $"Requirement {id}", "Observed proof", critical);

    private static AtomicRubric Rubric(params AtomicRubricItem[] items) => new("a", "v1", items.Sum(i => i.Points),
        [new AtomicRubricCriterion("c", items.Sum(i => i.Points), 1, items)]);

    private static AtomicEvidenceBatch Batch(AtomicRubric rubric, params AtomicEvidence[] judgments) =>
        new(rubric.Sha256, EvidenceFragmentCatalog.Create("Observed proof."), judgments);

    private static AtomicEvidence Judgment(string id, AtomicEvidenceState state) =>
        new(id, state, ["E0001"], "Observed proof.");

    private static AtomicRubricRow Row(string id, string state, params string[] evidenceIds) => new()
    {
        Id = id, State = state, EvidenceIds = evidenceIds.ToList(), Explanation = "Observed proof."
    };

    private sealed class StubRunner(params AtomicRubricRow[] rows) : IStructuredPromptRunner
    {
        public int Calls { get; private set; }

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new PromptOutput<T>((T)(object)new AtomicRubricResponse { Items = rows.ToList() }, false));
        }
    }
}
