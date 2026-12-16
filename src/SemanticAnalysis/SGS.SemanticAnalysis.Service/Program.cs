using SemanticAnalysis.Service.Evaluation;
using SemanticAnalysis.Service.Interceptors;
using SemanticAnalysis.Service.Services;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Validation;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddGrpc(options => options.Interceptors.Add<ApiKeyInterceptor>());
builder.Services.Configure<SemanticKernelSettings>(builder.Configuration.GetSection("SemanticKernelSettings"));
builder.Services.AddOptions<EvaluationInputSettings>()
    .BindConfiguration(EvaluationInputSettings.SectionName)
    .Validate(settings => settings.MaxQuestionCharacters > 0 && settings.MaxDocumentCharacters > 0 &&
        settings.MaxCriteria > 0 && settings.MaxAtomicItems > 0, "Evaluation input limits must be positive.")
    .ValidateOnStart();
builder.Services.AddEvaluation(
    includeLegacyStrategies: builder.Configuration.GetValue<bool>("Research:EnableLegacyEvaluation"));
builder.Services.AddSemanticValidation();
var app = builder.Build();
app.MapGrpcService<SemanticAnalysisService>();
app.MapGet("/", () => "SGS semantic evaluation service. Use a gRPC client.");
// These probes are internal and never invoke extraction or a model.
app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", () => Results.Ok());
app.Run();

public partial class Program;
