using System.Net;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SemanticAnalysis.Service.Protos;
using SGS.Grading;
using GrpcService = SemanticAnalysis.Service.Protos.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests;

public sealed class PageInputGrpcTests
{
    private const string ValidOutput = """
        {"criteria":[{"id":"task","score":8,"explanation":"Configuration shown.","evidence":[{"page":2,"observation":"Neighbor FULL"}]}]}
        """;

    [Fact]
    public async Task Both_arms_use_real_service_pipeline_same_rubric_and_different_input_parts()
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new GrpcService.SemanticAnalysisServiceClient(channel);
        var text = Request(false);
        var pdf = Request(true);
        var first = await client.EvaluateDocumentAsync(text, Headers());
        var second = await client.EvaluateDocumentAsync(pdf, Headers());
        Assert.Equal(2, handler.Bodies.Count);
        foreach (var response in new[] { first, second })
        {
            Assert.True(response.HasScore);
            Assert.Equal(80d, response.Score, 8);
            Assert.Equal(GradingStrategies.PageEvidence, response.MethodVersion);
            Assert.True(response.RequiresTeacherReview);
            Assert.Contains("page_observations_unverified", response.RiskFactors);
            var evidence = Assert.Single(Assert.Single(response.Criteria).Evidence);
            Assert.Equal(GradingStrategies.PageSource, evidence.Source);
            Assert.Equal(2, Assert.Single(evidence.PageObservations).Page);
            Assert.Empty(evidence.Quotes);
            Assert.Empty(evidence.CitationIssues);
            Assert.True(response.ModelCall.TransportComparable);
            Assert.Equal(1, response.ModelCall.Requests);
            Assert.Equal(100, response.ModelCall.PromptTokens);
            Assert.Equal(0.001, response.ModelCall.CostUsd, 8);
        }
        Assert.Contains("partial_extraction", first.RiskFactors);
        Assert.DoesNotContain("partial_extraction", second.RiskFactors);
        var a = handler.Bodies[0];
        var b = handler.Bodies[1];
        foreach (string key in new[] { "model", "temperature", "max_tokens", "response_format", "provider" })
        {
            Assert.Equal(a.GetProperty(key).GetRawText(), b.GetProperty(key).GetRawText());
        }

        Assert.Equal(PageInputContract.Model, a.GetProperty("model").GetString());
        Assert.False(a.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
        Assert.Equal(a.GetProperty("messages")[0].GetRawText(), b.GetProperty("messages")[0].GetRawText());
        var textParts = a.GetProperty("messages")[1].GetProperty("content");
        var pdfParts = b.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal(textParts[0].GetRawText(), pdfParts[0].GetRawText());
        Assert.Equal(text.DocumentText, textParts[1].GetProperty("text").GetString());
        Assert.False(a.TryGetProperty("plugins", out _));
        Assert.Equal("native", b.GetProperty("plugins")[0].GetProperty("pdf").GetProperty("engine").GetString());
        string data = pdfParts[1].GetProperty("file").GetProperty("file_data").GetString()!;
        Assert.Equal("data:application/pdf;base64," + Convert.ToBase64String(pdf.PdfContent.ToByteArray()), data);
    }

    [Fact]
    public async Task Ukrainian_configuration_localizes_both_page_explanations_and_observations()
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler, language: "uk");
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new GrpcService.SemanticAnalysisServiceClient(channel);
        var request = Request(false);
        request.ExpectedLanguage = "uk";
        var response = await client.EvaluateDocumentAsync(request, Headers());
        Assert.True(response.HasScore);
        var systemPrompt = Assert.Single(handler.Bodies).GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("a brief Ukrainian explanation", systemPrompt);
        Assert.Contains("observations in Ukrainian", systemPrompt);
        Assert.DoesNotContain("a brief English explanation", systemPrompt);
        Assert.Equal(PageInputContract.Prompt, PageInputContract.LocalizePrompt(PageInputContract.Prompt, "en"));
    }

    [Fact]
    public async Task Both_rpcs_reject_language_mismatch_before_provider_calls()
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler, language: "uk");
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new GrpcService.SemanticAnalysisServiceClient(channel);
        var request = Request(false);
        request.ExpectedLanguage = "en";
        var pageError = await Assert.ThrowsAsync<RpcException>(async () => await client.EvaluateDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, pageError.StatusCode);
        var atomicError = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.EvaluateAtomicDocumentAsync(new AtomicDocumentRequest { ExpectedLanguage = "en" }, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, atomicError.StatusCode);
        Assert.Empty(handler.Bodies);
    }

    [Fact]
    public async Task Citation_failure_retains_candidate_grade_but_forces_review()
    {
        using var handler = new RecordingHandler(ValidOutput.Replace("\"page\":2", "\"page\":99"));
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(Request(false), Headers());
        Assert.True(response.HasScore);
        Assert.Equal(80d, response.Score, 8);
        Assert.True(response.RequiresTeacherReview);
        Assert.Contains("page_evidence_format_issue", response.RiskFactors);
        var evidence = Assert.Single(Assert.Single(response.Criteria).Evidence);
        Assert.Empty(evidence.PageObservations);
        Assert.Contains("invalid_page", evidence.CitationIssues);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData("length", "OpenAI", "output_limit")]
    [InlineData("stop", "Other provider", "invalid_evidence")]
    public async Task Output_limit_or_wrong_provider_abstains_without_retry(string finish, string provider, string reason)
    {
        using var handler = new RecordingHandler(ValidOutput, finish, provider);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(Request(true), Headers());
        Assert.False(response.HasScore);
        Assert.True(response.RequiresTeacherReview);
        Assert.Contains($"provider_reason:{GradingStrategies.PageSource}:{reason}", response.RiskFactors);
        Assert.Equal(finish, response.ModelCall.FinishReason);
        Assert.Single(handler.Bodies);
    }

    [Fact]
    public async Task Mixed_pdf_and_text_is_rejected_before_model_call()
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request(true);
        request.DocumentText = "extra text";
        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData("google/test-model", "Google", true)]
    [InlineData("anthropic/claude-haiku-5.5", "anthropic", false)]
    public async Task Explicit_page_text_route_is_used_for_non_default_model(string model, string provider, bool hasTemperature)
    {
        using var handler = new RecordingHandler(ValidOutput, provider: provider, model: model);
        using var factory = Factory(handler, model, 8192);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request(false);
        request.ExpectedModel = model;
        request.ExpectedProvider = provider;
        request.ExpectedMaxTokens = 8192;
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(request, Headers());
        Assert.True(response.HasScore);
        Assert.True(response.ModelCall.TransportComparable);
        var body = Assert.Single(handler.Bodies);
        Assert.Equal(model, body.GetProperty("model").GetString());
        Assert.Equal(8192, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal(hasTemperature, body.TryGetProperty("temperature", out var temperature));
        if (hasTemperature)
        {
            Assert.Equal(0.0, temperature.GetDouble());
        }

        Assert.True(body.GetProperty("provider").GetProperty("require_parameters").GetBoolean());
        Assert.Equal(provider, body.GetProperty("provider").GetProperty("only")[0].GetString());
        Assert.False(body.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
    }

    [Fact]
    public async Task Mismatched_explicit_model_never_calls_provider()
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request(false);
        request.ExpectedModel = "google/test-model";
        request.ExpectedProvider = "Google";
        request.ExpectedMaxTokens = 4096;
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(request, Headers());
        Assert.False(response.HasScore);
        Assert.True(response.RequiresTeacherReview);
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Incomplete_or_native_explicit_route_is_rejected(bool native)
    {
        using var handler = new RecordingHandler(ValidOutput);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request(native);
        request.ExpectedModel = PageInputContract.Model;
        if (native)
        {
            request.ExpectedProvider = PageInputContract.Provider;
            request.ExpectedMaxTokens = PageInputContract.MaxTokens;
        }
        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Empty(handler.Bodies);
    }

    private static EvaluateDocumentRequest Request(bool native) => new()
    {
        Pipeline = GradingStrategies.PageEvidence, Question = "Configure OSPF.", MaxScore = 100, PageCount = 2,
        DocumentText = native ? "" : "[PDF page 2]\n\nNeighbor FULL", PartialExtraction = !native,
        // Wire-contract fixture only; actual comparison always uses hash-verified original PDFs.
        PdfContent = native ? ByteString.CopyFromUtf8("%PDF-1.4\nfixture") : ByteString.Empty,
        Criteria = { new EvaluationCriterion { Id = "task", Description = "Show neighbor state", MaxScore = 10, Weight = 1 } }
    };

    private static Metadata Headers() => new() { { "x-api-key", "test-only-key" } };
    private static WebApplicationFactory<Program> Factory(RecordingHandler handler, string model = PageInputContract.Model, int maxTokens = PageInputContract.MaxTokens, string language = "en") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Auth:ApiKey", "test-only-key");
            builder.UseSetting("SemanticKernelSettings:Provider", "OpenRouter");
            builder.UseSetting("SemanticKernelSettings:Language", language);
            builder.UseSetting("SemanticKernelSettings:OpenRouter:Model", model);
            builder.UseSetting("SemanticKernelSettings:OpenRouter:ApiKey", "test-only-model-key");
            builder.UseSetting("SemanticKernelSettings:OpenRouter:Endpoint", "https://openrouter.ai/api/v1");
            builder.UseSetting("SemanticKernelSettings:OpenRouter:MaxTokens", maxTokens.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("SemanticKernelSettings:OpenRouter:RequireJsonObject", "true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new TestClientFactory(handler));
            });
        });

    private sealed class TestClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(string output, string finish = "stop", string provider = "OpenAI", string model = PageInputContract.Model) : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.RequestUri!.ToString());
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Bodies.Add(json.RootElement.Clone());
            string response = JsonSerializer.Serialize(new
            {
                id = "fixture-response", model, provider,
                choices = new[] { new { finish_reason = finish, message = new { content = output } } },
                usage = new { prompt_tokens = 100, completion_tokens = 20, total_tokens = 120, cost = 0.001 }
            });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
