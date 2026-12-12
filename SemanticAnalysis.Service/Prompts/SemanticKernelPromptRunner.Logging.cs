using Microsoft.Extensions.Logging;

namespace SemanticAnalysis.Service.Prompts;

public sealed partial class SemanticKernelPromptRunner
{
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Model response: {Prompt} attempt={Attempt} id={ResponseId} finish={FinishReason} " +
                  "input={InputTokens} output={OutputTokens} reasoning={ReasoningTokens} " +
                  "chars={Characters} ms={ElapsedMs}")]
    private static partial void LogModelResponse(ILogger logger, string prompt, int attempt, string? responseId,
        string? finishReason, int? inputTokens, int? outputTokens, int? reasoningTokens, int characters, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Model output: {ResponseId} {Content}")]
    private static partial void LogModelOutput(ILogger logger, string? responseId, string? content);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Invalid JSON for {Prompt}. " +
                  "Attempt: {Attempt}. " +
                  "Response ID: {ResponseId}. Finish reason: {FinishReason}. " +
                  "Response length: {Length}. " +
                  "JSON path: {Path}. " +
                  "Line: {Line}. " +
                  "Byte position: {Position}.")]
    private static partial void LogInvalidJson(ILogger logger, string prompt, int attempt, string? responseId,
        string? finishReason, int length, string? path, long? line, long? position);
}
