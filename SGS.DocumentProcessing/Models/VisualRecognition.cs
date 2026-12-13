using System.Text.Json;
using System.Text.Json.Serialization;

namespace SGS.DocumentProcessing.Models;

public sealed record VisualRelationship(string From, string To, string Relation);
public sealed record UnresolvedVisualRelationship(string Description, string Reason);
public sealed record VisualRecognition(string Kind, string Readability, IReadOnlyList<string> Observations,
    IReadOnlyList<VisualRelationship> Relationships, IReadOnlyList<string> Limitations)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<UnresolvedVisualRelationship>? UnresolvedRelationships { get; init; }
}
public sealed record VisualRecognitionResult(string Status, string? Model, string? Provider, string? GenerationId,
    JsonElement? Usage, VisualRecognition? Evidence, string? Failure);
