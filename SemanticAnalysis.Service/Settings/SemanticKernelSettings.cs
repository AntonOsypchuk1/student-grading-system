namespace SemanticAnalysis.Service.Settings;

public sealed class SemanticKernelSettings
{
    public ModelProvider Provider { get; set; } = ModelProvider.AzureOpenAi;
    public string Language { get; set; } = "en";
    public ModelProviderSettings AzureOpenAi { get; set; } = new();
    public ModelProviderSettings OpenAi { get; set; } = new();
    public ModelProviderSettings OpenRouter { get; set; } = new();
}

public enum ModelProvider
{
    AzureOpenAi,
    OpenAi,
    OpenRouter
}

public sealed class ModelProviderSettings
{
    public string? Model { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? HttpReferer { get; set; }
    public string? AppTitle { get; set; }
    public bool RequireJsonObject { get; set; } = true;
    public int MaxTokens { get; set; } = 8000;
}
