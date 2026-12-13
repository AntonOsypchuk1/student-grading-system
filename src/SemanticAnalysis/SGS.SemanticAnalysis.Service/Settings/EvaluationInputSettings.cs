namespace SemanticAnalysis.Service.Settings;

public sealed class EvaluationInputSettings
{
    public const string SectionName = "EvaluationInputSettings";

    public int MaxQuestionCharacters { get; set; } = 10_000;
    public int MaxDocumentCharacters { get; set; } = 100_000;
    public int MaxCriteria { get; set; } = 50;
    public int MaxAtomicItems { get; set; } = 100;
}
