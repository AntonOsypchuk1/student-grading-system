namespace SemanticAnalysis.Service.Evaluation.Models;

public sealed record EvaluationRequest(
    string DocumentText,
    string Question,
    IReadOnlyList<RubricCriterion> Criteria,
    double MaxScore = 100,
    string Pipeline = "llm-page-evidence-v1",
    bool PartialExtraction = false)
{
    public byte[]? PdfContent { get; init; }
    public int PageCount { get; init; }
    public string ExpectedModel { get; init; } = "";
    public string ExpectedProvider { get; init; } = "";
    public int ExpectedMaxTokens { get; init; }
}
