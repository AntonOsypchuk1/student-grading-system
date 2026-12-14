using SGS.DocumentProcessing;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Service.Extraction;
using SGS.DocumentProcessing.Service.Interceptors;
using SGS.DocumentProcessing.Service.Services;
using SGS.DocumentProcessing.Service.Storage;

var builder = WebApplication.CreateBuilder(args);
// Allow a full 32 MiB upload plus protobuf/gRPC framing on Kestrel, whose
// default request body limit is smaller. The store still enforces payload bytes.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 40L * 1024 * 1024);
builder.Services.AddGrpc(options =>
{
    options.MaxReceiveMessageSize = DocumentTransferLimits.MaxFrameMessageBytes;
    options.MaxSendMessageSize = DocumentTransferLimits.MaxSnapshotMessageBytes;
    options.Interceptors.Add<ApiKeyInterceptor>();
});
builder.Services.AddDocumentProcessing(builder.Configuration);
builder.Services.AddSingleton<DiskDocumentStore>();
builder.Services.AddSingleton<ExtractionProfile>();

var app = builder.Build();
if (string.IsNullOrWhiteSpace(app.Configuration["Auth:ApiKey"]))
{
    throw new InvalidOperationException("Configure Auth:ApiKey before starting DocumentProcessing.");
}
// Fail at startup if the private volume cannot be opened or the profile is invalid.
_ = app.Services.GetRequiredService<DiskDocumentStore>();
_ = app.Services.GetRequiredService<ExtractionProfile>();
_ = app.Services.GetRequiredService<IDocumentProcessor>();
app.MapGrpcService<DocumentProcessingGrpcService>();
app.MapGet("/", () => "SGS document processing service. Use a gRPC client.");
// These probes are internal and never invoke extraction or a model.
app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", () => Results.Ok());
app.Run();

public partial class Program;
