namespace SemanticAnalysis.Service.Prompts;

internal sealed record PromptDefinition(string Name)
{
    public static PromptDefinition Resolve(string prompt) => prompt switch
    {
        "EvaluateAtomicRubric" or "VerifyAtomicRubric" or "VerifyAtomicRubricCompact" => new(prompt),
        _ => throw new ArgumentException("Unknown prompt.", nameof(prompt))
    };
}
