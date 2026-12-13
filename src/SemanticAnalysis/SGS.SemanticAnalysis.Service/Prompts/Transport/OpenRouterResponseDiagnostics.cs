using System.Text.Json;
using SemanticAnalysis.Service.Protos;

namespace SemanticAnalysis.Service.Prompts.Transport;

// Parse shared response fields without deciding whether a transport may accept the response.
internal static class OpenRouterResponseDiagnostics
{
    public static void ReadIdentity(JsonElement root, ModelCallDiagnostics call)
    {
        call.ResponseId = StringProperty(root, "id") ?? "";
        call.Model = StringProperty(root, "model") ?? "";
        call.Provider = StringProperty(root, "provider") ?? "";
    }

    public static void ReadUsage(JsonElement root, ModelCallDiagnostics call, bool allowNegativeTokenCounts)
    {
        var usage = Property(root, "usage");
        // Preserve the historical page/atomic token-count handling and protobuf field presence.
        if (IntProperty(usage, "prompt_tokens") is int input && (allowNegativeTokenCounts || input >= 0))
        {
            call.PromptTokens = input;
        }

        if (IntProperty(usage, "completion_tokens") is int output && (allowNegativeTokenCounts || output >= 0))
        {
            call.CompletionTokens = output;
        }

        if (IntProperty(usage, "total_tokens") is int total && (allowNegativeTokenCounts || total >= 0))
        {
            call.TotalTokens = total;
        }

        if (NumberProperty(usage, "cost") is double cost && cost >= 0)
        {
            call.CostUsd = cost;
        }
    }

    public static JsonElement ReadCompletion(JsonElement choice, ModelCallDiagnostics call,
        string expectedModel, string expectedProvider)
    {
        var message = Property(choice, "message");
        call.FinishReason = StringProperty(choice, "finish_reason") ?? "";
        call.RawOutput = StringProperty(message, "content") ?? "";
        var annotations = Property(message, "annotations");
        call.FileAnnotationCount = annotations.ValueKind == JsonValueKind.Array
            ? annotations.EnumerateArray().Count(annotation => StringProperty(annotation, "type") == "file") : 0;
        call.TransportComparable = string.Equals(call.Provider, expectedProvider, StringComparison.OrdinalIgnoreCase) &&
            (call.Model == expectedModel || call.Model.StartsWith(expectedModel + "-", StringComparison.Ordinal)) &&
            call.FileAnnotationCount == 0;
        return message;
    }

    public static JsonElement Property(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;

    public static string? StringProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static int? IntProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int number) ? number : null;

    public static double? NumberProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null;
}
