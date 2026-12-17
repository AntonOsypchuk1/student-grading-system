using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Prompts;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Evaluation.Pipelines;

namespace SemanticAnalysis.Service.Evaluation;

public static class EvaluationModule
{
    public static IServiceCollection AddEvaluation(this IServiceCollection services)
    {
        services.AddPromptInfrastructure();
        services.AddScoped<PageModelCall>();
        services.AddScoped<IGradingEvidenceProvider, PageRubricEvidenceProvider>();
        services.AddScoped<PageEvaluationPipeline>();
        services.AddScoped<AtomicEvidenceProvider>();
        services.AddScoped<AtomicRubricScorer>();
        services.AddScoped<CreditRiskEstimator>();
        services.AddScoped<AdaptiveVerificationPolicy>();
        services.AddScoped<AtomicEvidenceVerifier>();
        services.AddScoped<AdaptiveEvaluationPipeline>();
        return services;
    }
}
