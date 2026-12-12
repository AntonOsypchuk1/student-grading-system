namespace SemanticAnalysis.Service.Validation;

internal static class EvaluationInputRules
{
    public static bool IsValidText(string? text, int maxCharacters) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= maxCharacters;
}
