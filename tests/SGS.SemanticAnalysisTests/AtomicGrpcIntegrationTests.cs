using System.Net;
using System.Text;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Protos;
using GrpcService = SemanticAnalysis.Service.Protos.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests;

public sealed class AtomicGrpcIntegrationTests
{
    [Theory]
    [InlineData("openai/gpt-4.1-mini", "openai", true)]
    [InlineData("anthropic/claude-haiku-5.5", "anthropic", false)]
    public async Task Paired_rpc_runs_one_initial_and_one_blind_verification_and_records_usage(string model, string provider, bool hasTemperature)
    {
        using var handler = new ModelHandler([First, Second], model, provider);
        using var factory = Factory(handler, model);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new GrpcService.SemanticAnalysisServiceClient(channel);
        var request = Request();
        request.ExpectedModel = model;
        request.ExpectedProvider = provider;
        request.CriterionReviewBudget = 0;
        var response = await client.EvaluateAtomicDocumentAsync(request, Headers());
        Assert.Equal(2, handler.Bodies.Count);
        Assert.True(response.Initial.HasCandidateScore);
        Assert.Equal(100, response.Initial.CandidateScore, 8);
        var criterionRisk = Assert.Single(response.Initial.Criteria).Risk;
        Assert.NotNull(criterionRisk);
        Assert.Equal(response.Initial.RiskIndicator, criterionRisk.Indicator, 8);
        Assert.Equal(response.Initial.RiskIndicator, criterionRisk.Contribution, 8);
        Assert.Equal(100, criterionRisk.EffectiveCredit, 8);
        Assert.Equal(50, response.Verified.CandidateScore, 8);
        Assert.Equal(50, response.Verified.UnresolvedCredit, 8);
        Assert.True(response.Initial.RequiresTeacherReview);
        Assert.True(response.Verified.RequiresTeacherReview);
        Assert.Equal(0, response.Initial.CriterionReviewPlan.RecommendedCount);
        Assert.Equal(1, response.Verified.CriterionReviewPlan.RecommendedCount);
        Assert.True(response.Verified.CriterionReviewPlan.BudgetExceeded);
        Assert.True(Assert.Single(response.Verified.CriterionReviewPlan.Decisions).Mandatory);
        Assert.Equal("completed", response.VerificationStatus);
        Assert.Contains("one", response.DisputedItemIds);
        Assert.Equal(2, response.ModelCalls.Count);
        Assert.All(response.ModelCalls, call =>
        {
            Assert.True(call.Diagnostics.TransportComparable);
            Assert.Equal(1, call.Diagnostics.Requests);
            Assert.Equal(100, call.Diagnostics.PromptTokens);
            Assert.Equal(50, call.Diagnostics.CompletionTokens);
            Assert.Equal(0.001, call.Diagnostics.CostUsd, 8);
            Assert.Equal(64, call.PromptSha256.Length);
            string path = Path.Combine(AppContext.BaseDirectory, "Prompts", call.Prompt + ".prompt.yaml");
            string expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))
                .ToLowerInvariant();
            Assert.Equal(expectedHash, call.PromptSha256);
        });
        foreach (string body in handler.Bodies)
        {
            using var json = JsonDocument.Parse(body);
            Assert.Equal(provider, json.RootElement.GetProperty("provider").GetProperty("only")[0].GetString());
            Assert.Equal(hasTemperature, json.RootElement.TryGetProperty("temperature", out var temperature));
            if (hasTemperature)
            {
                Assert.Equal(0.0, temperature.GetDouble());
            }

            Assert.True(json.RootElement.GetProperty("provider").GetProperty("require_parameters").GetBoolean());
            Assert.False(json.RootElement.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
            Assert.True(json.RootElement.GetProperty("usage").GetProperty("include").GetBoolean());
            Assert.Equal(4096, json.RootElement.GetProperty("max_tokens").GetInt32());
        }
        Assert.DoesNotContain("First-pass explanation", handler.Bodies[1]);
        Assert.Contains("selectedItemIds", handler.Bodies[1]);
    }

    [Fact]
    public async Task Invalid_initial_json_abstains_without_verification_and_preserves_billed_usage()
    {
        using var handler = new ModelHandler(["not JSON"]);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request();
        request.CriterionReviewBudget = 1;
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateAtomicDocumentAsync(request, Headers());
        Assert.Single(handler.Bodies);
        Assert.False(response.Initial.HasCandidateScore);
        Assert.Null(response.Initial.CriterionReviewPlan);
        Assert.Null(response.Verified.CriterionReviewPlan);
        Assert.False(response.Verified.HasCandidateScore);
        Assert.Equal(1, Assert.Single(response.ModelCalls).Diagnostics.Requests);
        var usage = response.ModelCalls[0].Diagnostics;
        Assert.True(usage.HasPromptTokens);
        Assert.Equal(100, usage.PromptTokens);
        Assert.True(usage.HasCompletionTokens);
        Assert.Equal(50, usage.CompletionTokens);
        Assert.True(usage.HasTotalTokens);
        Assert.Equal(150, usage.TotalTokens);
        Assert.True(usage.HasCostUsd);
        Assert.Equal(0.001, usage.CostUsd, 8);
    }

    [Fact]
    public async Task Atomic_only_skips_verification()
    {
        using var handler = new ModelHandler([First]);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request();
        request.Verify = false;
        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateAtomicDocumentAsync(request, Headers());
        Assert.True(response.Initial.HasCandidateScore);
        Assert.Null(response.Verified);
        Assert.Equal("not_requested", response.VerificationStatus);
        Assert.Null(response.Initial.CriterionReviewPlan);
        Assert.Single(handler.Bodies);
    }

    [Fact]
    public async Task V2_proof_spans_and_separate_uncertainty_survive_grpc()
    {
        const string Output = """{"items":[{"id":"one","state":"Supported","evidenceIds":["E0001"],"explanation":"First","distinctProof":{"evidenceId":"E0001","text":"Router A reset."}},{"id":"two","state":"Supported","evidenceIds":["E0001"],"explanation":"Second","distinctProof":{"evidenceId":"E0001","text":"Router B reset."}}]}""";
        using var handler = new ModelHandler([Output]);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request();
        request.Verify = false;
        request.PartialExtraction = true;
        request.DocumentText = "Router A reset. Router B reset.";
        foreach (var item in request.Rubric.Criteria[0].Items)
        {
            item.DistinctEvidenceGroup = "resets";
        }

        var response = await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateAtomicDocumentAsync(request, Headers());
        Assert.Equal("llm-atomic-v2", response.Initial.MethodVersion);
        Assert.Equal(100, response.Initial.CandidateScore, 8);
        Assert.Equal("Router A reset.", response.InitialJudgments[0].DistinctProof.Text);
        Assert.Equal(0.25, response.Initial.Criteria[0].Items[0].SemanticUncertainty, 8);
        Assert.Equal(0.25, response.Initial.Criteria[0].Items[0].ExtractionUncertainty, 8);
        Assert.Single(handler.Bodies);
    }

    [Fact]
    public async Task Model_mismatch_is_rejected_before_spending_tokens()
    {
        using var handler = new ModelHandler([]);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request();
        request.ExpectedModel = "different-model";
        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateAtomicDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData("question")]
    [InlineData("document")]
    [InlineData("criteria")]
    [InlineData("items")]
    public async Task Invalid_atomic_input_is_rejected_before_spending_tokens(string invalidField)
    {
        using var handler = new ModelHandler([First]);
        using var factory = Factory(handler);
        using var channel = GrpcChannel.ForAddress("http://localhost",
            new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var request = Request();
        switch (invalidField)
        {
            case "question":
                request.Question = " ";
                break;
            case "document":
                request.DocumentText = new string('x', 100_001);
                break;
            case "criteria":
                for (int index = 0; index < 50; index++)
                {
                    request.Rubric.Criteria.Add(new AtomicCriterionInput
                    {
                        Id = $"extra-{index}", MaxScore = 1, Weight = 1,
                        Items = { new AtomicItemInput
                        {
                            Id = $"extra-item-{index}", Points = 1, Requirement = "Requirement", EvidenceRule = "Proof"
                        } }
                    });
                }
                break;
            case "items":
                var criterion = request.Rubric.Criteria[0];
                for (int index = 0; index < 99; index++)
                {
                    criterion.Items.Add(new AtomicItemInput
                    {
                        Id = $"extra-item-{index}", Points = 1, Requirement = "Requirement", EvidenceRule = "Proof"
                    });
                }
                criterion.MaxScore += 99;
                break;
        }

        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await new GrpcService.SemanticAnalysisServiceClient(channel).EvaluateAtomicDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Equal("Invalid atomic evaluation input or size.", ex.Status.Detail);
        Assert.Empty(handler.Bodies);
    }

    private static WebApplicationFactory<Program> Factory(ModelHandler handler, string model = "openai/gpt-4.1-mini") => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Auth:ApiKey", "test-only-key");
        builder.UseSetting("SemanticKernelSettings:Provider", "OpenRouter");
        builder.UseSetting("SemanticKernelSettings:OpenRouter:Endpoint", "https://openrouter.ai/api/v1");
        builder.UseSetting("SemanticKernelSettings:OpenRouter:ApiKey", "test-only-model-key");
        builder.UseSetting("SemanticKernelSettings:OpenRouter:Model", model);
        builder.UseSetting("SemanticKernelSettings:OpenRouter:MaxTokens", "4096");
        builder.UseSetting("SemanticKernelSettings:OpenRouter:RequireJsonObject", "true");
        builder.ConfigureTestServices(services => services.AddHttpClient("PageGradingModel")
            .ConfigurePrimaryHttpMessageHandler(() => handler));
    });
    private static Metadata Headers() => new() { { "x-api-key", "test-only-key" } };
    private static AtomicDocumentRequest Request() => new()
    {
        Question = "Check both requirements.", DocumentText = "First evidence.\n\nSecond evidence.", Verify = true,
        ExpectedModel = "openai/gpt-4.1-mini", ExpectedProvider = "openai", ExpectedMaxTokens = 4096,
        Rubric = new AtomicRubricInput
        {
            AssignmentId = "test", Version = "v1", MaxScore = 100,
            Criteria = { new AtomicCriterionInput { Id = "test", Weight = 1, MaxScore = 10, Items =
            { new AtomicItemInput { Id = "one", Points = 5, Requirement = "First", EvidenceRule = "Proof" },
              new AtomicItemInput { Id = "two", Points = 5, Requirement = "Second", EvidenceRule = "Proof" } } } }
        }
    };
    private const string First = """{"items":[{"id":"one","state":"Supported","evidenceIds":["E0001"],"explanation":"First-pass explanation"},{"id":"two","state":"Supported","evidenceIds":["E0002"],"explanation":"Second"}]}""";
    private const string Second = """{"items":[{"id":"one","state":"Contradicted","evidenceIds":["E0001"],"explanation":"Contradiction"},{"id":"two","state":"Supported","evidenceIds":["E0002"],"explanation":"Proof"}]}""";
    private sealed class ModelHandler(string[] outputs, string model = "openai/gpt-4.1-mini",
        string provider = "OpenAI") : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string output = outputs[Bodies.Count];
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            string json = JsonSerializer.Serialize(new
            {
                id = $"test-{Bodies.Count}", @object = "chat.completion", created = 1,
                model, provider,
                choices = new[] { new { index = 0, message = new { role = "assistant", content = output }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 100, completion_tokens = 50, total_tokens = 150, cost = 0.001 }
            });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
