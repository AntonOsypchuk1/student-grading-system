using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Evaluation.Verification.Checks;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicV2Tests
{
    private readonly AtomicRubricScorer _scorer = new();
    private readonly CreditRiskEstimator _risk = new();
    private readonly AdaptiveVerificationPolicy _policy = new();

    [Fact]
    public void Shared_context_can_support_distinct_nonoverlapping_exact_proofs()
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "Router A reset. Router B reset.",
            Supported("slot-1", "Router A reset."), Supported("slot-2", "Router B reset."));
        var result = _scorer.Score(rubric, batch);
        Assert.Equal(10, result.CandidateScore, 8);
        Assert.Equal(0, result.UnresolvedCredit, 8);
        Assert.True(result.RequiresReview);
    }

    [Theory]
    [InlineData("Router A reset.", "Router A reset.")]
    [InlineData("Router A reset.", "A reset.")]
    public void Same_or_overlapping_spans_do_not_create_distinct_credit(string first, string second)
    {
        var rubric = GroupRubric(2);
        var result = _scorer.Score(rubric, Batch(rubric, "Router A reset. Router B reset.",
            Supported("slot-1", first), Supported("slot-2", second)));
        Assert.Equal(0, result.CandidateScore, 8);
        Assert.Equal(10, result.UnresolvedCredit, 8);
        Assert.All(result.Criteria.Single().Items, i => Assert.Equal("shared_distinct_evidence", i.Issue));
    }

    [Theory]
    [InlineData("invented")]
    [InlineData("reset")]
    public void Fabricated_or_nonunique_substring_is_rejected(string proof)
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "Router A reset. Router B reset.", Supported("slot-1", proof), Supported("slot-2"));
        Assert.Throws<InvalidDataException>(() => _scorer.Score(rubric, batch));
    }

    [Fact]
    public void Duplicate_text_in_separate_fragments_is_not_distinct_proof()
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "Router A reset.\n\nRouter A reset.", Supported("slot-1", "Router A reset."),
            new AtomicEvidence("slot-2", AtomicEvidenceState.Supported, ["E0002"], "Same observation.")
            { DistinctProof = new("E0002", "Router A reset.") });
        Assert.Equal(0, _scorer.Score(rubric, batch).CandidateScore, 8);
    }

    [Fact]
    public async Task Whole_group_recheck_can_restore_valid_credit_without_regrading_document()
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "Router A reset. Router B reset.", Supported("slot-1"), Supported("slot-2"));
        var runner = new StubRunner(Row("slot-1", "Supported", "Router A reset."), Row("slot-2", "Supported", "Router B reset."));
        var result = await Verifier(runner).VerifyAsync("Check resets.", rubric, batch, true);
        Assert.Equal(0, result.InitialScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.CandidateScore, 8);
        Assert.Equal(0, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(1, runner.Calls);
        Assert.All(result.Selections, s => Assert.Equal("distinct_group_repair", s.Reason));
        Assert.Same(batch, result.InitialBatch);
        Assert.NotNull(result.FinalBatch.Judgments[0].DistinctProof);
    }

    [Fact]
    public async Task Four_anonymous_slots_with_one_proof_can_retain_only_one_slot_after_full_recheck()
    {
        var rubric = GroupRubric(4);
        var batch = Batch(rubric, "One reset dialog.", Enumerable.Range(1, 4).Select(i => Supported($"slot-{i}")).ToArray());
        var runner = new StubRunner(Row("slot-1", "Supported", "One reset dialog."), Row("slot-2", "InsufficientEvidence"),
            Row("slot-3", "InsufficientEvidence"), Row("slot-4", "InsufficientEvidence"));
        var result = await Verifier(runner).VerifyAsync("Check distinct resets.", rubric, batch, true);
        Assert.Equal(4, result.Selections.Count);
        Assert.Equal(2.5, result.FinalScore.CandidateScore, 8);
        Assert.Equal(7.5, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(3, result.DisputedItemIds.Count);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Repeated_duplicate_proofs_still_do_not_restore_credit()
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "One reset dialog.", Supported("slot-1"), Supported("slot-2"));
        var runner = new StubRunner(Row("slot-1", "Supported", "One reset dialog."), Row("slot-2", "Supported", "One reset dialog."));
        var result = await Verifier(runner).VerifyAsync("Check distinct resets.", rubric, batch, true);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
    }

    [Fact]
    public async Task A_partial_group_recheck_cannot_restore_other_slots()
    {
        var rubric = GroupRubric(2);
        var batch = Batch(rubric, "Router A reset. Router B reset.", Supported("slot-1"), Supported("slot-2"));
        var runner = new StubRunner(Row("slot-1", "Supported", "Router A reset."));
        var result = await Verifier(runner).VerifyAsync("Check resets.", rubric, batch, true, maxUnits: 1);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
    }

    [Theory]
    [InlineData("add chain=forward action=accept comment=\"Allow forwarding\"\n\nadd chain=forward action=drop comment=\"Drop everything else\"", true)]
    [InlineData("add chain=forward action=accept protocol=icmp\n\nadd chain=forward action=drop", false)]
    [InlineData("add chain=forward action=accept disabled=yes\n\nadd chain=forward action=drop", false)]
    [InlineData("add chain=forward action=accept place-before=5\n\nadd chain=forward action=drop", false)]
    [InlineData("add chain=forward action=drop\n\nadd chain=forward action=accept", false)]
    [InlineData("add chain=input action=accept\n\nadd chain=forward action=drop", false)]
    [InlineData("A comment says add chain=forward action=accept\n\nadd chain=forward action=drop", false)]
    public void Ordered_check_only_flags_the_explicit_supported_command_subset(string text, bool expected)
    {
        string? issue = RouterOsForwardOrderCheck.FindConflict(EvidenceFragmentCatalog.Create(text));
        Assert.Equal(expected, issue is not null);
    }

    [Fact]
    public async Task Deterministic_gate_is_E2_only_and_does_not_need_a_model_call_when_all_units_are_flagged()
    {
        var rubric = new AtomicRubric("a", "v2", 10, [new("firewall", 10, 1,
            [new("order", 10, "Effective order", "Check rule predicates", DeterministicCheck: "routeros-forward-shadowing-v1")])]);
        var batch = Batch(rubric, "add chain=forward action=accept\n\nadd chain=forward action=drop", Supported("order"));
        var runner = new StubRunner();
        var result = await Verifier(runner).VerifyAsync("Check order.", rubric, batch, true);
        Assert.Equal(10, result.InitialScore.CandidateScore, 8);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(0, runner.Calls);
        Assert.Equal(AtomicVerificationStatus.Skipped, result.Status);
        var item = result.FinalScore.Criteria.Single().Items.Single();
        Assert.Equal(AtomicEvidenceState.Supported, item.Judgment.State);
        Assert.Equal(AtomicEvidenceState.InsufficientEvidence, item.State);
        Assert.Equal("potential_forward_rule_shadowing:E0001:E0002", item.Issue);
    }

    [Fact]
    public void Opt_in_check_is_not_applied_to_unrelated_rubrics()
    {
        var rubric = new AtomicRubric("a", "v2", 10, [new("c", 10, 1, [new("a", 10, "Other task", "Proof")])]);
        var batch = Batch(rubric, "add chain=forward action=accept\n\nadd chain=forward action=drop", Supported("a"));
        Assert.Equal(10, _scorer.Score(rubric, batch, applyDeterministicChecks: true).CandidateScore, 8);
    }

    [Fact]
    public void Agreement_changes_semantic_uncertainty_but_not_the_extraction_component()
    {
        var rubric = GroupRubric(1);
        var score = _scorer.Score(rubric, Batch(rubric, "Proof.", Supported("slot-1")));
        var before = _risk.Assess(score, true);
        var after = _risk.Assess(score, true, new HashSet<string> { "slot-1" });
        Assert.Equal(0.4375, before.Indicator, 8);
        Assert.Equal(0.34375, after.Indicator, 8);
        Assert.Equal(0.25, before.Items.Single().ExtractionUncertainty, 8);
        Assert.Equal(0.25, after.Items.Single().ExtractionUncertainty, 8);
        Assert.True(after.RequiresReview);
    }

    [Fact]
    public async Task Verifier_retains_relevant_criterion_context_and_all_fragments_but_not_unrelated_rubric_text()
    {
        var rubric = new AtomicRubric("a", "v2", 100, [new("first", 10, 9,
            [new("high", 10, "High requirement", "Proof")]), new("second", 10, 1,
            [new("low", 10, "Unrelated requirement", "Proof")])]);
        var runner = new StubRunner(Row("high", "Supported"));
        var batch = Batch(rubric, "One observation.\n\nA potential counterexample.", Supported("high"), Supported("low"));
        await Verifier(runner).VerifyAsync("Check.", rubric, batch, false, maxUnits: 1);
        Assert.Equal("first", runner.Input.GetProperty("criteria")[0].GetProperty("id").GetString());
        Assert.Equal(1, runner.Input.GetProperty("criteria").GetArrayLength());
        Assert.Equal("A potential counterexample.", runner.Input.GetProperty("evidenceFragments").GetProperty("E0002").GetString());
    }

    private AtomicEvidenceVerifier Verifier(StubRunner runner) =>
        new(runner, _scorer, _risk, _policy, NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);
    private static AtomicRubric GroupRubric(int count) => new("a", "v2", 10, [new("reset", 10, 1,
        Enumerable.Range(1, count).Select(i => new AtomicRubricItem($"slot-{i}", 10d / count,
            "One distinct reset", "Distinct observed occurrence", DistinctEvidenceGroup: "resets")).ToArray())]);
    private static AtomicEvidenceBatch Batch(AtomicRubric rubric, string text, params AtomicEvidence[] judgments) =>
        new(rubric.Sha256, EvidenceFragmentCatalog.Create(text), judgments);
    private static AtomicEvidence Supported(string id, string? proof = null) =>
        new(id, AtomicEvidenceState.Supported, ["E0001"], "Fixture observation.")
        { DistinctProof = proof is null ? null : new("E0001", proof) };
    private static AtomicRubricRow Row(string id, string state, string? proof = null) => new()
    {
        Id = id, State = state, EvidenceIds = state == "InsufficientEvidence" ? [] : ["E0001"],
        Explanation = "Independent fixture observation.", DistinctProof = proof is null ? null : new("E0001", proof)
    };
    private sealed class StubRunner(params AtomicRubricRow[] rows) : IStructuredPromptRunner
    {
        public int Calls { get; private set; }
        public JsonElement Input { get; private set; }
        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken token)
        {
            Calls++;
            Input = JsonSerializer.SerializeToElement(input, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return Task.FromResult(new PromptOutput<T>((T)(object)new AtomicRubricResponse { Items = rows.ToList() }, false));
        }
    }
}
