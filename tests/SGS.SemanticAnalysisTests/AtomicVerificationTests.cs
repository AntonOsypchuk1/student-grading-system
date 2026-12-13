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

public sealed class AtomicVerificationTests
{
    private readonly AtomicRubricScorer _scorer = new();
    private readonly CreditRiskEstimator _risk = new();
    private readonly AdaptiveVerificationPolicy _policy = new();

    [Fact]
    public void Risk_uses_effective_credit_not_raw_points_and_retains_extraction_uncertainty()
    {
        var rubric = new AtomicRubric("a", "v1", 100,
            [new AtomicRubricCriterion("c1", 10, 3, [Item("a", 4), Item("b", 6)]),
             new AtomicRubricCriterion("c2", 20, 1, [Item("c", 20)])]);
        var score = _scorer.Score(rubric, Batch(rubric,
            Judgment("a", AtomicEvidenceState.Supported), Judgment("b", AtomicEvidenceState.Contradicted),
            Judgment("c", AtomicEvidenceState.InsufficientEvidence)));

        var agreed = new HashSet<string>(StringComparer.Ordinal) { "b" };
        var initial = _risk.Assess(score, false);
        Assert.Equal(30, initial.Items.Single(i => i.ItemId == "a").EffectiveCredit, 8);
        Assert.Equal(0.775, initial.Indicator, 8);
        Assert.Equal(0.38125, _risk.Assess(score, false, agreed).Indicator, 8);
        Assert.Equal(0.83125, _risk.Assess(score, true).Indicator, 8);
        Assert.Equal(0.5359375, _risk.Assess(score, true, agreed).Indicator, 8);
        Assert.True(initial.RequiresReview);
    }

    [Fact]
    public void Policy_prioritizes_critical_conflicts_then_credit_and_reserves_supported_audit()
    {
        var rubric = Rubric(Item("critical", 2, critical: true), Item("large", 25), Item("contradicted", 20),
            Item("other", 18), Item("supported", 30), Item("small", 5));
        var score = _scorer.Score(rubric, Batch(rubric,
            Judgment("critical", AtomicEvidenceState.InsufficientEvidence), Judgment("large", AtomicEvidenceState.InsufficientEvidence),
            Judgment("contradicted", AtomicEvidenceState.Contradicted), Judgment("other", AtomicEvidenceState.InsufficientEvidence),
            Judgment("supported", AtomicEvidenceState.Supported), Judgment("small", AtomicEvidenceState.Supported)));

        var selected = _policy.Select(_risk.Assess(score, false));
        Assert.Equal(new[] { "critical", "large", "contradicted", "supported" }, selected.Select(s => s.ItemId));
        Assert.Equal("critical_conflict", selected[0].Reason);
        Assert.Equal("supported_audit", selected[3].Reason);
    }

    [Fact]
    public void Critical_conflicts_can_exhaust_budget_and_ties_are_stable()
    {
        var rubric = Rubric(Item("d", 10, true), Item("c", 10, true), Item("b", 10, true), Item("a", 10, true),
            Item("supported", 60));
        var score = _scorer.Score(rubric, Batch(rubric,
            Judgment("d", AtomicEvidenceState.InsufficientEvidence), Judgment("c", AtomicEvidenceState.InsufficientEvidence),
            Judgment("b", AtomicEvidenceState.InsufficientEvidence), Judgment("a", AtomicEvidenceState.InsufficientEvidence),
            Judgment("supported", AtomicEvidenceState.Supported)));
        var risk = _risk.Assess(score, false);
        Assert.Equal(new[] { "a", "b", "c", "d" }, _policy.Select(risk).Select(x => x.ItemId));
        Assert.Empty(_policy.Select(risk, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.Select(risk, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => _policy.Select(risk, -1));
    }

    [Fact]
    public async Task Verification_reuses_initial_batch_blindly_and_disagreement_withholds_only_affected_credit()
    {
        var rubric = Rubric(Item("a", 20), Item("b", 20, true), Item("c", 20), Item("d", 20), Item("e", 20));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported),
            Judgment("b", AtomicEvidenceState.Contradicted), Judgment("c", AtomicEvidenceState.Supported),
            Judgment("d", AtomicEvidenceState.Supported), Judgment("e", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response(Row("b", "Contradicted", "E0001"), Row("a", "Contradicted", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Trusted question.", rubric, batch, false, maxUnits: 2);

        Assert.Same(batch, result.InitialBatch);
        Assert.Equal(1, runner.Calls);
        Assert.Equal("VerifyAtomicRubric", runner.Prompt);
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(1, result.VerificationInvocations);
        Assert.Equal(new[] { "b", "a" }, result.Selections.Select(x => x.ItemId));
        Assert.Equal(2, result.MaxVerificationUnits);
        Assert.Equal(new[] { "c", "d", "e" }, result.UnselectedItemIds);
        Assert.True(result.BudgetExhausted);
        Assert.Equal(new[] { "b" }, result.AgreedItemIds);
        Assert.Equal(new[] { "a" }, result.DisputedItemIds);
        Assert.Equal(80, result.InitialScore.CandidateScore, 8);
        Assert.Equal(60, result.FinalScore.CandidateScore, 8);
        Assert.Equal(20, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(80, result.FinalScore.ConditionalUpperScore, 8);
        Assert.True(result.FinalRisk.RequiresReview);
        Assert.Equal(AtomicEvidenceState.Supported, batch.Judgments[0].State);
        Assert.All(result.FinalBatch.Judgments.Where(j => j.ItemId is "c" or "d" or "e"),
            j => Assert.Equal(AtomicEvidenceState.Supported, j.State));
        Assert.Equal(new[] { "b", "a" }, runner.Input.GetProperty("selectedItemIds").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(5, runner.Input.GetProperty("criteria")[0].GetProperty("items").GetArrayLength());
        Assert.Equal("Original proof.", runner.Input.GetProperty("evidenceFragments").GetProperty("E0001").GetString());
        Assert.DoesNotContain("FIRST_PASS_PRIVATE_EXPLANATION", runner.Input.GetRawText());
        Assert.False(runner.Input.TryGetProperty("reference", out _));
        Assert.False(runner.Input.GetProperty("criteria")[0].GetProperty("items")[0].TryGetProperty("points", out _));
    }

    [Fact]
    public async Task Removing_one_conflicting_judgment_cannot_confirm_an_unselected_distinct_slot()
    {
        var rubric = Rubric(Item("a", 5, group: "reset"), Item("b", 5, group: "reset"));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported), Judgment("b", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response(Row("a", "Contradicted", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Reset both.", rubric, batch, false, maxUnits: 1);
        Assert.Equal("a", Assert.Single(result.Selections).ItemId);
        Assert.Equal(0, result.InitialScore.CandidateScore, 8);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
        Assert.All(result.FinalBatch.Judgments, j => Assert.Equal(AtomicEvidenceState.InsufficientEvidence, j.State));
    }

    [Fact]
    public async Task Newly_claimed_support_cannot_upgrade_an_insufficient_initial_judgment()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.InsufficientEvidence));
        var runner = new StubRunner(Response(Row("a", "Supported", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false);
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal("a", Assert.Single(result.DisputedItemIds));
        Assert.False(result.BudgetExhausted);
    }

    [Theory]
    [InlineData("unknown-item")]
    [InlineData("duplicate-item")]
    [InlineData("missing-item")]
    [InlineData("unselected-item")]
    [InlineData("unknown-evidence")]
    [InlineData("invalid-state")]
    [InlineData("empty-explanation")]
    [InlineData("retry")]
    [InlineData("json")]
    [InlineData("timeout")]
    public async Task Failed_verification_preserves_audit_trace_and_never_accepts_selected_credit(string error)
    {
        var rubric = Rubric(Item("a", 10, true), Item("b", 5), Item("c", 5));
        // a has the highest priority, b is the supported audit; c is not selected.
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Contradicted),
            Judgment("b", AtomicEvidenceState.Supported), Judgment("c", AtomicEvidenceState.Supported));
        var validA = Row("a", "Contradicted", "E0001");
        var validB = Row("b", "Supported", "E0001");
        var response = error switch
        {
            "unknown-item" => Response(validA, Row("unknown", "Supported", "E0001")),
            "duplicate-item" => Response(validA, validA),
            "missing-item" => Response(validA),
            "unselected-item" => Response(validA, Row("c", "Supported", "E0001")),
            "unknown-evidence" => Response(validA, Row("b", "Supported", "invented")),
            "invalid-state" => Response(validA, Row("b", "Maybe", "E0001")),
            "empty-explanation" => Response(validA, new AtomicRubricRow
                { Id = "b", State = "Supported", EvidenceIds = ["E0001"], Explanation = "" }),
            _ => Response(validA, validB)
        };
        var runner = new StubRunner(response)
        {
            HadRetry = error == "retry",
            Failure = error switch { "json" => new JsonException(), "timeout" => new OperationCanceledException(), _ => null }
        };
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: 2);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(AtomicVerificationStatus.Failed, result.Status);
        Assert.NotNull(result.FailureReason);
        Assert.Equal(new[] { "a", "b" }, result.DisputedItemIds);
        Assert.Equal(10, result.InitialScore.CandidateScore, 8);
        Assert.Equal(5, result.FinalScore.CandidateScore, 8);
        Assert.Equal(15, result.FinalScore.UnresolvedCredit, 8);
        Assert.Empty(result.AgreedItemIds);
        Assert.True(result.FinalRisk.RequiresReview);
        if (error == "unknown-evidence")
        {
            Assert.Contains(result.VerifierJudgments, j => j.EvidenceIds.Contains("invented"));
        }
        if (error == "empty-explanation")
        {
            Assert.Equal("invalid_evidence", result.FailureReason);
            Assert.Equal(new[] { "a", "b" }, result.VerifierJudgments.Select(j => j.ItemId));
            Assert.Equal("", result.VerifierJudgments.Single(j => j.ItemId == "b").Explanation);
        }
    }

    [Fact]
    public async Task Zero_budget_returns_exact_initial_result_without_call()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response());
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: 0);
        Assert.Equal(AtomicVerificationStatus.Skipped, result.Status);
        Assert.Equal(0, result.VerificationInvocations);
        Assert.True(result.BudgetExhausted);
        Assert.Equal(0, runner.Calls);
        Assert.Same(result.InitialScore, result.FinalScore);
        Assert.Same(batch, result.FinalBatch);
    }

    [Fact]
    public async Task Invalid_initial_batch_or_cancelled_request_never_invokes_verifier()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response());
        var verifier = Verifier(runner);
        await Assert.ThrowsAsync<InvalidDataException>(() => verifier.VerifyAsync("Question.", rubric,
            batch with { RubricSha256 = "wrong" }, false));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => verifier.VerifyAsync("Question.", rubric,
            batch, false, cancellationToken: new CancellationToken(true)));
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Compact_context_keeps_ids_and_does_not_discount_uncertainty_for_agreement()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported)) with
        {
            Fragments = Enumerable.Range(1, 6).Select(i => new EvidenceFragment($"E{i:0000}", $"Evidence {i}.", (i - 1) * 20)).ToArray()
        };
        var runner = new StubRunner(Response(Row("a", "Supported", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, compactContext: true);
        Assert.Equal("compact", result.VerificationContextMode);
        Assert.Equal("VerifyAtomicRubricCompact", runner.Prompt);
        Assert.Equal(new[] { "E0001", "E0002" }, result.VerificationFragmentIds);
        Assert.Equal(2, runner.Input.GetProperty("evidenceFragments").EnumerateObject().Count());
        Assert.DoesNotContain("FIRST_PASS_PRIVATE_EXPLANATION", runner.Input.GetRawText());
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(result.InitialRisk.Indicator, result.FinalRisk.Indicator, 8);
        Assert.Equal(10, result.FinalScore.CandidateScore, 8);
        Assert.Single(result.AgreedItemIds);
        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Compact_context_restores_entire_table_and_caption_for_a_cited_row(bool spansPages)
    {
        var rubric = Rubric(Item("a", 10));
        string table = "[Table 1.1]\n|Column A|Column B|\n" +
            string.Join("\n", Enumerable.Range(1, 5).Select(i => $"|Row {i}|{new string('x', 350)}|"));
        if (spansPages)
        {
            table = table.Replace("\n|Row 3|", "\n\n[PDF page 2]\n\n[Table 2.1 continues 1.1]\n|Row 3|",
                StringComparison.Ordinal);
        }

        string document = StructuredEvidenceFormat.Header + "\n\n[PDF page 1]\n\nCaption\n\n" + table +
            "\n\nAfter table\n\nUnrelated first\n\nUnrelated second\n\nUnrelated third";
        var fragments = EvidenceFragmentCatalog.Create(document);
        var group = fragments.Where(fragment => fragment.GroupStartOffset.HasValue).ToArray();
        string cited = group[^2].Id;
        var judgment = new AtomicEvidence("a", AtomicEvidenceState.Supported, [cited], "Observed row");
        var batch = Batch(rubric, judgment) with { Fragments = fragments };
        var runner = new StubRunner(Response(Row("a", "Supported", cited)));

        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, compactContext: true);

        Assert.Equal("compact", result.VerificationContextMode);
        Assert.All(group, fragment => Assert.Contains(fragment.Id, result.VerificationFragmentIds));
        Assert.Contains(fragments.Single(fragment => fragment.Text == "Caption").Id, result.VerificationFragmentIds);
        Assert.Contains(fragments[0].Id, result.VerificationFragmentIds);
        if (spansPages)
        {
            Assert.Contains(fragments.Single(fragment => fragment.Text == "[PDF page 2]").Id,
                result.VerificationFragmentIds);
        }

        Assert.DoesNotContain(fragments[^1].Id, result.VerificationFragmentIds);
    }

    [Fact]
    public async Task Compact_context_rejects_citations_outside_the_supplied_subset()
    {
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported)) with
        {
            Fragments = Enumerable.Range(1, 6).Select(i => new EvidenceFragment($"E{i:0000}", $"Evidence {i}.", (i - 1) * 20)).ToArray()
        };
        var runner = new StubRunner(Response(Row("a", "Supported", "E0006")));
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, compactContext: true);
        Assert.Equal("compact", result.VerificationContextMode);
        Assert.Equal(AtomicVerificationStatus.Failed, result.Status);
        Assert.Equal(0, result.FinalScore.CandidateScore, 8);
        Assert.Equal(10, result.FinalScore.UnresolvedCredit, 8);
        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Critical_or_unresolved_requirement_falls_back_before_invoking_model(bool critical, bool unresolved)
    {
        var rubric = Rubric(Item("a", 10, critical));
        var state = unresolved ? AtomicEvidenceState.InsufficientEvidence : AtomicEvidenceState.Supported;
        var batch = Batch(rubric, Judgment("a", state)) with
        {
            Fragments = Enumerable.Range(1, 6).Select(i => new EvidenceFragment($"E{i:0000}", $"Evidence {i}.", (i - 1) * 20)).ToArray()
        };
        var runner = new StubRunner(Response(Row("a", "Supported", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, compactContext: true);
        Assert.Equal("full", result.VerificationContextMode);
        Assert.Equal("VerifyAtomicRubric", runner.Prompt);
        Assert.Equal(6, result.VerificationFragmentIds.Count);
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Selected_group_includes_related_criteria_but_excludes_unrelated_rubric_text()
    {
        var rubric = new AtomicRubric("a", "v1", 30,
            [new AtomicRubricCriterion("first", 10, 1, [Item("a", 10, critical: true, group: "group")]),
             new AtomicRubricCriterion("related", 10, 1, [Item("b", 10, group: "group")]),
             new AtomicRubricCriterion("unrelated", 10, 1, [Item("c", 10)])]);
        var batch = Batch(rubric, Judgment("c", AtomicEvidenceState.Supported),
            Judgment("b", AtomicEvidenceState.Supported), Judgment("a", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response(Row("a", "Contradicted", "E0001")));
        var result = await Verifier(runner).VerifyAsync("Question.", rubric, batch, false, maxUnits: 1);

        Assert.Equal(1, runner.Calls);
        Assert.Equal("a", Assert.Single(result.Selections).ItemId);
        Assert.Equal(new[] { "first", "related" }, runner.Input.GetProperty("criteria")
            .EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.Equal("a", Assert.Single(runner.Input.GetProperty("selectedItemIds").EnumerateArray()).GetString());
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(new[] { "a", "b", "c" }, result.FinalBatch.Judgments.Select(j => j.ItemId));
        Assert.Equal(10, result.FinalScore.CandidateScore, 8);
        Assert.Equal(20, result.FinalScore.UnresolvedCredit, 8);
    }

    [Fact]
    public async Task Cancellation_after_model_response_is_not_converted_into_failed_verification()
    {
        using var cancellation = new CancellationTokenSource();
        var rubric = Rubric(Item("a", 10));
        var batch = Batch(rubric, Judgment("a", AtomicEvidenceState.Supported));
        var runner = new StubRunner(Response(Row("a", "Supported", "E0001")))
        {
            OnCall = cancellation.Cancel
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Verifier(runner).VerifyAsync(
            "Question.", rubric, batch, false, cancellationToken: cancellation.Token));
        Assert.Equal(1, runner.Calls);
    }

    private AtomicEvidenceVerifier Verifier(StubRunner runner) =>
        new(runner, _scorer, _risk, _policy, NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);

    private static AtomicRubricItem Item(string id, double points, bool critical = false, string? group = null) =>
        new(id, points, $"Requirement {id}", "Actual documented proof", critical, group);

    private static AtomicRubric Rubric(params AtomicRubricItem[] items) =>
        new("a", "v1", items.Sum(i => i.Points), [new AtomicRubricCriterion("c", items.Sum(i => i.Points), 1, items)]);

    private static AtomicEvidenceBatch Batch(AtomicRubric rubric, params AtomicEvidence[] judgments) =>
        new(rubric.Sha256, EvidenceFragmentCatalog.Create("Original proof."), judgments);

    private static AtomicEvidence Judgment(string id, AtomicEvidenceState state) =>
        new(id, state, state == AtomicEvidenceState.InsufficientEvidence ? [] : ["E0001"], "FIRST_PASS_PRIVATE_EXPLANATION");

    private static AtomicRubricResponse Response(params AtomicRubricRow[] rows) => new() { Items = rows.ToList() };
    private static AtomicRubricRow Row(string id, string state, params string[] evidenceIds) =>
        new() { Id = id, State = state, EvidenceIds = evidenceIds.ToList(), Explanation = "Independent observation." };

    private sealed class StubRunner(AtomicRubricResponse response) : IStructuredPromptRunner
    {
        public int Calls { get; private set; }
        public string? Prompt { get; private set; }
        public JsonElement Input { get; private set; }
        public bool HadRetry { get; init; }
        public Exception? Failure { get; init; }
        public Action? OnCall { get; init; }

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            Calls++;
            Prompt = prompt;
            Input = JsonSerializer.SerializeToElement(input, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (Failure is not null)
            {
                return Task.FromException<PromptOutput<T>>(Failure);
            }

            OnCall?.Invoke();
            return Task.FromResult(new PromptOutput<T>((T)(object)response, HadRetry));
        }
    }
}
