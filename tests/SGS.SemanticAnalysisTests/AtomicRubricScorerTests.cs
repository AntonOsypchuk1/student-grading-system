using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Scoring;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicRubricScorerTests
{
    private readonly AtomicRubricScorer _scorer = new();

    [Fact]
    public void One_documented_reset_does_not_award_credit_for_four_routers()
    {
        var rubric = ResetRubric();
        var result = _scorer.Score(rubric,
            [Supported("reset-1", "E0001"), Missing("reset-2"), Missing("reset-3"), Missing("reset-4")],
            ["E0001"]);

        Assert.Equal(2.5, result.CandidateScore, 8);
        Assert.Equal(7.5, result.UnresolvedCredit, 8);
        Assert.Equal(10, result.ConditionalUpperScore, 8);
        Assert.True(result.RequiresReview);
        Assert.Equal(rubric.Sha256, result.RubricSha256);
        Assert.Equal(2.5, Assert.Single(result.Criteria).ConfirmedPoints, 8);
    }

    [Fact]
    public void Contradiction_is_not_unresolved_credit()
    {
        var rubric = new AtomicRubric("firewall", "1", 35,
            [new("rules", 35, 1,
                [Item("input", 10), Item("addresses", 5), Item("forward-state", 10), Item("rule-order", 10)])]);
        var result = _scorer.Score(rubric,
            [Supported("input", "E1"), Supported("addresses", "E2"), Supported("forward-state", "E3"),
                new("rule-order", AtomicEvidenceState.Contradicted, ["E4"], "Unconditional accept precedes drop.")],
            ["E1", "E2", "E3", "E4"]);

        Assert.Equal(25, result.CandidateScore, 8);
        Assert.Equal(0, result.UnresolvedCredit);
        Assert.Equal(25, result.ConditionalUpperScore, 8);
        Assert.Equal(AtomicEvidenceState.Contradicted, result.Criteria[0].Items[3].State);
        Assert.True(result.RequiresReview);
    }

    [Fact]
    public void Criteria_use_relative_weights_not_raw_point_totals()
    {
        var rubric = new AtomicRubric("weighted", "1", 100,
            [new("a", 10, 3, [Item("a1", 5), Item("a2", 5)]),
             new("b", 20, 1, [Item("b1", 20)])]);
        var result = _scorer.Score(rubric,
            [Supported("b1", "E2"), Missing("a2"), Supported("a1", "E1")], ["E1", "E2"]);

        Assert.Equal(62.5, result.CandidateScore, 8);
        Assert.Equal(37.5, result.UnresolvedCredit, 8);
        Assert.Equal(100, result.ConditionalUpperScore, 8);
        Assert.Equal(5, result.Criteria[0].ConfirmedPoints);
        Assert.Equal(37.5, result.Criteria[0].Items[0].EffectiveCredit, 8);
        Assert.Equal(25, result.Criteria[1].Items[0].EffectiveCredit, 8);
    }

    [Fact]
    public void Reused_fragment_in_distinct_group_is_unresolved_without_arbitrary_tie_breaking()
    {
        var rubric = ResetRubric();
        var result = _scorer.Score(rubric,
            [Supported("reset-3", "E2"), Missing("reset-4"), Supported("reset-2", "E1"), Supported("reset-1", "E1")],
            ["E1", "E2"]);

        Assert.Equal(2.5, result.CandidateScore, 8);
        Assert.Equal(7.5, result.UnresolvedCredit, 8);
        Assert.All(result.Criteria[0].Items.Take(2), item =>
        {
            Assert.Equal(AtomicEvidenceState.Supported, item.Judgment.State);
            Assert.Equal(AtomicEvidenceState.InsufficientEvidence, item.State);
            Assert.Equal("shared_distinct_evidence", item.Issue);
        });
    }

    [Fact]
    public void Same_fragment_can_support_related_requirements_without_a_distinct_group()
    {
        var rubric = new AtomicRubric("related", "1", 10,
            [new("setup", 10, 1, [Item("configuration", 5), Item("test", 5)])]);
        var result = _scorer.Score(rubric,
            [Supported("configuration", "E1"), Supported("test", "E1")], ["E1"]);

        Assert.Equal(10, result.CandidateScore, 8);
        Assert.Equal(0, result.UnresolvedCredit);
        Assert.True(result.RequiresReview);
    }

    [Fact]
    public void Entirely_insufficient_evidence_returns_unresolved_credit_not_a_final_zero()
    {
        var rubric = ResetRubric();
        var result = _scorer.Score(rubric, rubric.Criteria[0].Items.Select(i => Missing(i.Id)).ToArray(), []);
        Assert.Equal(0, result.CandidateScore);
        Assert.Equal(10, result.UnresolvedCredit, 8);
        Assert.Equal(10, result.ConditionalUpperScore, 8);
        Assert.True(result.RequiresReview);
    }

    [Fact]
    public void Adding_proof_only_changes_affected_credit()
    {
        var rubric = ResetRubric();
        var before = _scorer.Score(rubric,
            [Supported("reset-1", "E1"), Missing("reset-2"), Missing("reset-3"), Missing("reset-4")], ["E1"]);
        var after = _scorer.Score(rubric,
            [Supported("reset-1", "E1"), Supported("reset-2", "E2"), Missing("reset-3"), Missing("reset-4")], ["E1", "E2"]);
        Assert.Equal(2.5, after.CandidateScore - before.CandidateScore, 8);
        Assert.Equal(2.5, before.UnresolvedCredit - after.UnresolvedCredit, 8);
        Assert.Equal(before.Criteria[0].Items[0].State, after.Criteria[0].Items[0].State);
        Assert.Equal(before.Criteria[0].Items[2].State, after.Criteria[0].Items[2].State);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("unknown-item")]
    [InlineData("unknown-fragment")]
    [InlineData("duplicate-fragment")]
    [InlineData("supported-without-evidence")]
    [InlineData("contradicted-without-evidence")]
    [InlineData("unspecified")]
    [InlineData("invalid-state")]
    [InlineData("empty-explanation")]
    public void Invalid_judgment_contract_is_rejected(string failure)
    {
        var rubric = new AtomicRubric("single", "1", 10, [new("criterion", 10, 1, [Item("a", 10)])]);
        var valid = Supported("a", "E1");
        AtomicEvidence[] judgments = failure switch
        {
            "missing" => [],
            "duplicate" => [valid, valid],
            "unknown-item" => [valid with { ItemId = "unknown" }],
            "unknown-fragment" => [Supported("a", "E2")],
            "duplicate-fragment" => [valid with { EvidenceIds = ["E1", "E1"] }],
            "supported-without-evidence" => [valid with { EvidenceIds = [] }],
            "contradicted-without-evidence" => [valid with { EvidenceIds = [], State = AtomicEvidenceState.Contradicted }],
            "unspecified" => [valid with { State = AtomicEvidenceState.Unspecified }],
            "invalid-state" => [valid with { State = (AtomicEvidenceState)999 }],
            "empty-explanation" => [valid with { Explanation = " " }],
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        Assert.Throws<InvalidDataException>(() => _scorer.Score(rubric, judgments, ["E1"]));
    }

    private static AtomicRubric ResetRubric() => new("lab3", "1", 10,
        [new("reset", 10, 1, Enumerable.Range(1, 4).Select(i =>
            new AtomicRubricItem($"reset-{i}", 2.5, $"Document distinct router reset {i}.",
                "One distinct, confirmed reset per scoring slot.", DistinctEvidenceGroup: "router-resets")).ToArray())]);

    private static AtomicRubricItem Item(string id, double points) => new(id, points, $"Requirement {id}", "Explicit evidence required.");
    private static AtomicEvidence Supported(string id, string evidenceId) => new(id, AtomicEvidenceState.Supported, [evidenceId], "Fixture support.");
    private static AtomicEvidence Missing(string id) => new(id, AtomicEvidenceState.InsufficientEvidence, [], "Fixture missing evidence.");
}
