namespace SGS.Application.Services.Grading;

public sealed class AtomicEvaluationOptions
{
    public const string SectionName = "AtomicEvaluation";
    public bool Enabled { get; init; }
    public string Model { get; init; } = "";
    public string Provider { get; init; } = "";
    public int MaxTokens { get; init; } = 8192;
    public int ReviewBudget { get; init; } = 3;
    public const int MaximumPendingJobs = 50;

    public void Validate()
    {
        if (Enabled && (string.IsNullOrWhiteSpace(Model) || Model.Length > 200 ||
                        string.IsNullOrWhiteSpace(Provider) || Provider.Length > 200 ||
                        MaxTokens is < 1 or > 8192 || ReviewBudget is < 0 or > 50))
        {
            throw new InvalidOperationException("Configure a valid server-controlled atomic evaluation route and budget.");
        }
    }
}
