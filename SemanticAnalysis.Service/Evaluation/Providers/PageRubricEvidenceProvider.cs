using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Settings;
using SGS.Grading;

namespace SemanticAnalysis.Service.Evaluation.Providers;

// Scoped to a single authenticated evaluation RPC; diagnostics survive provider validation failure.
public sealed class PageModelCall
{
    public ModelCallDiagnostics? Value { get; set; }
}

// The same provider evaluates both modalities. Direct HTTP is intentional: the OpenRouter
// file-parser plugin and file content part must be preserved on the wire in both-arm research.
public sealed class PageRubricEvidenceProvider(
    IHttpClientFactory clients, IOptions<SemanticKernelSettings> settings,
    PageModelCall diagnostics) : IGradingEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public string Source => GradingStrategies.PageSource;

    public async Task<EvidenceBatch> CollectAsync(EvaluationRequest request, CancellationToken cancellationToken)
    {
        var config = settings.Value.OpenRouter;
        // Do not silently call a different or paid model when the service is configured for another experiment.
        if (settings.Value.Provider != ModelProvider.OpenRouter || config.Model != PageInputContract.Model ||
            config.MaxTokens != PageInputContract.MaxTokens || !config.RequireJsonObject ||
            string.IsNullOrWhiteSpace(config.ApiKey) ||
            config.Endpoint?.TrimEnd('/') != "https://openrouter.ai/api/v1")
        {
            throw new InvalidOperationException("Configure OpenRouter GPT-4.1 Mini with MaxTokens=4096 and JSON mode for compare-input.");
        }

        var rubric = new
        {
            question = request.Question, pageCount = request.PageCount, maxScore = request.MaxScore,
            criteria = request.Criteria.Select(c => new { id = c.Id, description = c.Description, maxScore = c.MaxScore, weight = c.Weight })
        };
        var content = new List<object> { new { type = "text", text = JsonSerializer.Serialize(rubric, JsonOptions) } };
        var body = new Dictionary<string, object>
        {
            ["model"] = PageInputContract.Model,
            ["temperature"] = 0,
            ["max_tokens"] = PageInputContract.MaxTokens,
            ["response_format"] = new { type = "json_object" },
            ["usage"] = new { include = true },
            ["provider"] = new { only = new[] { PageInputContract.Provider }, allow_fallbacks = false, require_parameters = true },
            ["messages"] = new object[] { new { role = "system", content = PageInputContract.Prompt }, new { role = "user", content } }
        };
        if (request.PdfContent is { Length: > 0 } pdf)
        {
            content.Add(new { type = "file", file = new { filename = "submission.pdf", file_data = "data:application/pdf;base64," + Convert.ToBase64String(pdf) } });
            body["plugins"] = new[] { new { id = "file-parser", pdf = new { engine = "native" } } };
        }
        else
        {
            content.Add(new { type = "text", text = request.DocumentText });
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions")
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        message.Headers.TryAddWithoutValidation("X-Title", "SGS .NET PDF Input Comparison");
        using var client = clients.CreateClient("PageGradingModel");
        var call = new ModelCallDiagnostics { RequestedModel = PageInputContract.Model, Requests = 1 };
        diagnostics.Value = call;
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(message, cancellationToken);
            call.HttpStatus = (int)response.StatusCode;
            string payload = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("OpenRouter request failed.", null, response.StatusCode);
            }

            using var envelope = JsonDocument.Parse(payload);
            var root = envelope.RootElement;
            call.ResponseId = StringProperty(root, "id") ?? "";
            call.Model = StringProperty(root, "model") ?? "";
            call.Provider = StringProperty(root, "provider") ?? "";
            var usage = Property(root, "usage");
            if (IntProperty(usage, "prompt_tokens") is int input)
            {
                call.PromptTokens = input;
            }

            if (IntProperty(usage, "completion_tokens") is int output)
            {
                call.CompletionTokens = output;
            }

            if (IntProperty(usage, "total_tokens") is int total)
            {
                call.TotalTokens = total;
            }

            if (NumberProperty(usage, "cost") is double cost && cost >= 0)
            {
                call.CostUsd = cost;
            }

            if (Property(root, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                throw new InvalidDataException("OpenRouter returned an error envelope.");
            }

            var choices = Property(root, "choices");
            if (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
            {
                throw new InvalidDataException("Expected one completion choice.");
            }

            var choice = choices[0];
            var completion = Property(choice, "message");
            call.FinishReason = StringProperty(choice, "finish_reason") ?? "";
            call.RawOutput = StringProperty(completion, "content") ?? "";
            var annotations = Property(completion, "annotations");
            call.FileAnnotationCount = annotations.ValueKind == JsonValueKind.Array
                ? annotations.EnumerateArray().Count(a => StringProperty(a, "type") == "file") : 0;
            call.TransportComparable = string.Equals(call.Provider, PageInputContract.Provider, StringComparison.OrdinalIgnoreCase)
                && (call.Model == PageInputContract.Model || call.Model.StartsWith(PageInputContract.Model + "-", StringComparison.Ordinal))
                && call.FileAnnotationCount == 0;
            if (!call.TransportComparable)
            {
                throw new InvalidDataException("Model/provider routing mismatch or external file parsing detected.");
            }

            if (call.FinishReason == "length")
            {
                throw new PromptOutputLimitException("PageRubricEvidence");
            }

            if (call.FinishReason != "stop" || !string.IsNullOrEmpty(StringProperty(completion, "refusal")) || string.IsNullOrWhiteSpace(call.RawOutput))
            {
                throw new InvalidDataException("Incomplete or refused model output.");
            }

            // No retry or corrective call in either arm. Citation defects do not erase a candidate grade.
            return new EvidenceBatch(Source, Validate(request, call.RawOutput));
        }
        finally
        {
            call.LatencyMs = watch.Elapsed.TotalMilliseconds;
        }
    }

    private IReadOnlyList<Evidence> Validate(EvaluationRequest request, string output)
    {
        using var json = JsonDocument.Parse(output);
        var rows = Property(json.RootElement, "criteria");
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != request.Criteria.Count)
        {
            throw new InvalidDataException("Criterion count mismatch.");
        }

        var rubric = request.Criteria.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var results = new Dictionary<string, Evidence>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            string? id = StringProperty(row, "id");
            double? score = NumberProperty(row, "score");
            if (id is null || !rubric.TryGetValue(id, out var criterion) || results.ContainsKey(id) ||
                score is null || score.Value < 0 || score.Value > criterion.MaxScore)
            {
                throw new InvalidDataException("Unknown/duplicate criterion or invalid criterion score.");
            }

            string explanation = StringProperty(row, "explanation") ?? "";
            var issues = new List<string>();
            var observations = new List<PageEvidenceObservation>();
            if (string.IsNullOrWhiteSpace(explanation))
            {
                issues.Add("missing_explanation");
            }

            var evidence = Property(row, "evidence");
            if (evidence.ValueKind != JsonValueKind.Array)
            {
                issues.Add("invalid_evidence_array");
            }
            else
            {
                if (evidence.GetArrayLength() > 3)
                {
                    issues.Add("too_many_observations");
                }

                foreach (var item in evidence.EnumerateArray())
                {
                    int? page = IntProperty(item, "page");
                    string? observation = StringProperty(item, "observation");
                    if (page is null || page.Value < 1 || page.Value > request.PageCount)
                    {
                        issues.Add("invalid_page");
                    }
                    else if (string.IsNullOrWhiteSpace(observation))
                    {
                        issues.Add("missing_observation");
                    }
                    else
                    {
                        observations.Add(new(page.Value, observation));
                    }
                }
            }
            if (score.Value > 0 && observations.Count == 0)
            {
                issues.Add("missing_positive_evidence");
            }

            results.Add(id, new Evidence(id, Source, score.Value / criterion.MaxScore, [], [], explanation)
            {
                PageObservations = observations, CitationIssues = issues
            });
        }
        return request.Criteria.Select(c => results[c.Id]).ToArray();
    }

    private static JsonElement Property(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;
    private static string? StringProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static int? IntProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int number) ? number : null;
    private static double? NumberProperty(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null;
}
