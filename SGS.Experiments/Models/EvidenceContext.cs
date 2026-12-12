using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.Experiments.Models;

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
