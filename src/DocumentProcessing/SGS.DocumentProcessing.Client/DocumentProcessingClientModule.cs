using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.DocumentProcessing.Client;

public static class DocumentProcessingClientModule
{
    public static void AddDocumentProcessingClient(this IServiceCollection services, IConfiguration configuration)
    {
        string? url = configuration["DocumentProcessingService:Url"];
        string? apiKey = configuration["DocumentProcessingService:ApiKey"];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(endpoint.Host) || !string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment) ||
            string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Configure an HTTPS DocumentProcessingService:Url and API key.");
        }

        services.AddGrpcClient<DocumentProcessingRpc.DocumentProcessingRpcClient>(options => options.Address = endpoint)
            .ConfigureChannel(options =>
            {
                options.MaxSendMessageSize = DocumentTransferLimits.MaxFrameMessageBytes;
                options.MaxReceiveMessageSize = DocumentTransferLimits.MaxSnapshotMessageBytes;
            })
            .AddCallCredentials((context, metadata, serviceProvider) =>
            {
                metadata.Add("x-api-key", apiKey);
                return Task.CompletedTask;
            });
        services.AddScoped<IDocumentProcessingClient, DocumentProcessingClient>();
    }
}
