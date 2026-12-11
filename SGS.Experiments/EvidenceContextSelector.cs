using System.Diagnostics;
using SGS.Application.Models.DocumentProcessing;
using SGS.Application.Services.Document.Processing;
using SemanticAnalysis.Service.Protos;

namespace SGS.Experiments;

public sealed record CriterionRetrievalTrace(
    string CriterionId, RetrievalStatus Status, IReadOnlyList<string> RankedChunkIds);

public sealed record QuoteTrace(
    string CriterionId, string EvidenceSource, string Quote, IReadOnlyList<EvidenceCitation> Citations);

public sealed record RetrievalTrace(
    string RequestedMode, string EffectiveMode, int TopK,
    string? FallbackReason, IReadOnlyList<CriterionRetrievalTrace> Criteria, IReadOnlyList<string> ContextChunkIds,
    int FullTextEstimatedTokens, int ContextEstimatedTokens, double RetrievalLatencyMs,
    int RpcCalls = 0, IReadOnlyList<QuoteTrace>? Quotes = null);

public sealed record EvidenceContext(string? Text, IReadOnlyList<DocumentChunk> Chunks, RetrievalTrace Trace);

public sealed class EvidenceContextSelector(IEvidenceRetriever retriever, int topK)
{
    private readonly Utf8TokenEstimator _estimator = new();

    public static EvidenceContextSelector? Create(string mode, int topK, IEvidenceRetriever? semantic = null)
    {
        if (topK is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(topK));
        }
        return mode switch
        {
            EvidenceRetrievalModes.Legacy => null,
            EvidenceRetrievalModes.FullDocument => new(new FullDocumentEvidenceRetriever(), topK),
            EvidenceRetrievalModes.Lexical => new(new LexicalEvidenceRetriever(), topK),
            EvidenceRetrievalModes.Semantic when semantic?.Version == EvidenceRetrievalModes.Semantic => new(semantic!, topK),
            EvidenceRetrievalModes.Semantic => throw new ArgumentException("Semantic embeddings have not been prepared."),
            _ => throw new ArgumentException("Unknown retrieval mode.", nameof(mode))
        };
    }

    public EvidenceContext Select(BenchmarkCase rubric, PreparedCase submission)
    {
        if (topK is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(topK));
        }
        var watch = Stopwatch.StartNew();
        var resolver = new EvidenceSourceResolver(submission.Sources, submission.Blocks);

        if (!HasExtractedText(submission))
        {
            return Unavailable(rubric, submission, RetrievalStatus.NotExtracted, "not_extracted", watch);
        }
        if (submission.Blocks is null)
        {
            return Unavailable(rubric, submission, RetrievalStatus.InvalidSources, "canonical_blocks_missing_reprepare", watch);
        }
        if (!resolver.IsValid(submission.Chunks) || !resolver.MatchesFullText(submission.Text, submission.Blocks))
        {
            return Unavailable(rubric, submission, RetrievalStatus.InvalidSources, "invalid_sources", watch);
        }

        var results = RetrieveCriteria(rubric, submission);
        var traces = results.Select(ToTrace).ToArray();
        if (results.Any(result => result.Status is RetrievalStatus.InvalidSources or RetrievalStatus.NotExtracted))
        {
            return BuildContext(submission, null, [], EvidenceRetrievalModes.Unavailable, "invalid_retriever_result", traces, watch);
        }
        if (results.Any(result => result.Status != RetrievalStatus.Found || result.Chunks.Count == 0))
        {
            return FullDocument(submission, traces, "criterion_retrieval_miss", watch);
        }

        var selected = SelectChunks(submission, results);
        if (selected.Length == 0)
        {
            return BuildContext(submission, null, [], EvidenceRetrievalModes.Unavailable, "invalid_retriever_result", traces, watch);
        }
        if (selected.Length == submission.Chunks.Count)
        {
            return FullDocument(submission, traces, null, watch);
        }

        string text = BuildSelectedText(selected, submission);
        if (_estimator.Estimate(text) >= _estimator.Estimate(submission.Text))
        {
            return FullDocument(submission, traces, "no_context_savings", watch);
        }
        return BuildContext(submission, text, selected, retriever.Version, null, traces, watch);
    }

    private static bool HasExtractedText(PreparedCase submission) =>
        submission.Status != ExtractionStatus.Unreadable && !string.IsNullOrWhiteSpace(submission.Text) &&
        submission.Chunks.Count > 0;

    private List<RetrievalResult> RetrieveCriteria(BenchmarkCase rubric, PreparedCase submission)
    {
        var results = new List<RetrievalResult>();
        foreach (var criterion in rubric.Criteria)
        {
            string[] alternatives = criterion.Concepts.SelectMany(concept => concept.Alternatives).ToArray();
            var query = new EvidenceQuery(criterion.Id, criterion.Description, alternatives, rubric.Id);
            results.Add(retriever.Retrieve(submission.Chunks, query, topK));
        }
        return results;
    }

    private static CriterionRetrievalTrace ToTrace(RetrievalResult result) =>
        new(result.CriterionId, result.Status, result.Chunks.Select(hit => hit.Chunk.ChunkId).ToArray());

    private static DocumentChunk[] SelectChunks(PreparedCase submission, List<RetrievalResult> results)
    {
        var selectedIds = new HashSet<string>(StringComparer.Ordinal);
        var knownIds = submission.Chunks.Select(chunk => chunk.ChunkId).ToHashSet(StringComparer.Ordinal);
        foreach (var result in results)
        {
            foreach (var hit in result.Chunks)
            {
                if (!knownIds.Contains(hit.Chunk.ChunkId))
                {
                    return [];
                }
                selectedIds.Add(hit.Chunk.ChunkId);
            }
        }

        // Keep a reconstructed diagram intact, including its uncertainty warning.
        var diagramIds = submission.Sources.Where(source => source.Diagram is not null)
            .Select(source => source.SourceId).ToHashSet(StringComparer.Ordinal);
        var selectedDiagrams = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in submission.Chunks.Where(chunk => selectedIds.Contains(chunk.ChunkId)))
        {
            foreach (var span in chunk.Sources)
            {
                if (diagramIds.Contains(span.SourceId))
                {
                    selectedDiagrams.Add(span.SourceId);
                }
            }
        }
        foreach (var chunk in submission.Chunks)
        {
            if (chunk.Sources.Any(span => selectedDiagrams.Contains(span.SourceId)))
            {
                selectedIds.Add(chunk.ChunkId);
            }
        }
        return submission.Chunks.Where(chunk => selectedIds.Contains(chunk.ChunkId)).ToArray();
    }

    private static string BuildSelectedText(IReadOnlyList<DocumentChunk> chunks, PreparedCase submission)
    {
        // Remove overlap without inventing text between disjoint spans.
        var blocks = submission.Blocks ?? throw new InvalidDataException("Canonical blocks are required.");
        var spansByBlock = chunks.SelectMany(chunk => chunk.Sources).ToLookup(span => span.BlockId);
        var pieces = new List<string>();
        foreach (var block in blocks)
        {
            var spans = spansByBlock[block.BlockId].OrderBy(span => span.StartOffset).ToArray();
            if (spans.Length == 0)
            {
                continue;
            }
            if (block.Kind == DocumentContentKind.Diagram)
            {
                pieces.Add(block.Text);
                continue;
            }
            AddBlockExcerpts(block, spans, pieces);
        }
        return string.Join("\n\n", pieces);
    }

    private static void AddBlockExcerpts(DocumentBlock block, IReadOnlyList<ChunkSourceSpan> spans, List<string> pieces)
    {
        int start = spans[0].StartOffset;
        int end = start + spans[0].Length;
        foreach (var span in spans.Skip(1))
        {
            if (span.StartOffset > end)
            {
                pieces.Add(block.Text.Substring(start - block.StartOffset, end - start));
                start = span.StartOffset;
                end = span.StartOffset + span.Length;
            }
            else
            {
                end = Math.Max(end, span.StartOffset + span.Length);
            }
        }
        pieces.Add(block.Text.Substring(start - block.StartOffset, end - start));
    }

    private EvidenceContext FullDocument(PreparedCase submission, IReadOnlyList<CriterionRetrievalTrace> traces,
        string? reason, Stopwatch watch) =>
        BuildContext(submission, submission.Text, submission.Chunks, EvidenceRetrievalModes.FullDocument, reason, traces, watch);

    private EvidenceContext Unavailable(BenchmarkCase rubric, PreparedCase submission, RetrievalStatus status,
        string reason, Stopwatch watch)
    {
        var traces = rubric.Criteria.Select(criterion => new CriterionRetrievalTrace(criterion.Id, status, [])).ToArray();
        return BuildContext(submission, null, [], EvidenceRetrievalModes.Unavailable, reason, traces, watch);
    }

    private EvidenceContext BuildContext(PreparedCase submission, string? text, IReadOnlyList<DocumentChunk> chunks,
        string mode, string? reason, IReadOnlyList<CriterionRetrievalTrace> traces, Stopwatch watch)
    {
        var trace = new RetrievalTrace(retriever.Version, mode, topK, reason, traces,
            chunks.Select(chunk => chunk.ChunkId).ToArray(), _estimator.Estimate(submission.Text),
            _estimator.Estimate(text ?? string.Empty), watch.Elapsed.TotalMilliseconds);
        return new EvidenceContext(text, chunks, trace);
    }

    public static IReadOnlyList<QuoteTrace> ResolveQuotes(EvaluateDocumentResponse response, EvidenceContext context,
        PreparedCase submission)
    {
        var resolver = new EvidenceSourceResolver(submission.Sources, submission.Blocks);
        var quotes = new List<QuoteTrace>();
        foreach (var criterion in response.Criteria)
        {
            foreach (var evidence in criterion.Evidence)
            {
                foreach (string quote in evidence.Quotes)
                {
                    var citations = resolver.Resolve(quote, context.Chunks);
                    quotes.Add(new QuoteTrace(criterion.Id, evidence.Source, quote, citations));
                }
            }
        }
        return quotes;
    }

    public static bool HasUnknownZero(EvaluateDocumentResponse response, EvidenceContext context, PreparedCase submission)
    {
        bool incomplete = context.Trace.EffectiveMode != EvidenceRetrievalModes.FullDocument ||
                          submission.Status != ExtractionStatus.Complete;
        if (!incomplete)
        {
            return false;
        }
        return response.Score == 0 || response.Criteria.Any(criterion => criterion.NormalizedScore == 0);
    }
}
