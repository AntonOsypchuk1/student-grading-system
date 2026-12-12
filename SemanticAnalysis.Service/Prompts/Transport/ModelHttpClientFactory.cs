namespace SemanticAnalysis.Service.Prompts.Transport;

public sealed class ModelHttpClientFactory(
    IHttpClientFactory clients,
    IHttpMessageHandlerFactory handlers,
    AtomicModelCalls atomicCalls)
{
    internal const string StandardClientName = "GradingModel";
    internal const string ControlledClientName = "PageGradingModel";
    internal const int StandardTimeoutSeconds = 60;
    internal const int ControlledTimeoutSeconds = 180;

    public HttpClient CreatePromptClient()
    {
        if (atomicCalls.Current is null)
        {
            return clients.CreateClient(StandardClientName);
        }

        // The named pool owns the inner handler. Only the per-invocation wrapper is disposed.
        var handler = new AtomicOpenRouterHandler(handlers.CreateHandler(ControlledClientName), atomicCalls);
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(ControlledTimeoutSeconds)
        };

        try
        {
            atomicCalls.OwnClient(client);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
