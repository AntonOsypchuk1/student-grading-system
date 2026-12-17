using System.Diagnostics.CodeAnalysis;
using Grpc.Core;
using Grpc.Net.Client;
using SemanticAnalysis.Service.Protos;

namespace SGS.Experiments.Execution;

public sealed class ExperimentGrpcClient : IDisposable
{
    private readonly GrpcChannel _channel;
    private readonly SemanticAnalysisService.SemanticAnalysisServiceClient _client;
    private readonly string _apiKey;
    private readonly int _timeoutSeconds;
    private readonly string? _language;

    public ExperimentGrpcClient(Uri endpoint, string apiKey, int timeoutSeconds, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!IsAllowedEndpoint(endpoint))
        {
            throw new ArgumentException("Use HTTPS or HTTP on loopback for the semantic service.", nameof(endpoint));
        }

        _channel = GrpcChannel.ForAddress(endpoint);
        _client = new SemanticAnalysisService.SemanticAnalysisServiceClient(_channel);
        _apiKey = apiKey;
        _timeoutSeconds = timeoutSeconds;
        _language = language is null ? null : SGS.Grading.EvaluationLanguage.Normalize(language);
    }

    public static bool TryValidateEndpoint(string serviceUrl, [NotNullWhen(true)] out Uri? endpoint)
    {
        if (Uri.TryCreate(serviceUrl, UriKind.Absolute, out var uri) && IsAllowedEndpoint(uri))
        {
            endpoint = uri;
            return true;
        }

        endpoint = null;
        return false;
    }

    public async Task<EvaluateDocumentResponse> EvaluateDocumentAsync(EvaluateDocumentRequest request,
        CancellationToken cancellationToken)
    {
        if (_language is not null) request.ExpectedLanguage = _language;
        return await _client.EvaluateDocumentAsync(request, CreateCallOptions(cancellationToken));
    }

    public async Task<AtomicDocumentResponse> EvaluateAtomicDocumentAsync(AtomicDocumentRequest request,
        CancellationToken cancellationToken)
    {
        if (_language is not null) request.ExpectedLanguage = _language;
        return await _client.EvaluateAtomicDocumentAsync(request, CreateCallOptions(cancellationToken));
    }

    private CallOptions CreateCallOptions(CancellationToken cancellationToken) => new(
        headers: new Metadata { { "x-api-key", _apiKey } },
        deadline: DateTime.UtcNow.AddSeconds(_timeoutSeconds),
        cancellationToken: cancellationToken);

    private static bool IsAllowedEndpoint(Uri uri) =>
        uri.IsAbsoluteUri &&
        (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)) &&
        string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    public void Dispose() => _channel.Dispose();
}
