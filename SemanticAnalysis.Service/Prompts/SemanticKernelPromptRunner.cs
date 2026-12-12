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

namespace SemanticAnalysis.Service.Prompts;

public sealed class SemanticKernelPromptRunner(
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
        using var invocation = definition.IsAtomic ? atomicCalls?.Begin(prompt) : null;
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
            ["Language"] = kernels.Language is "ua" or "uk" ? "Ukrainian" : "English"
        };

        return await ExecuteAsync<T>(definition, runtime, function, arguments, cancellationToken);
    }

    private async Task<PromptOutput<T>> ExecuteAsync<T>(PromptDefinition definition, SemanticKernelRuntime runtime,
        KernelFunction function, KernelArguments arguments, CancellationToken cancellationToken)
    {
        string prompt = definition.Name;
        for (int attempt = 0; attempt < definition.MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string? rawResponse = null;
            string? finishReason = null;
            string? responseId = null;
            var watch = Stopwatch.StartNew();

            try
            {
                var response = await function.InvokeAsync(
                    runtime.Kernel,
                    arguments,
                    cancellationToken);

                rawResponse = response.GetValue<string>();
                var metadata = response.Metadata;
                var usage = metadata?.GetValueOrDefault("Usage") as ChatTokenUsage;
                finishReason = metadata?.GetValueOrDefault("FinishReason")?.ToString();
                responseId = metadata?.GetValueOrDefault("Id")?.ToString();
                logger.LogInformation(
                    "Model response: {Prompt} attempt={Attempt} id={ResponseId} finish={FinishReason} input={InputTokens} output={OutputTokens} reasoning={ReasoningTokens} chars={Characters} ms={ElapsedMs}",
                    prompt, attempt + 1, responseId, finishReason, usage?.InputTokenCount, usage?.OutputTokenCount,
                    usage?.OutputTokenDetails?.ReasoningTokenCount, rawResponse?.Length ?? 0, watch.ElapsedMilliseconds);

                // Optional local debugging; output can include student evidence.
                if (environment.IsDevelopment() && logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug("Model output: {ResponseId} {Content}", responseId, rawResponse);
                }

                if (definition.IsAtomic &&
                    string.Equals(finishReason, "Length", StringComparison.OrdinalIgnoreCase))
                {
                    throw new PromptOutputLimitException(prompt);
                }

                var value = JsonSerializer.Deserialize<T>(
                                rawResponse ?? string.Empty,
                                JsonOptions)
                            ?? throw new JsonException("The model returned null.");

                return new(value, attempt > 0);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(
                    "Invalid JSON for {Prompt}. " +
                    "Attempt: {Attempt}. " +
                    "Response ID: {ResponseId}. Finish reason: {FinishReason}. " +
                    "Response length: {Length}. " +
                    "JSON path: {Path}. " +
                    "Line: {Line}. " +
                    "Byte position: {Position}.",
                    prompt,
                    attempt + 1,
                    responseId,
                    finishReason,
                    rawResponse?.Length ?? 0,
                    ex.Path,
                    ex.LineNumber,
                    ex.BytePositionInLine);

                // Repeating the same request does not resolve an exhausted output budget.
                if (string.Equals(finishReason, "Length", StringComparison.OrdinalIgnoreCase))
                {
                    throw new PromptOutputLimitException(prompt);
                }

                if (attempt + 1 == definition.MaxAttempts)
                {
                    throw;
                }
            }
        }

        throw new InvalidOperationException(
            "Prompt execution completed without a result.");
    }
}
