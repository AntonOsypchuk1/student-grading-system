using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Prompts;
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Settings;

namespace SGS.SemanticAnalysisTests;

public sealed class ModelHttpClientFactoryTests
{
    [Fact]
    public void StandardPromptUsesNamedClientWithoutAtomicHandler()
    {
        using var handler = new TrackingHandler();
        var clients = new RecordingClientFactory(handler);
        var factory = new ModelHttpClientFactory(clients, clients, new AtomicModelCalls());

        using var client = factory.CreatePromptClient();

        Assert.Same(clients.LastClient, client);
        Assert.Equal("GradingModel", Assert.Single(clients.ClientNames));
        Assert.Empty(clients.HandlerNames);
    }

    [Fact]
    public void NamedClientsPreserveRegisteredTimeouts()
    {
        var services = new ServiceCollection();
        services.AddPromptInfrastructure();
        using var provider = services.BuildServiceProvider();
        var clients = provider.GetRequiredService<IHttpClientFactory>();

        using var standard = clients.CreateClient("GradingModel");
        using var controlled = clients.CreateClient("PageGradingModel");

        Assert.Equal(TimeSpan.FromSeconds(60), standard.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(180), controlled.Timeout);
    }

    [Fact]
    public async Task AtomicInvocationOwnsWrapperWithoutDisposingPooledHandler()
    {
        using var handler = new TrackingHandler();
        var clients = new RecordingClientFactory(handler);
        var calls = ConfiguredCalls();
        var factory = new ModelHttpClientFactory(clients, clients, calls);
        HttpClient client;

        using (calls.Begin("EvaluateAtomicRubric"))
        {
            client = factory.CreatePromptClient();
            Assert.Equal(TimeSpan.FromSeconds(180), client.Timeout);
            Assert.Equal("PageGradingModel", Assert.Single(clients.HandlerNames));
            Assert.Empty(clients.ClientNames);

            Assert.Throws<InvalidOperationException>(() => factory.CreatePromptClient());
            Assert.False(handler.Disposed);
        }

        Assert.Null(calls.Current);
        Assert.False(handler.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetAsync("https://model.invalid"));

        // A second, distinct invocation gets a fresh wrapper over the same handler pool.
        using (calls.Begin("VerifyAtomicRubric"))
        {
            var next = factory.CreatePromptClient();
            Assert.NotSame(client, next);
        }

        Assert.Equal(2, calls.Calls.Count);
        Assert.False(handler.Disposed);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public void PromptClientFactorySharesInvocationStateWithScopedCollector()
    {
        var services = new ServiceCollection();
        services.AddPromptInfrastructure();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var calls = scope.ServiceProvider.GetRequiredService<AtomicModelCalls>();
        var factory = scope.ServiceProvider.GetRequiredService<ModelHttpClientFactory>();

        Configure(calls);
        using (calls.Begin("EvaluateAtomicRubric"))
        {
            var client = factory.CreatePromptClient();
            Assert.Equal(TimeSpan.FromSeconds(180), client.Timeout);
        }
    }

    private static AtomicModelCalls ConfiguredCalls()
    {
        var calls = new AtomicModelCalls();
        Configure(calls);
        return calls;
    }

    private static void Configure(AtomicModelCalls calls) => calls.Configure("test-model", "openai", 4096,
        new SemanticKernelSettings
        {
            Provider = ModelProvider.OpenRouter,
            OpenRouter = new ModelProviderSettings
            {
                Model = "test-model", Endpoint = "https://openrouter.ai/api/v1", ApiKey = "test-only-key",
                MaxTokens = 4096, RequireJsonObject = true
            }
        });

    private sealed class RecordingClientFactory(HttpMessageHandler handler) : IHttpClientFactory, IHttpMessageHandlerFactory
    {
        public List<string> ClientNames { get; } = [];
        public List<string> HandlerNames { get; } = [];
        public HttpClient? LastClient { get; private set; }

        public HttpClient CreateClient(string name)
        {
            ClientNames.Add(name);
            return LastClient = new HttpClient(handler, disposeHandler: false);
        }

        public HttpMessageHandler CreateHandler(string name)
        {
            HandlerNames.Add(name);
            return handler;
        }
    }

    private sealed class TrackingHandler : HttpMessageHandler
    {
        public bool Disposed { get; private set; }
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
