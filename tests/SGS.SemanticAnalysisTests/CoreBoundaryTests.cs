using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Prompts;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Validation;
using HostService = global::SemanticAnalysis.Service.Services.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests;

public sealed class CoreBoundaryTests
{
    [Fact]
    public void Evaluation_implementation_is_owned_by_core_not_host()
    {
        var core = typeof(AdaptiveEvaluationPipeline).Assembly;
        Assert.Equal("SGS.SemanticAnalysis.Core", core.GetName().Name);
        Assert.Same(core, typeof(CreditRiskEstimator).Assembly);
        Assert.Same(core, typeof(SemanticKernelPromptRunner).Assembly);
        Assert.Same(core, typeof(AtomicEvaluationInputValidator).Assembly);
        Assert.NotSame(core, typeof(HostService).Assembly);
        Assert.Same(typeof(HostService).Assembly, typeof(EvaluateCriteriaRequestValidator).Assembly);
        Assert.DoesNotContain(core.GetReferencedAssemblies(), reference =>
            reference.Name == "SGS.SemanticAnalysis.Service" ||
            reference.Name == "SGS.SemanticAnalysis.Client" ||
            reference.Name?.StartsWith("SGS.Academic.", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Host_registration_discovers_core_and_rpc_validators_once()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddSemanticValidation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider;

        Assert.IsType<AtomicEvaluationInputValidator>(
            Assert.Single(scoped.GetServices<IValidator<AtomicEvaluationValidationInput>>()));
        Assert.IsType<EvaluationRequestValidator>(
            Assert.Single(scoped.GetServices<IValidator<EvaluationValidationInput>>()));
        Assert.IsType<EvaluateCriteriaRequestValidator>(
            Assert.Single(scoped.GetServices<IValidator<EvaluateCriteriaRequest>>()));
        Assert.IsType<GenerateSummaryRequestValidator>(
            Assert.Single(scoped.GetServices<IValidator<GenerateSummaryRequest>>()));
    }
}
