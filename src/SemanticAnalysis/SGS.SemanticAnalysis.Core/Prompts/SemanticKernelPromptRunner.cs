using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.PromptTemplates.Handlebars;
using OpenAI.Chat;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Prompts.Transport;
using SGS.Grading;

namespace SemanticAnalysis.Service.Prompts;

public sealed partial class SemanticKernelPromptRunner(
    ISemanticKernelFactory kernels,
    IHostEnvironment environment,
    ILogger<SemanticKernelPromptRunner> logger,
    AtomicModelCalls? atomicCalls = null) : IStructuredPromptRunner
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        };

    public async Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
    {
        var definition = PromptDefinition.Resolve(prompt);
        using var invocation = atomicCalls?.Begin(prompt);
        var runtime = kernels.Create();
        var template = await PromptTemplateLoader.LoadAsync(environment.ContentRootPath, definition, cancellationToken);
        if (invocation is not null && atomicCalls?.Current is { } call)
        {
            call.PromptSha256 = template.ComputeSha256();
        }

        var function = runtime.Kernel.CreateFunctionFromPromptYaml(template.Yaml, new HandlebarsPromptTemplateFactory());
        var arguments = new KernelArguments(runtime.ExecutionSettings)
        {
            ["InputJson"] = JsonSerializer.Serialize(input, JsonOptions),
            ["Language"] = EvaluationLanguage.Normalize(kernels.Language) == "uk" ? "Ukrainian" : "English"
        };

        // Atomic evaluation has exactly one application-level invocation per prompt.
        cancellationToken.ThrowIfCancellationRequested();
        string? rawResponse = null;
        string? finishReason = null;
        string? responseId = null;
        var watch = Stopwatch.StartNew();
        try
        {
            var response = await function.InvokeAsync(runtime.Kernel, arguments, cancellationToken);
            rawResponse = response.GetValue<string>();
            var metadata = response.Metadata;
            var usage = metadata?.GetValueOrDefault("Usage") as ChatTokenUsage;
            finishReason = metadata?.GetValueOrDefault("FinishReason")?.ToString();
            responseId = metadata?.GetValueOrDefault("Id")?.ToString();
            LogModelResponse(logger, prompt, 1, responseId, finishReason,
                usage?.InputTokenCount, usage?.OutputTokenCount, usage?.OutputTokenDetails?.ReasoningTokenCount,
                rawResponse?.Length ?? 0, watch.ElapsedMilliseconds);

            if (environment.IsDevelopment() && logger.IsEnabled(LogLevel.Debug))
            {
                LogModelOutput(logger, responseId, rawResponse);
            }
            if (string.Equals(finishReason, "Length", StringComparison.OrdinalIgnoreCase))
            {
                throw new PromptOutputLimitException(prompt);
            }

            var value = JsonSerializer.Deserialize<T>(rawResponse ?? string.Empty, JsonOptions)
                ?? throw new JsonException("The model returned null.");
            return new(value, false);
        }
        catch (JsonException ex)
        {
            LogInvalidJson(logger, prompt, 1, responseId, finishReason,
                rawResponse?.Length ?? 0, ex.Path, ex.LineNumber, ex.BytePositionInLine);
            if (string.Equals(finishReason, "Length", StringComparison.OrdinalIgnoreCase))
            {
                throw new PromptOutputLimitException(prompt);
            }
            throw;
        }
    }
}
