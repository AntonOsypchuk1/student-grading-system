using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.PromptTemplates.Handlebars;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;

namespace SemanticAnalysis.Service.Prompts;

public sealed class SemanticKernelPromptRunner(
    ISemanticKernelFactory kernels,
    IHostEnvironment environment,
    ILogger<SemanticKernelPromptRunner> logger) : IStructuredPromptRunner
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        };

    public async Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
    {
        if (prompt is not ("EvaluateRubric" or "RepairRubricEvidence" or "GenerateSummary"))
        {
            throw new ArgumentException("Unknown prompt.", nameof(prompt));
        }
        
        var runtime = kernels.Create();
        var yaml = await File.ReadAllTextAsync(
            Path.Combine(environment.ContentRootPath, "Prompts", prompt + ".prompt.yaml"),
            cancellationToken);
        var function = runtime.Kernel.CreateFunctionFromPromptYaml(yaml, new HandlebarsPromptTemplateFactory());
        
        var arguments = new KernelArguments(runtime.ExecutionSettings)
        {
            ["InputJson"] = JsonSerializer.Serialize(input, JsonOptions),
            ["Language"] = kernels.Language is "ua" or "uk" ? "Ukrainian" : "English"
        };
        
        for (var attempt = 0; attempt < 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string? rawResponse = null;

            try
            {
                var response = await function.InvokeAsync(
                    runtime.Kernel,
                    arguments,
                    cancellationToken);

                rawResponse = response.GetValue<string>();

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
                    "Response length: {Length}. " +
                    "JSON path: {Path}. " +
                    "Line: {Line}. " +
                    "Byte position: {Position}.",
                    prompt,
                    attempt + 1,
                    rawResponse?.Length ?? 0,
                    ex.Path,
                    ex.LineNumber,
                    ex.BytePositionInLine);

                if (attempt == 1)
                {
                    throw;
                }
            }
        }

        throw new InvalidOperationException(
            "Prompt execution completed without a result.");
    }
}
