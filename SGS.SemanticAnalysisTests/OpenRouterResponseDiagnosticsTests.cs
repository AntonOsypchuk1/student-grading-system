using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Settings;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class OpenRouterResponseDiagnosticsTests
{
    private const string Output = """{"criteria":[{"id":"meaning","score":8,"explanation":"Evidence","evidence":[{"page":1,"observation":"Proof"}]}]}""";

    [Theory]
    [InlineData("{}", null, null, null, null)]
    [InlineData("{\"prompt_tokens\":0,\"completion_tokens\":0,\"total_tokens\":0,\"cost\":0}", 0, 0, 0, 0d)]
    [InlineData("{\"prompt_tokens\":100,\"completion_tokens\":20,\"total_tokens\":120,\"cost\":0.001}", 100, 20, 120, 0.001)]
    [InlineData("{\"prompt_tokens\":\"100\",\"completion_tokens\":1.5,\"total_tokens\":2147483648,\"cost\":-1}", null, null, null, null)]
    [InlineData("{\"cost\":1e400}", null, null, null, null)]
    public async Task BothTransportsPreserveUsagePresence(string usage, int? input, int? output, int? total, double? cost)
    {
        string payload = Envelope(usage);
        var atomic = await AtomicAsync(payload);
        var page = await PageAsync(payload);
        foreach (var call in new[] { atomic, page })
        {
            Assert.Equal(input, call.HasPromptTokens ? (int?)call.PromptTokens : null);
            Assert.Equal(output, call.HasCompletionTokens ? (int?)call.CompletionTokens : null);
            Assert.Equal(total, call.HasTotalTokens ? (int?)call.TotalTokens : null);
            Assert.Equal(cost, call.HasCostUsd ? (double?)call.CostUsd : null);
            Assert.Equal("fixture", call.ResponseId);
            Assert.Equal(PageInputContract.Model, call.Model);
            Assert.Equal("OpenAI", call.Provider);
            Assert.Equal("stop", call.FinishReason);
            Assert.Equal(Output, call.RawOutput);
            Assert.True(call.TransportComparable);
            Assert.Equal(1, call.Requests);
        }
    }

    [Fact]
    public async Task NegativeTokenCountsRetainHistoricalTransportBehavior()
    {
        string payload = Envelope("""{"prompt_tokens":-1,"completion_tokens":-2,"total_tokens":-3}""");
        var atomic = await AtomicAsync(payload);
        var page = await PageAsync(payload);
        Assert.False(atomic.HasPromptTokens);
        Assert.False(atomic.HasCompletionTokens);
        Assert.False(atomic.HasTotalTokens);
        Assert.True(page.HasPromptTokens);
        Assert.True(page.HasCompletionTokens);
        Assert.True(page.HasTotalTokens);
        Assert.Equal(-1, page.PromptTokens);
        Assert.Equal(-2, page.CompletionTokens);
        Assert.Equal(-3, page.TotalTokens);
    }

    [Fact]
    public async Task OnlyAtomicTransportReadsUsageFromHttpErrors()
    {
        const string Payload = """{"error":{"message":"fixture"},"usage":{"prompt_tokens":10,"cost":0.001}}""";
        var atomic = await AtomicAsync(Payload, HttpStatusCode.TooManyRequests);
        Assert.Equal(429, atomic.HttpStatus);
        Assert.True(atomic.HasPromptTokens);
        Assert.Equal(10, atomic.PromptTokens);
        Assert.True(atomic.HasCostUsd);
        Assert.Equal(0.001, atomic.CostUsd);
        Assert.False(atomic.HasCompletionTokens);

        using var handler = new ResponseHandler(Payload, HttpStatusCode.TooManyRequests);
        var diagnostics = new PageModelCall();
        var provider = new PageRubricEvidenceProvider(new ClientFactory(handler), Options.Create(Settings()), diagnostics);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => provider.CollectAsync(Request(), default));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.Equal(429, diagnostics.Value!.HttpStatus);
        Assert.False(diagnostics.Value.HasPromptTokens);
        Assert.False(diagnostics.Value.HasCostUsd);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("OpenAI", false, true)]
    [InlineData("openai", false, true)]
    [InlineData("Other", false, false)]
    [InlineData("OpenAI", true, false)]
    public async Task BothTransportsPreserveRoutingAndAnnotationChecks(string provider, bool fileAnnotation, bool accepted)
    {
        string payload = Envelope("{}", provider, fileAnnotation);
        if (accepted)
        {
            Assert.True((await AtomicAsync(payload)).TransportComparable);
            Assert.True((await PageAsync(payload)).TransportComparable);
            return;
        }

        var atomic = await Assert.ThrowsAsync<InvalidDataException>(() => AtomicAsync(payload));
        Assert.Equal("Atomic model/provider routing mismatch.", atomic.Message);
        var page = await Assert.ThrowsAsync<InvalidDataException>(() => PageAsync(payload));
        Assert.Equal("Model/provider routing mismatch or external file parsing detected.", page.Message);
    }

    private static async Task<ModelCallDiagnostics> AtomicAsync(string payload, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var handler = new ResponseHandler(payload, status);
        var calls = new AtomicModelCalls();
        calls.Configure(PageInputContract.Model, PageInputContract.Provider, PageInputContract.MaxTokens, Settings());
        using var scope = calls.Begin("EvaluateAtomicRubric");
        using var invoker = new HttpMessageInvoker(new AtomicOpenRouterHandler(handler, calls));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions")
        {
            Content = JsonContent.Create(new { model = PageInputContract.Model })
        };
        using var response = await invoker.SendAsync(request, default);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(payload, await response.Content.ReadAsStringAsync());
        Assert.Equal(1, handler.Calls);
        return Assert.Single(calls.Calls).Diagnostics;
    }

    private static async Task<ModelCallDiagnostics> PageAsync(string payload)
    {
        using var handler = new ResponseHandler(payload, HttpStatusCode.OK);
        var diagnostics = new PageModelCall();
        var provider = new PageRubricEvidenceProvider(new ClientFactory(handler), Options.Create(Settings()), diagnostics);
        var result = await provider.CollectAsync(Request(), default);
        Assert.Single(result.Items);
        Assert.Equal(1, handler.Calls);
        return Assert.IsType<ModelCallDiagnostics>(diagnostics.Value);
    }

    private static EvaluationRequest Request() =>
        EvaluationTests.Request() with { Pipeline = GradingStrategies.PageEvidence, PageCount = 1 };

    private static SemanticKernelSettings Settings() => new()
    {
        Provider = ModelProvider.OpenRouter,
        OpenRouter = new ModelProviderSettings
        {
            Endpoint = "https://openrouter.ai/api/v1", ApiKey = "test-only-key",
            Model = PageInputContract.Model, MaxTokens = PageInputContract.MaxTokens, RequireJsonObject = true
        }
    };

    private static string Envelope(string usage, string provider = "OpenAI", bool fileAnnotation = false)
    {
        using var usageJson = JsonDocument.Parse(usage);
        return JsonSerializer.Serialize(new
        {
            id = "fixture", model = PageInputContract.Model, provider,
            choices = new[] { new { finish_reason = "stop", message = new
            {
                content = Output, annotations = Enumerable.Repeat(new { type = "file" }, fileAnnotation ? 1 : 0).ToArray()
            } } },
            usage = usageJson.RootElement
        });
    }

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ResponseHandler(string payload, HttpStatusCode status) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }
}
