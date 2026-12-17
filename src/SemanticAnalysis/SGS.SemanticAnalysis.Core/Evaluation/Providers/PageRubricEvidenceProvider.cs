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
using SemanticAnalysis.Service.Prompts.Transport;
using SemanticAnalysis.Service.Settings;
using SGS.Grading;
using static SemanticAnalysis.Service.Prompts.Transport.OpenRouterResponseDiagnostics;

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
        // An omitted route preserves the original controlled PDF experiment.
        var explicitRoute = request.ExpectedModel.Length != 0 || request.ExpectedProvider.Length != 0 || request.ExpectedMaxTokens != 0;
        var model = explicitRoute ? request.ExpectedModel : PageInputContract.Model;
        var provider = explicitRoute ? request.ExpectedProvider : PageInputContract.Provider;
        var maxTokens = explicitRoute ? request.ExpectedMaxTokens : PageInputContract.MaxTokens;
        // Never call a different model or silently accept a changed output budget.
        if ((explicitRoute && request.PdfContent is { Length: > 0 }) ||
            string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(provider) || maxTokens <= 0 ||
            settings.Value.Provider != ModelProvider.OpenRouter || config.Model != model ||
            config.MaxTokens != maxTokens || !config.RequireJsonObject ||
            string.IsNullOrWhiteSpace(config.ApiKey) ||
            config.Endpoint?.TrimEnd('/') != "https://openrouter.ai/api/v1")
        {
            throw new InvalidOperationException("Page evidence comparison requires matching OpenRouter model, output budget, JSON mode and endpoint.");
        }

        var rubric = new
        {
            question = request.Question, pageCount = request.PageCount, maxScore = request.MaxScore,
            criteria = request.Criteria.Select(c => new { id = c.Id, description = c.Description, maxScore = c.MaxScore, weight = c.Weight })
        };
        var content = new List<object> { new { type = "text", text = JsonSerializer.Serialize(rubric, JsonOptions) } };
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["response_format"] = new { type = "json_object" },
            ["usage"] = new { include = true },
            ["provider"] = new { only = new[] { provider }, allow_fallbacks = false, require_parameters = true },
            ["messages"] = new object[]
            {
                new { role = "system", content = PageInputContract.PromptFor(request.DocumentText, settings.Value.Language) },
                new { role = "user", content }
            }
        };
        if (ControlledModelParameters.GetTemperature(model) is double temperature)
        {
            body["temperature"] = temperature;
        }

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
        using var client = clients.CreateClient(ModelHttpClientFactory.ControlledClientName);
        var call = new ModelCallDiagnostics { RequestedModel = model, Requests = 1 };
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
            ReadIdentity(root, call);
            ReadUsage(root, call, allowNegativeTokenCounts: true);

            if (Property(root, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                throw new InvalidDataException("OpenRouter returned an error envelope.");
            }

            var choices = Property(root, "choices");
            if (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
            {
                throw new InvalidDataException("Expected one completion choice.");
            }

            var completion = ReadCompletion(choices[0], call, model, provider);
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

}
