using System.Text.Json;
using SemanticAnalysis.Service.Evaluation.Models;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicRubricTests
{
    [Fact]
    public void Hash_is_stable_and_sensitive_to_locked_content()
    {
        var first = Rubric();
        Assert.Equal(first.Sha256, Rubric().Sha256);
        Assert.Matches("^[a-f0-9]{64}$", first.Sha256);
        Assert.NotEqual(first.Sha256, Rubric(version: "2").Sha256);
        Assert.NotEqual(first.Sha256, Rubric(rule: "Different evidence rule").Sha256);
        Assert.NotEqual(first.Sha256, Rubric(weight: 2).Sha256);
        Assert.NotEqual(first.Sha256, Rubric(critical: true).Sha256);
    }

    [Fact]
    public void Json_round_trip_recomputes_the_same_content_hash()
    {
        var rubric = Rubric();
        var restored = JsonSerializer.Deserialize<AtomicRubric>(JsonSerializer.Serialize(rubric));
        Assert.NotNull(restored);
        Assert.Equal(rubric.Sha256, restored!.Sha256);
        Assert.Equal(rubric.Criteria[0].Items[0], restored.Criteria[0].Items[0]);
    }

    [Fact]
    public void Lock_defensively_copies_criterion_and_item_collections()
    {
        var items = new List<AtomicRubricItem> { Item("a", 10) };
        var criteria = new List<AtomicRubricCriterion> { new("criterion", 10, 1, items) };
        var rubric = new AtomicRubric("assignment", "1", 100, criteria);
        string hash = rubric.Sha256;
        items[0] = Item("changed", 5);
        criteria.Clear();
        Assert.Equal("a", Assert.Single(Assert.Single(rubric.Criteria).Items).Id);
        Assert.Equal(hash, rubric.Sha256);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_weights_are_rejected(double weight) =>
        Assert.Throws<ArgumentException>(() => Rubric(weight: weight));

    [Fact]
    public void Items_must_sum_to_criterion_maximum()
    {
        Assert.Throws<ArgumentException>(() => new AtomicRubric("assignment", "1", 100,
            [new("criterion", 10, 1, [Item("a", 9)])]));
    }

    [Fact]
    public void Item_ids_must_be_unique_across_criteria()
    {
        Assert.Throws<ArgumentException>(() => new AtomicRubric("assignment", "1", 100,
            [new("a", 10, 1, [Item("same", 10)]), new("b", 10, 1, [Item("same", 10)])]));
    }

    [Fact]
    public void Criterion_ids_must_be_unique()
    {
        Assert.Throws<ArgumentException>(() => new AtomicRubric("assignment", "1", 100,
            [new("same", 10, 1, [Item("a", 10)]), new("same", 10, 1, [Item("b", 10)])]));
    }

    [Fact]
    public void Empty_rule_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => Rubric(rule: " "));
    }

    private static AtomicRubric Rubric(string version = "1", string rule = "Explicit proof", double weight = 1,
        bool critical = false) => new("assignment", version, 100,
        [new("criterion", 10, weight, [new("a", 10, "Requirement a", rule, critical)])]);
    private static AtomicRubricItem Item(string id, double points) => new(id, points, "Requirement", "Explicit proof");
}
