namespace SemanticAnalysis.Service.Prompts.Models;

public sealed class PromptOutputLimitException(string prompt)
    : Exception($"Model output limit reached before a valid response for {prompt}.")
{
}
