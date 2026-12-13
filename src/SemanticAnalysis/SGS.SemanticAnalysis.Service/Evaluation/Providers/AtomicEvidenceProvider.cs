using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Validation;
using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Providers;

// Unlike criterion-score providers, this component returns judgments, not scores.
public sealed class AtomicEvidenceProvider(
    IStructuredPromptRunner prompts,
    IOptions<EvaluationInputSettings> options)
{
    public async Task<AtomicEvidenceBatch> CollectAsync(string question, string documentText,
        AtomicRubric rubric, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        cancellationToken.ThrowIfCancellationRequested();
        if (!EvaluationInputRules.IsValidText(question, options.Value.MaxQuestionCharacters) ||
            !EvaluationInputRules.IsValidText(documentText, options.Value.MaxDocumentCharacters))
        {
            throw new ArgumentException("A question and usable full document text within service limits are required.");
        }

        var fragments = EvidenceFragmentCatalog.Create(documentText).ToArray();
        if (fragments.Length == 0)
        {
            throw new InvalidDataException("No evidence fragments available.");
        }

        var output = await prompts.RunAsync<AtomicRubricResponse>("EvaluateAtomicRubric", new
        {
            Question = question,
            Criteria = rubric.Criteria.Select(c => new
            {
                c.Id,
                Items = c.Items.Select(i => new { i.Id, i.Requirement, i.EvidenceRule, i.DistinctEvidenceGroup })
            }),
            EvidenceFragments = fragments.ToDictionary(f => f.Id, f => f.Text, StringComparer.Ordinal)
        }, cancellationToken);

        // A retry would invalidate the single-invocation research protocol.
        if (output.HadRetry)
        {
            throw new InvalidDataException("Atomic evaluation unexpectedly retried.");
        }

        // Scoring validates the complete set and all evidence references before awarding credit.
        return new AtomicEvidenceBatch(rubric.Sha256, Array.AsReadOnly(fragments), ParseJudgments(output.Value, fragments.Select(f => f.Id)));
    }

    internal static IReadOnlyList<AtomicEvidence> ParseJudgments(AtomicRubricResponse? response,
        IEnumerable<string> availableEvidenceIds)
    {
        if (response?.Items is null || response.Items.Any(row => row is null))
        {
            throw new InvalidDataException("Missing or null atomic judgments.");
        }

        var available = availableEvidenceIds.ToHashSet(StringComparer.Ordinal);
        string NormalizeId(string id)
        {
            // Exact IDs win. Only remove redundant leading zeroes from numeric E identifiers.
            // Never guess a nearby fragment or resolve against evidence omitted from the request.
            if (id is null || available.Contains(id) || id.Length <= 5 || id[0] != 'E' ||
                id[1..].Any(c => c is < '0' or > '9'))
            {
                return id!;
            }

            string digits = id[1..].TrimStart('0');
            string canonical = "E" + digits.PadLeft(4, '0');
            return available.Contains(canonical) ? canonical : id;
        }

        var judgments = response.Items.Select(row => new AtomicEvidence(
            row.Id, ParseState(row.State),
            Array.AsReadOnly(row.EvidenceIds?.Select(NormalizeId).Distinct(StringComparer.Ordinal).ToArray()
                ?? (row.State == "InsufficientEvidence" ? Array.Empty<string>() : throw new InvalidDataException("Missing evidence IDs."))),
            row.Explanation)
        {
            DistinctProof = row.DistinctProof is { } proof
                ? proof with { EvidenceId = NormalizeId(proof.EvidenceId) } : null
        }).ToArray();
        return Array.AsReadOnly(judgments);
    }

    private static AtomicEvidenceState ParseState(string state) => state switch
    {
        "Supported" => AtomicEvidenceState.Supported,
        "Contradicted" => AtomicEvidenceState.Contradicted,
        "InsufficientEvidence" => AtomicEvidenceState.InsufficientEvidence,
        _ => throw new InvalidDataException("Unknown atomic evidence state.")
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AtomicRubricResponse
{
    public required List<AtomicRubricRow> Items { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AtomicRubricRow
{
    public required string Id { get; init; }
    public required string State { get; init; }
    public List<string>? EvidenceIds { get; init; }
    public required string Explanation { get; init; }
    [JsonConverter(typeof(SingleDistinctProofConverter))]
    public DistinctEvidenceProof? DistinctProof { get; init; }
}

// Accept an unambiguous wrapper, never choose between competing proofs.
public sealed class SingleDistinctProofConverter : JsonConverter<DistinctEvidenceProof>
{
    public override DistinctEvidenceProof? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var value = document.RootElement;
        if (value.ValueKind == JsonValueKind.Array)
        {
            if (value.GetArrayLength() != 1)
            {
                throw new JsonException("Expected exactly one distinct proof.");
            }

            value = value[0];
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected a distinct proof object.");
        }

        return value.Deserialize<DistinctEvidenceProof>(options);
    }

    public override void Write(Utf8JsonWriter writer, DistinctEvidenceProof value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}
