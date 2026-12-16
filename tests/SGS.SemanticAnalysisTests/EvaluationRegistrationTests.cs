using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class EvaluationRegistrationTests
{
    [Fact]
    public void DefaultHostRegistersOnlyPageBaseline()
    {
        using var factory = Factory(includeLegacyStrategies: false);
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        Assert.Equal(GradingStrategies.PageSource, Assert.Single(services.GetServices<IGradingEvidenceProvider>()).Source);
        Assert.Equal(GradingStrategies.PageEvidence, Assert.Single(services.GetServices<IEvaluationPipeline>()).Name);
        Assert.Null(services.GetService<LlmRubricEvidenceProvider>());
    }

    [Fact]
    public void RegisteredProvidersPreserveOrderAndScopedIdentity()
    {
        using var factory = Factory();
        using var firstScope = factory.Services.CreateScope();
        using var secondScope = factory.Services.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        var providers = first.GetServices<IGradingEvidenceProvider>().ToArray();
        Assert.Equal(new[]
        {
            GradingStrategies.LlmSource, GradingStrategies.LexicalSource, GradingStrategies.CriterionWiseSource,
            GradingStrategies.EvidenceGroundedSource, GradingStrategies.PageSource
        }, providers.Select(provider => provider.Source));

        var rubricProvider = first.GetRequiredService<LlmRubricEvidenceProvider>();
        Assert.Same(rubricProvider, providers[0]);
        Assert.Same(rubricProvider, first.GetRequiredService<LlmRubricEvidenceProvider>());
        Assert.NotSame(rubricProvider, second.GetRequiredService<LlmRubricEvidenceProvider>());
    }

    [Fact]
    public async Task RegisteredCriterionWisePipelinePreservesPerCriterionEvidenceAndScore()
    {
        using var factory = Factory();
        using var scope = factory.Services.CreateScope();
        var pipelines = scope.ServiceProvider.GetServices<IEvaluationPipeline>().ToArray();
        Assert.Equal(GradingStrategies.All, pipelines.Select(pipeline => pipeline.Name));

        var request = EvaluationTests.Request();
        request = request with
        {
            Pipeline = GradingStrategies.CriterionWise,
            Criteria = [request.Criteria[0], request.Criteria[0] with { Id = "second" }]
        };
        var pipeline = Assert.Single(pipelines, p => p.Name == GradingStrategies.CriterionWise);
        var result = await pipeline.EvaluateAsync(request);

        Assert.Equal(request.MaxScore, result.Score!.Value, 8);
        Assert.Equal(2, result.Criteria.Count);
        Assert.All(result.Criteria, criterion => Assert.Equal(GradingStrategies.CriterionWiseSource,
            Assert.Single(criterion.Evidence).Source));
    }

    private static WebApplicationFactory<Program> Factory(bool includeLegacyStrategies = true) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Auth:ApiKey", "test-only-key");
            builder.UseSetting("Research:EnableLegacyEvaluation", includeLegacyStrategies ? "true" : "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IStructuredPromptRunner>();
                services.AddSingleton<IStructuredPromptRunner>(new FakePromptRunner(10));
            });
        });
}
