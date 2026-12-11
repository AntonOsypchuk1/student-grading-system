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
using System.Security.Cryptography;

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
        if (prompt is not ("EvaluateRubric" or "RepairRubricEvidence" or "EvaluateGroundedRubric" or "GenerateSummary" or "EvaluateAtomicRubric" or "VerifyAtomicRubric" or "VerifyAtomicRubricCompact"))
        {
            throw new ArgumentException("Unknown prompt.", nameof(prompt));
        }
        
        bool isAtomic = prompt is "EvaluateAtomicRubric" or "VerifyAtomicRubric" or "VerifyAtomicRubricCompact";
        using var invocation = isAtomic ? atomicCalls?.Begin(prompt) : null;
        var runtime = kernels.Create();
        string yamlPath = Path.Combine(environment.ContentRootPath, "Prompts", prompt + ".prompt.yaml");
        byte[] yamlBytes = await File.ReadAllBytesAsync(yamlPath, cancellationToken);
        // Match the BOM handling of File.ReadAllTextAsync for the existing YAML files.
        using var yamlReader = new StreamReader(new MemoryStream(yamlBytes), detectEncodingFromByteOrderMarks: true);
        string yaml = await yamlReader.ReadToEndAsync(cancellationToken);
        if (invocation is not null && atomicCalls?.Current is { } call)
        {
            call.PromptSha256 = Convert.ToHexString(SHA256.HashData(yamlBytes)).ToLowerInvariant();
        }

        var function = runtime.Kernel.CreateFunctionFromPromptYaml(yaml, new HandlebarsPromptTemplateFactory());
        
        var arguments = new KernelArguments(runtime.ExecutionSettings)
        {
            ["InputJson"] = JsonSerializer.Serialize(input, JsonOptions),
            ["Language"] = kernels.Language is "ua" or "uk" ? "Ukrainian" : "English"
        };
        
        // Atomic evaluation is budgeted as a single application-level invocation.
        int maxAttempts = isAtomic ? 1 : 2;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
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

                if (isAtomic &&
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

                if (attempt + 1 == maxAttempts)
                {
                    throw;
                }
            }
        }

        throw new InvalidOperationException(
            "Prompt execution completed without a result.");
    }
}
