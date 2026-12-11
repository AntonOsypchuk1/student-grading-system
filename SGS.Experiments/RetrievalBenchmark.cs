using System.Text.Json;
using System.Text.Json.Serialization;
using SGS.Application.Models.DocumentProcessing;
using SGS.Application.Services.Document.Processing;

namespace SGS.Experiments;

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

public static class RetrievalBenchmark
{
    public static async Task<RetrievalBenchmarkReport> RunAsync(string preparedPath, string annotationPath, int topK,
        CancellationToken token = default, string? embeddingPath = null)
    {
        byte[] preparedBytes = await File.ReadAllBytesAsync(preparedPath, token);
        byte[] annotationBytes = await File.ReadAllBytesAsync(annotationPath, token);
        var prepared = JsonSerializer.Deserialize<PreparedDataset>(preparedBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Empty prepared snapshot.");
        var annotations = JsonSerializer.Deserialize<PassageAnnotations>(annotationBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Empty annotations.");
        string hash = DatasetPreparer.Sha256(preparedBytes);
        if (annotations.PreparedSha256 != hash)
        {
            throw new InvalidDataException("Annotations must refer to the exact prepared snapshot.");
        }

        var semantic = embeddingPath is null ? null : await SemanticRetrievalPreparation.LoadAsync(
            prepared, hash, embeddingPath, topK, token);
        return Run(prepared, annotations, hash, DatasetPreparer.Sha256(annotationBytes), topK, token, semantic);
    }

    public static RetrievalBenchmarkReport Run(PreparedDataset prepared, PassageAnnotations annotations,
        string preparedHash, string annotationHash, int topK, CancellationToken token = default,
        PreparedSemanticRetrieval? semantic = null)
    {
        DatasetPreparer.Validate(prepared.Dataset);
        ValidateAnnotations(annotations, preparedHash);
        var cases = prepared.Dataset.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        if (prepared.Submissions.Count != cases.Count ||
            !prepared.Submissions.Select(submission => submission.CaseId).ToHashSet(StringComparer.Ordinal).SetEquals(cases.Keys))
        {
            throw new InvalidDataException("Prepared submissions must match dataset cases.");
        }
        var submissions = prepared.Submissions.ToDictionary(s => s.CaseId, StringComparer.Ordinal);
        if (topK is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(topK));
        }

        var modes = new List<string> { EvidenceRetrievalModes.FullDocument, EvidenceRetrievalModes.Lexical };
        if (semantic is not null)
        {
            modes.Add(EvidenceRetrievalModes.Semantic);
        }
        var rows = new List<RetrievalBenchmarkRow>();
        var contexts = new Dictionary<(string CaseId, string Mode), EvidenceContext>();
        foreach (var annotation in annotations.Criteria)
        {
            token.ThrowIfCancellationRequested();
            if (!cases.TryGetValue(annotation.CaseId, out var rubric) ||
                !submissions.TryGetValue(annotation.CaseId, out var submission) ||
                !rubric.Criteria.Any(c => c.Id == annotation.CriterionId) || annotation.Passages.Count == 0 ||
                annotation.Passages.Distinct().Count() != annotation.Passages.Count)
            {
                throw new InvalidDataException("Unknown annotation case/criterion or missing/duplicate passages.");
            }

            ValidatePassages(annotation, submission);
            foreach (string mode in modes)
            {
                if (!contexts.TryGetValue((annotation.CaseId, mode), out var context))
                {
                    context = EvidenceContextSelector.Create(mode, topK, semantic?.Retriever)!.Select(rubric, submission);
                    contexts.Add((annotation.CaseId, mode), context);
                }
                var trace = context.Trace.Criteria.Single(c => c.CriterionId == annotation.CriterionId);
                var rankedIds = trace.RankedChunkIds.ToHashSet(StringComparer.Ordinal);
                var ranked = submission.Chunks.Where(c => rankedIds.Contains(c.ChunkId)).ToArray();
                // A passage is recalled when the union of canonical spans covers it fully.
                int rankedFound = annotation.Passages.Count(p => Covers(p, ranked));
                int effectiveFound = annotation.Passages.Count(passage => CoversEffectiveContext(passage, context, submission));
                rows.Add(new(annotation.CaseId, annotation.CriterionId, mode, topK, trace.Status,
                    annotation.Passages.Count, rankedFound, effectiveFound, (double)rankedFound / annotation.Passages.Count,
                    (double)effectiveFound / annotation.Passages.Count, ranked.Length,
                    ranked.Count(chunk => new EvidenceSourceResolver(submission.Sources, submission.Blocks).IsValid([chunk])), context.Trace));
            }
        }
        return new(preparedHash, annotationHash, annotations.Provenance, rows) { Semantic = semantic?.Metadata };
    }

    private static void ValidateAnnotations(PassageAnnotations annotations, string preparedHash)
    {
        if (annotations.PreparedSha256 != preparedHash || string.IsNullOrWhiteSpace(annotations.Provenance))
        {
            throw new InvalidDataException("Annotations need snapshot identity and provenance.");
        }
        if (annotations.Criteria is not { Count: > 0 })
        {
            throw new InvalidDataException("At least one annotated criterion is required.");
        }
        var keys = new HashSet<(string CaseId, string CriterionId)>();
        foreach (var annotation in annotations.Criteria)
        {
            if (!keys.Add((annotation.CaseId, annotation.CriterionId)))
            {
                throw new InvalidDataException("Duplicate annotated criterion.");
            }
        }
    }

    private static void ValidatePassages(CriterionPassageAnnotation annotation, PreparedCase submission)
    {
        foreach (var passage in annotation.Passages)
        {
            var sources = submission.Sources.Where(source => source.SourceId == passage.SourceId).ToArray();
            if (sources.Length != 1 || !MatchesSource(passage, sources[0]))
            {
                throw new InvalidDataException($"Invalid gold passage for {annotation.CaseId}/{annotation.CriterionId}.");
            }
        }
    }

    private static bool MatchesSource(AnnotatedPassage passage, DocumentSource source)
    {
        if (source.Status != SourceExtractionStatus.Extracted || passage.StartOffset < 0 || passage.Length <= 0)
        {
            return false;
        }
        if (passage.StartOffset > source.Text.Length - passage.Length)
        {
            return false;
        }
        return source.Text.Substring(passage.StartOffset, passage.Length) == passage.Text;
    }

    private static bool CoversEffectiveContext(AnnotatedPassage passage, EvidenceContext context, PreparedCase submission)
    {
        if (context.Text is null || submission.Blocks is null)
        {
            return false;
        }
        var selectedBlocks = context.Chunks.SelectMany(chunk => chunk.Sources)
            .Select(span => span.BlockId).ToHashSet(StringComparer.Ordinal);
        foreach (var block in submission.Blocks)
        {
            bool wholeBlockSent = context.Trace.EffectiveMode == EvidenceRetrievalModes.FullDocument ||
                                  (block.Kind == DocumentContentKind.Diagram && selectedBlocks.Contains(block.BlockId));
            if (wholeBlockSent && block.SourceId == passage.SourceId &&
                passage.StartOffset >= block.StartOffset &&
                passage.StartOffset + passage.Length <= block.StartOffset + block.Length)
            {
                return true;
            }
        }
        return Covers(passage, context.Chunks);
    }

    private static bool Covers(AnnotatedPassage gold, IReadOnlyList<DocumentChunk> chunks)
    {
        int covered = gold.StartOffset;
        int end = gold.StartOffset + gold.Length;
        foreach (var span in chunks.SelectMany(c => c.Sources).Where(s => s.SourceId == gold.SourceId)
                     .OrderBy(s => s.StartOffset))
        {
            if (span.StartOffset > covered)
            {
                break;
            }

            covered = Math.Max(covered, span.StartOffset + span.Length);
            if (covered >= end)
            {
                return true;
            }
        }
        return false;
    }
}
