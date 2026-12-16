using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Protos;
using SGS.Grading;
using GrpcService = SemanticAnalysis.Service.Protos.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests;

public sealed class GrpcEvaluationTests
{
    [Theory]
    [InlineData("llm-only-v1")]
    [InlineData("lexical-only-v1")]
    [InlineData("fixed-hybrid-v1")]
    [InlineData("open-answer-v1")]
    [InlineData("agreement-hybrid-v1")]
    [InlineData("llm-criterionwise-v1")]
    [InlineData("llm-evidence-grounded-v1")]
    public async Task RetiredStrategiesAreRejectedWithoutModelCalls(string method)
    {
        using var factory = Factory();
        var request = Request();
        request.Pipeline = method;
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client(factory).EvaluateDocumentAsync(request, Headers()));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task InvalidRequestReturnsInvalidArgument()
    {
        using var factory = Factory();
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client(factory).EvaluateDocumentAsync(new EvaluateDocumentRequest(), Headers()));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task MissingKeyReturnsUnauthenticated()
    {
        using var factory = Factory();
        var error = await Assert.ThrowsAsync<RpcException>(async () => await Client(factory).EvaluateDocumentAsync(Request()));
        Assert.Equal(StatusCode.Unauthenticated, error.StatusCode);
    }

    [Fact]
    public void ContractContainsOnlyRetainedRpcs()
    {
        Assert.Equal(new[] { "EvaluateDocument", "EvaluateAtomicDocument" },
            GrpcService.Descriptor.Methods.Select(m => m.Name));
    }

    private static WebApplicationFactory<Program> Factory() => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Auth:ApiKey", "test-only-key");
        // A stale setting must not reactivate deleted strategies.
        builder.UseSetting("Research:EnableLegacyEvaluation", "true");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IGradingEvidenceProvider>();
            services.AddScoped<IGradingEvidenceProvider>(_ => new NoModelProvider());
        });
    });

    private static GrpcService.SemanticAnalysisServiceClient Client(WebApplicationFactory<Program> factory)
        => new(GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() }));
    private static Metadata Headers() => new() { { "x-api-key", "test-only-key" } };
    private static EvaluateDocumentRequest Request() => new()
    {
        Pipeline = GradingStrategies.PageEvidence, PageCount = 1,
        DocumentText = "Independent encoding and vector similarity.", Question = "Explain a bi-encoder.",
        Criteria = { new EvaluationCriterion { Id = "meaning", Description = "Explain the mechanism.", MaxScore = 10, Weight = 1 } }
    };

    private sealed class NoModelProvider : IGradingEvidenceProvider
    {
        public string Source => GradingStrategies.PageSource;
        public Task<EvidenceBatch> CollectAsync(EvaluationRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Retired or invalid requests must not reach model evaluation.");
    }
}
