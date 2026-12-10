namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed class AtomicRubricCriterion
{
    public AtomicRubricCriterion(string id, double maxScore, double weight,
        IReadOnlyList<AtomicRubricItem> items)
    {
        Id = id;
        MaxScore = maxScore;
        Weight = weight;
        Items = Array.AsReadOnly(items.ToArray());
    }

    public string Id { get; }
    public double MaxScore { get; }
    public double Weight { get; }
    public IReadOnlyList<AtomicRubricItem> Items { get; }
}
