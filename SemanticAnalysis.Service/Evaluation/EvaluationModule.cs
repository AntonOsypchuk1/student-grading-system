using FluentValidation;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts;
using SGS.Grading;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Validation;

namespace SemanticAnalysis.Service.Evaluation;

public static class EvaluationModule
{
    public static IServiceCollection AddEvaluation(this IServiceCollection services)
    {
        services.AddHttpClient("GradingModel", client => client.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient("PageGradingModel", client => client.Timeout = TimeSpan.FromSeconds(180))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<PageModelCall>();
        services.AddScoped<AtomicModelCalls>();
        services.AddScoped<ISemanticKernelFactory, SemanticKernelFactory>();
        services.AddScoped<IStructuredPromptRunner, SemanticKernelPromptRunner>();
        services.AddScoped<IGradingEvidenceProvider, LlmRubricEvidenceProvider>();
        services.AddScoped<IGradingEvidenceProvider, LexicalConceptEvidenceProvider>();
        services.AddScoped<IGradingEvidenceProvider, CriterionWiseLlmEvidenceProvider>();
        services.AddScoped<IGradingEvidenceProvider, GroundedRubricEvidenceProvider>();
        services.AddScoped<IGradingEvidenceProvider, PageRubricEvidenceProvider>();
        services.AddScoped<AtomicEvidenceProvider>();
        services.AddScoped<AtomicRubricScorer>();
        services.AddScoped<CreditRiskEstimator>();
        services.AddScoped<AdaptiveVerificationPolicy>();
        services.AddScoped<AtomicEvidenceVerifier>();
        services.AddScoped<AdaptiveEvaluationPipeline>();
        services.AddScoped<IGradeFusionStrategy, AdaptiveGradeFusion>();
        services.AddScoped<IRiskEstimator, HeuristicRiskEstimator>();
        foreach (string method in GradingStrategies.All)
        {
            services.AddScoped<IEvaluationPipeline>(sp => new OpenAnswerEvaluationPipeline(
                sp.GetServices<IGradingEvidenceProvider>(),
                method == GradingStrategies.LegacyHybrid
                    ? sp.GetRequiredService<IGradeFusionStrategy>()
                    : new ComparativeGradeFusion(method),
                sp.GetRequiredService<IRiskEstimator>(),
                sp.GetRequiredService<ILogger<OpenAnswerEvaluationPipeline>>(),
                sp.GetRequiredService<IValidator<EvaluationValidationInput>>(), method));
        }
        services.AddScoped<EvaluationDispatcher>();
        return services;
    }
}
