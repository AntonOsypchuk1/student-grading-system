using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Transport;

namespace SemanticAnalysis.Service.Prompts;

public static class PromptModule
{
    public static void AddPromptInfrastructure(this IServiceCollection services)
    {
        services.AddHttpClient(ModelHttpClientFactory.StandardClientName,
            client => client.Timeout = TimeSpan.FromSeconds(ModelHttpClientFactory.StandardTimeoutSeconds));
        services.AddHttpClient(ModelHttpClientFactory.ControlledClientName,
            client => client.Timeout = TimeSpan.FromSeconds(ModelHttpClientFactory.ControlledTimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.AddScoped<AtomicModelCalls>();
        services.AddScoped<ModelHttpClientFactory>();
        services.AddScoped<ISemanticKernelFactory, SemanticKernelFactory>();
        services.AddScoped<IStructuredPromptRunner, SemanticKernelPromptRunner>();
    }
}
