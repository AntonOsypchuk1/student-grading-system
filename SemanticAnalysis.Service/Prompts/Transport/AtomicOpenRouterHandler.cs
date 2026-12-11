using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Protos;

namespace SemanticAnalysis.Service.Prompts.Transport;

// Wrap the existing pooled HTTP handler for a single controlled SK invocation. The pool owns its lifetime.
public sealed class AtomicOpenRouterHandler(HttpMessageHandler inner, AtomicModelCalls calls) : HttpMessageHandler
{
    private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var invocation = calls.Current ?? throw new InvalidOperationException("No atomic prompt invocation.");
        var call = invocation.Diagnostics;
        // The SDK must not turn one budgeted invocation into additional HTTP requests.
        if (call.Requests != 0)
        {
            throw new InvalidOperationException("Atomic HTTP retry blocked by experiment budget.");
        }

        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsoluteUri != "https://openrouter.ai/api/v1/chat/completions" || request.Content is null)
        {
            throw new InvalidOperationException("Unexpected atomic completion endpoint.");
        }

        var body = JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken)) as JsonObject
                   ?? throw new InvalidDataException("Expected an OpenRouter JSON request.");
        if (body["model"]?.GetValue<string>() != calls.ExpectedModel || body["stream"]?.GetValue<bool>() == true)
        {
            throw new InvalidDataException("Unexpected model or streaming request.");
        }

        body["temperature"] = 0;
        body.Remove("max_completion_tokens");
        body["max_tokens"] = calls.MaxTokens;
        body["response_format"] = new JsonObject { ["type"] = "json_object" };
        body["usage"] = new JsonObject { ["include"] = true };
        body["provider"] = new JsonObject
        {
            ["only"] = new JsonArray(JsonValue.Create(calls.ExpectedProvider)),
            ["allow_fallbacks"] = false, ["require_parameters"] = true
        };
        var oldContent = request.Content;
        request.Content = JsonContent.Create(body);
        oldContent.Dispose();

        call.Requests = 1;
        var watch = Stopwatch.StartNew();
        HttpResponseMessage? response = null;
        try
        {
            response = await _inner.SendAsync(request, cancellationToken);
            call.HttpStatus = (int)response.StatusCode;
            string payload = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // Some error envelopes include billed usage; absent values stay absent.
                try { using var error = JsonDocument.Parse(payload); ReadUsage(error.RootElement, call); }
                catch (JsonException) { }
                return response;
            }
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            ReadUsage(root, call);
            call.ResponseId = Text(root, "id");
            call.Model = Text(root, "model");
            call.Provider = Text(root, "provider");
            var choices = Property(root, "choices");
            if (Property(root, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
            {
                throw new InvalidDataException("Invalid atomic completion envelope.");
            }

            var choice = choices[0];
            var message = Property(choice, "message");
            call.FinishReason = Text(choice, "finish_reason");
            call.RawOutput = Text(message, "content");
            var annotations = Property(message, "annotations");
            call.FileAnnotationCount = annotations.ValueKind == JsonValueKind.Array
                ? annotations.EnumerateArray().Count(a => Text(a, "type") == "file") : 0;
            call.TransportComparable = string.Equals(call.Provider, calls.ExpectedProvider, StringComparison.OrdinalIgnoreCase) &&
                (call.Model == calls.ExpectedModel || call.Model.StartsWith(calls.ExpectedModel + "-", StringComparison.Ordinal)) &&
                call.FileAnnotationCount == 0;
            if (!call.TransportComparable)
            {
                throw new InvalidDataException("Atomic model/provider routing mismatch.");
            }

            if (call.FinishReason == "length")
            {
                throw new PromptOutputLimitException(invocation.Prompt);
            }

            if (call.FinishReason != "stop" || string.IsNullOrWhiteSpace(call.RawOutput) || !string.IsNullOrEmpty(Text(message, "refusal")))
            {
                throw new InvalidDataException("Incomplete or refused atomic output.");
            }

            // ReadAsStringAsync buffers content; the existing SK connector still parses the same response.
            return response;
        }
        catch
        {
            response?.Dispose();
            throw;
        }
        finally { call.LatencyMs = watch.Elapsed.TotalMilliseconds; }
    }

    private static void ReadUsage(JsonElement root, ModelCallDiagnostics call)
    {
        var usage = Property(root, "usage");
        if (Integer(usage, "prompt_tokens") is int input)
        {
            call.PromptTokens = input;
        }

        if (Integer(usage, "completion_tokens") is int output)
        {
            call.CompletionTokens = output;
        }

        if (Integer(usage, "total_tokens") is int total)
        {
            call.TotalTokens = total;
        }

        var cost = Property(usage, "cost");
        if (cost.ValueKind == JsonValueKind.Number && cost.TryGetDouble(out double dollars) && double.IsFinite(dollars) && dollars >= 0)
        {
            call.CostUsd = dollars;
        }
    }

    private static JsonElement Property(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;
    private static string Text(JsonElement node, string name) => Property(node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? "" : "";
    private static int? Integer(JsonElement node, string name) => Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int n) && n >= 0 ? n : null;
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
