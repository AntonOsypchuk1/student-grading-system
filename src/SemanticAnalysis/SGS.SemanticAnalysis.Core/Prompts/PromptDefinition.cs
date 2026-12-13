namespace SemanticAnalysis.Service.Prompts;

// The prompt name is both the allowlisted YAML filename and the diagnostic identifier.
internal sealed record PromptDefinition(string Name, bool IsAtomic)
{
    // Atomic evaluation is budgeted as a single application-level invocation.
    public int MaxAttempts => IsAtomic ? 1 : 2;

    public static PromptDefinition Resolve(string prompt) => prompt switch
    {
        "EvaluateRubric" or "RepairRubricEvidence" or "EvaluateGroundedRubric" or "GenerateSummary"
            => new(prompt, false),
        "EvaluateAtomicRubric" or "VerifyAtomicRubric" or "VerifyAtomicRubricCompact"
            => new(prompt, true),
        _ => throw new ArgumentException("Unknown prompt.", nameof(prompt))
    };
}
