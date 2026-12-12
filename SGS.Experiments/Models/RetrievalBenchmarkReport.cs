using System.Text.Json.Serialization;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.Experiments.Models;

// Gold passages are manually annotated on one frozen snapshot, not inferred from grades.
public sealed record AnnotatedPassage(string SourceId, int StartOffset, int Length, string Text);
public sealed record CriterionPassageAnnotation(string CaseId, string CriterionId, IReadOnlyList<AnnotatedPassage> Passages);
public sealed record PassageAnnotations(string PreparedSha256, string Provenance, IReadOnlyList<CriterionPassageAnnotation> Criteria);
public sealed record RetrievalBenchmarkRow(string CaseId, string CriterionId, string Mode, int TopK,
    RetrievalStatus Status, int GoldPassages, int RankedPassagesFound, int EffectivePassagesFound,
    double RankedRecall, double EffectiveRecall, int RankedChunks, int ValidRankedChunks,
    RetrievalTrace Context);
public sealed record RetrievalBenchmarkReport(string PreparedSha256, string AnnotationSha256, string Provenance,
    IReadOnlyList<RetrievalBenchmarkRow> Rows)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SemanticRetrievalMetadata? Semantic { get; init; }
}
