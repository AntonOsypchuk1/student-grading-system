using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Settings;

namespace SemanticAnalysis.Service.Prompts.Transport;

// One scoped collector per RPC; no global or cross-request state.
public sealed class AtomicModelCalls
{
    private readonly List<AtomicPromptCall> _calls = [];
    private HttpClient? _client;
    public IReadOnlyList<AtomicPromptCall> Calls => _calls.AsReadOnly();
    public AtomicPromptCall? Current { get; private set; }
    public string ExpectedModel { get; private set; } = "";
    public string ExpectedProvider { get; private set; } = "";
    public int MaxTokens { get; private set; }

    public void Configure(string model, string provider, int maxTokens, SemanticKernelSettings settings)
    {
        var config = settings.OpenRouter;
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(provider) || maxTokens <= 0 ||
            settings.Provider != ModelProvider.OpenRouter || config.Model != model || config.MaxTokens != maxTokens ||
            !config.RequireJsonObject || string.IsNullOrWhiteSpace(config.ApiKey) ||
            config.Endpoint?.TrimEnd('/') != "https://openrouter.ai/api/v1")
        {
            throw new ArgumentException("Atomic comparison requires matching OpenRouter model, output budget, JSON mode and endpoint.");
        }

        if (ExpectedModel.Length != 0)
        {
            throw new InvalidOperationException("Atomic model call scope already configured.");
        }

        ExpectedModel = model;
        ExpectedProvider = provider;
        MaxTokens = maxTokens;
    }

    public IDisposable? Begin(string prompt)
    {
        if (ExpectedModel.Length == 0)
        {
            return null;
        }

        if (Current is not null || _calls.Any(c => c.Prompt == prompt) || _calls.Count >= 2)
        {
            throw new InvalidOperationException("Atomic invocation budget exceeded.");
        }

        Current = new AtomicPromptCall
        {
            Prompt = prompt, Diagnostics = new ModelCallDiagnostics { RequestedModel = ExpectedModel }
        };
        _calls.Add(Current);
        return new Scope(this);
    }

    public void OwnClient(HttpClient client)
    {
        if (Current is null || _client is not null)
        {
            throw new InvalidOperationException("No active atomic invocation or client already created.");
        }

        _client = client;
    }

    private sealed class Scope(AtomicModelCalls owner) : IDisposable
    {
        public void Dispose()
        {
            owner._client?.Dispose();
            owner._client = null;
            owner.Current = null;
        }
    }
}
