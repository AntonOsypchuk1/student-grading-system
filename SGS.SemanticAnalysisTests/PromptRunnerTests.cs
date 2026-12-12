using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Settings;

namespace SGS.SemanticAnalysisTests;

public sealed class PromptRunnerTests
{
    [Fact]
    public async Task ActualConnectorAndYamlParseResponseWithoutExternalCalls()
    {
        using var handler = new ModelHandler([ValidOutput]);
        var output = await Runner(handler).RunAsync<RubricResponse>("EvaluateRubric", new
        {
            DocumentText = "Independent encoding.", Question = "Explain bi-encoders.",
            Criteria = new[] { new { Id = "x", Description = "Encoding", MaxScore = 10 } }
        }, default);
        Assert.Equal(8, output.Value.Criteria.Single().Score);
        Assert.False(output.HadRetry);
        Assert.Equal(1, handler.Calls);
        Assert.Contains("Independent encoding.", handler.LastBody);
    }

    [Fact]
    public async Task MalformedJsonRetriesOnceAndRecordsRetry()
    {
        using var handler = new ModelHandler(["not json", ValidOutput]);
        var output = await Runner(handler).RunAsync<RubricResponse>("EvaluateRubric", new { DocumentText = "answer" }, default);
        Assert.True(output.HadRetry);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task EmptyOutputAtLengthLimitDoesNotRepeatTheSameRequest()
    {
        using var handler = new ModelHandler([""], "length");
        await Assert.ThrowsAsync<PromptOutputLimitException>(() => Runner(handler).RunAsync<RubricResponse>(
            "EvaluateRubric", new { DocumentText = "answer" }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ParsedButInvalidEvidenceUsesRepairPromptThroughActualConnector()
    {
        using var handler = new ModelHandler([
            ValidOutput.Replace("Independent encoding.", "Invented quotation."),
            ValidOutput]);
        var request = EvaluationTests.Request("Independent encoding.") with
        {
            Criteria = [EvaluationTests.Request().Criteria[0] with { Id = "x" }]
        };
        var batch = await new LlmRubricEvidenceProvider(Runner(handler)).CollectAsync(request, default);
        var evidence = Assert.Single(batch.Items);
        Assert.Equal(0.8, evidence.NormalizedScore, 8);
        Assert.Equal("Independent encoding.", Assert.Single(evidence.Quotes));
        Assert.True(evidence.HadRetry);
        Assert.Equal(2, handler.Calls);
        Assert.Contains("unmatched_quote", handler.LastBody);
        Assert.DoesNotContain("Invented quotation.", handler.LastBody);
    }

    [Fact]
    public async Task OpenRouterPoolUsesOpenAiCompatibleEndpointAndModel()
    {
        using var handler = new ModelHandler([ValidOutput]);
        var output = await Runner(handler, useOpenRouter: true).RunAsync<RubricResponse>(
            "EvaluateRubric", new { DocumentText = "answer" }, default);

        Assert.Equal(8, output.Value.Criteria.Single().Score);
        Assert.Contains("/chat/completions", handler.LastUri);
        Assert.Contains("openrouter/test-model", handler.LastBody);
    }

    [Fact]
    public async Task MissingRequiredResponseFieldsFailsAfterBoundedRetry()
    {
        using var handler = new ModelHandler(["{}", "{}"]);
        await Assert.ThrowsAsync<JsonException>(() => Runner(handler).RunAsync<RubricResponse>(
            "EvaluateRubric", new { DocumentText = "answer" }, default));
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task AtomicProviderUsesActualYamlAndConnectorInOneInvocation()
    {
        using var handler = new ModelHandler([AtomicOutput]);
        var rubric = new AtomicRubric("a", "v1", 10,
            [new AtomicRubricCriterion("c", 10, 1, [new AtomicRubricItem("a1", 10, "Reset router", "Actual reset result")])]);
        var batch = await new AtomicEvidenceProvider(Runner(handler), TestEvaluationSettings.Default).CollectAsync("Reset.", "Reset result.", rubric);
        Assert.Equal(AtomicEvidenceState.Supported, Assert.Single(batch.Judgments).State);
        Assert.Equal(1, handler.Calls);
        Assert.Contains("Reset result.", handler.LastBody);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"items":[{"id":"a1","state":"Supported","evidenceIds":["E0001"],"explanation":"proof","score":10}]}""")]
    public async Task AtomicInvalidJsonOrExtraScoreFieldDoesNotRetry(string json)
    {
        using var handler = new ModelHandler([json, AtomicOutput]);
        await Assert.ThrowsAsync<JsonException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "EvaluateAtomicRubric", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task AtomicLengthLimitRejectsEvenParseableOutput()
    {
        using var handler = new ModelHandler([AtomicOutput], "length");
        await Assert.ThrowsAsync<PromptOutputLimitException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "EvaluateAtomicRubric", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task AtomicVerifierUsesActualYamlAndReusesFirstPassThroughConnector()
    {
        using var handler = new ModelHandler([AtomicOutput, AtomicOutput]);
        var runner = Runner(handler);
        var rubric = new AtomicRubric("a", "v1", 10,
            [new AtomicRubricCriterion("c", 10, 1, [new AtomicRubricItem("a1", 10, "Reset router", "Actual reset result")])]);
        var initial = await new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync("Reset.", "Reset result.", rubric);
        var verifier = new AtomicEvidenceVerifier(runner, new AtomicRubricScorer(), new CreditRiskEstimator(),
            new AdaptiveVerificationPolicy(), NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);
        var result = await verifier.VerifyAsync("Reset.", rubric, initial, false);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(AtomicVerificationStatus.Completed, result.Status);
        Assert.Equal(10, result.FinalScore.CandidateScore, 8);
        Assert.Contains("selectedItemIds", handler.LastBody);
        Assert.Contains("Reset result.", handler.LastBody);
        Assert.DoesNotContain("Proof.", handler.LastBody);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public async Task AtomicVerifierMalformedJsonDoesNotRetry(string json)
    {
        using var handler = new ModelHandler([json, AtomicOutput]);
        await Assert.ThrowsAsync<JsonException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "VerifyAtomicRubric", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task AtomicVerifierOutputLimitDoesNotRetry()
    {
        using var handler = new ModelHandler([AtomicOutput], "length");
        await Assert.ThrowsAsync<PromptOutputLimitException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "VerifyAtomicRubric", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("evaluateRubric")]
    [InlineData("../EvaluateRubric")]
    public async Task UnknownPromptIsRejectedBeforeModelInvocation(string prompt)
    {
        using var handler = new ModelHandler([]);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => Runner(handler).RunAsync<RubricResponse>(
            prompt, new { DocumentText = "answer" }, default));
        Assert.Equal("prompt", error.ParamName);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task CompactAtomicVerifierMalformedJsonDoesNotRetry()
    {
        using var handler = new ModelHandler(["not json", AtomicOutput]);
        await Assert.ThrowsAsync<JsonException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "VerifyAtomicRubricCompact", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CompactAtomicVerifierOutputLimitDoesNotRetry()
    {
        using var handler = new ModelHandler([AtomicOutput], "length");
        await Assert.ThrowsAsync<PromptOutputLimitException>(() => Runner(handler).RunAsync<AtomicRubricResponse>(
            "VerifyAtomicRubricCompact", new { Question = "Reset." }, default));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task LegacyParseableOutputAtLengthLimitRemainsAccepted()
    {
        using var handler = new ModelHandler([ValidOutput], "length");
        var output = await Runner(handler).RunAsync<RubricResponse>(
            "EvaluateRubric", new { DocumentText = "answer" }, default);
        Assert.Equal(8, Assert.Single(output.Value.Criteria).Score);
        Assert.False(output.HadRetry);
        Assert.Equal(1, handler.Calls);
    }

    private const string AtomicOutput = """{"items":[{"id":"a1","state":"Supported","evidenceIds":["E0001"],"explanation":"Proof."}]}""";

    private const string ValidOutput = "{\"criteria\":[{\"id\":\"x\",\"score\":8,\"explanation\":\"Good explanation.\",\"quotes\":[\"Independent encoding.\"]}]}";
    private static SemanticKernelPromptRunner Runner(ModelHandler handler, bool useOpenRouter = false)
    {
        var options = Options.Create(new SemanticKernelSettings
        {
            Provider = useOpenRouter ? ModelProvider.OpenRouter : ModelProvider.OpenAi,
            OpenAi = new ModelProviderSettings
            {
                Endpoint = "https://model.invalid/v1", ApiKey = "test-key", Model = "test-model"
            },
            OpenRouter = new ModelProviderSettings
            {
                Endpoint = "https://openrouter.invalid/api/v1", ApiKey = "test-key",
                Model = "openrouter/test-model"
            }
        });

        var clients = new TestClientFactory(handler);
        var transport = new ModelHttpClientFactory(clients, clients, new AtomicModelCalls());

        return new(
            new SemanticKernelFactory(options, transport),
            new TestEnvironment(),
            NullLogger<SemanticKernelPromptRunner>.Instance);
    }

    private sealed class TestClientFactory(HttpMessageHandler handler) : IHttpClientFactory, IHttpMessageHandlerFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
        public HttpMessageHandler CreateHandler(string name) => handler;
    }
    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class ModelHandler(string[] outputs, string finishReason = "stop") : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string LastBody { get; private set; } = "";
        public string LastUri { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri!.ToString();
            LastBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            string content = outputs[Calls++];
            string response = JsonSerializer.Serialize(new
            {
                id = "test", @object = "chat.completion", created = 1, model = "test-model",
                choices = new[] { new { index = 0, message = new { role = "assistant", content }, finish_reason = finishReason } },
                usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 }
            });
            return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
