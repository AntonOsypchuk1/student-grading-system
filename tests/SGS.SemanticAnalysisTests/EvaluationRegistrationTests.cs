using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Evaluation.Providers;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class EvaluationRegistrationTests
{
    [Fact]
    public void OnlyPageAndAtomicEvaluationAreRegistered()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var provider = Assert.Single(services.GetServices<IGradingEvidenceProvider>());
        Assert.IsType<PageRubricEvidenceProvider>(provider);
        Assert.Equal(GradingStrategies.PageSource, provider.Source);
        Assert.NotNull(services.GetRequiredService<PageEvaluationPipeline>());
        Assert.NotNull(services.GetRequiredService<AdaptiveEvaluationPipeline>());
    }
}
