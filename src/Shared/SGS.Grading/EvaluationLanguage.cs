namespace SGS.Grading;

// The language of explanations, never of evidence identifiers or contract fields.
public static class EvaluationLanguage
{
    public static string Normalize(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        null or "" or "en" or "en-us" or "en-gb" => "en",
        "uk" or "ua" or "uk-ua" => "uk",
        _ => throw new ArgumentException(
            "Explanation language must be en or uk.", nameof(language))
    };
}
