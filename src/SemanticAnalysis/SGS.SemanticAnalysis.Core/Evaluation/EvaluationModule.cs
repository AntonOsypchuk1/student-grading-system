using FluentValidation;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Prompts;
using SGS.Grading;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Validation;

namespace SemanticAnalysis.Service.Evaluation;

public static class EvaluationModule
{
    public static IServiceCollection AddEvaluation(this IServiceCollection services, bool includeLegacyStrategies = false)
    {
        services.AddPromptInfrastructure();
        services.AddScoped<PageModelCall>();
        // Historical strategies are available only for explicitly requested research runs.
        if (includeLegacyStrategies)
        {
            services.AddScoped<LlmRubricEvidenceProvider>();
            services.AddScoped<IGradingEvidenceProvider>(sp => sp.GetRequiredService<LlmRubricEvidenceProvider>());
            services.AddScoped<IGradingEvidenceProvider, LexicalConceptEvidenceProvider>();
            services.AddScoped<IGradingEvidenceProvider, CriterionWiseLlmEvidenceProvider>();
            services.AddScoped<IGradingEvidenceProvider, GroundedRubricEvidenceProvider>();
            services.AddScoped<IGradeFusionStrategy, AdaptiveGradeFusion>();
        }
        services.AddScoped<IGradingEvidenceProvider, PageRubricEvidenceProvider>();
        services.AddScoped<AtomicEvidenceProvider>();
        services.AddScoped<AtomicRubricScorer>();
        services.AddScoped<CreditRiskEstimator>();
        services.AddScoped<AdaptiveVerificationPolicy>();
        services.AddScoped<AtomicEvidenceVerifier>();
        services.AddScoped<AdaptiveEvaluationPipeline>();
        services.AddScoped<IRiskEstimator, HeuristicRiskEstimator>();
        IReadOnlyList<string> methods = includeLegacyStrategies
            ? GradingStrategies.All
            : [GradingStrategies.PageEvidence];
        foreach (string method in methods)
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
