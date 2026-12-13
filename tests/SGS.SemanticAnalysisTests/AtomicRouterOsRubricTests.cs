using System.Text.Json;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Scoring;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicRouterOsRubricTests
{
    [Fact]
    public void Draft_rubrics_preserve_original_criterion_ids_weights_and_maxima()
    {
        using var original = JsonDocument.Parse(File.ReadAllText(Fixture("routeros-pilot-v1.json")));
        var cases = original.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        var rubrics = LoadRubrics();
        Assert.Equal(4, cases.Length);
        Assert.Equal(4, rubrics.Length);
        Assert.Equal(23, rubrics.Sum(r => r.Criteria.Count));
        Assert.Equal(67, rubrics.Sum(r => r.Criteria.Sum(c => c.Items.Count)));
        Assert.Equal(4, rubrics.Select(r => r.Sha256).Distinct().Count());
        foreach (var c in cases)
        {
            var rubric = Assert.Single(rubrics.Where(r => r.AssignmentId == c.GetProperty("id").GetString()));
            Assert.Equal(c.GetProperty("maxScore").GetDouble(), rubric.MaxScore);
            var criteria = c.GetProperty("criteria").EnumerateArray().ToArray();
            Assert.Equal(criteria.Length, rubric.Criteria.Count);
            foreach (var criterion in criteria)
            {
                var atomic = Assert.Single(rubric.Criteria.Where(r => r.Id == criterion.GetProperty("id").GetString()));
                Assert.Equal(criterion.GetProperty("maxScore").GetDouble(), atomic.MaxScore);
                Assert.Equal(criterion.GetProperty("weight").GetDouble(), atomic.Weight);
                Assert.Equal(atomic.MaxScore, atomic.Items.Sum(i => i.Points), 8);
            }
            // Exercise real rubric scales; these fixture judgments do not evaluate real submissions.
            var items = rubric.Criteria.SelectMany(x => x.Items).ToArray();
            var judgments = items.Select(i => new AtomicEvidence(i.Id, AtomicEvidenceState.Supported, [i.Id], "Fixture proof")).ToArray();
            var score = new AtomicRubricScorer().Score(rubric, judgments, items.Select(i => i.Id));
            Assert.Equal(rubric.MaxScore, score.CandidateScore, 8);
            Assert.Equal(0, score.UnresolvedCredit, 8);
        }
    }

    [Fact]
    public void Reset_slots_and_firewall_order_are_explicit_and_separate()
    {
        var rubrics = LoadRubrics();
        var reset = rubrics.Single(r => r.AssignmentId == "routeros-lab03-ospf").Criteria.Single(c => c.Id == "task02-reset");
        Assert.Equal(4, reset.Items.Count);
        Assert.All(reset.Items, i =>
        {
            Assert.Equal(2.5, i.Points);
            Assert.Equal("reset-four", i.DistinctEvidenceGroup);
        });
        var firewall = rubrics.Single(r => r.AssignmentId == "routeros-lab04-firewall").Criteria.Single(c => c.Id == "task05-firewall-rules");
        var order = firewall.Items.Single(i => i.Id == "task05-firewall-rules-04");
        Assert.Equal(10, order.Points);
        Assert.True(order.Critical);
        Assert.Contains("accept", order.EvidenceRule);
        Assert.Contains("drop", order.EvidenceRule);
    }

    private static AtomicRubric[] LoadRubrics() => JsonSerializer.Deserialize<AtomicRubric[]>(
        File.ReadAllText(Fixture("routeros-atomic-v1.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidDataException("Atomic rubrics missing.");
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}
