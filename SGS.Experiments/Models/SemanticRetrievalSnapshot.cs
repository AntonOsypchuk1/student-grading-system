using SGS.DocumentProcessing.Services.Processing;

namespace SGS.Experiments.Models;

public sealed record EmbeddingEntry(string Id, float[] Vector);
public sealed record DocumentEmbeddings(string CaseId, IReadOnlyList<EmbeddingEntry> Chunks,
    IReadOnlyList<EmbeddingEntry> Queries);
public sealed record EmbeddingSnapshot(string PreparedSha256, string Model, string ModelRevision,
    string InputFormat, int Dimensions, int MaxSequenceLength, int MaxInputTokens,
    double EmbeddingLatencyMs, string Backend, IReadOnlyList<DocumentEmbeddings> Documents);
public sealed record SemanticRetrievalMetadata(string EmbeddingSha256, string Model, string ModelRevision,
    string InputFormat, int Dimensions, int MaxSequenceLength, int MaxInputTokens, double EmbeddingLatencyMs,
    string Backend, string Index, double PreparationLatencyMs, double SearchLatencyMs, int Searches);
public sealed record PreparedSemanticRetrieval(SemanticEvidenceRetriever Retriever, SemanticRetrievalMetadata Metadata);
