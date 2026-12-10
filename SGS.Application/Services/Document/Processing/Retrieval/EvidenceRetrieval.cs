using SGS.Application.Models.DocumentProcessing;

namespace SGS.Application.Services.Document.Processing;

public static class EvidenceRetrievalModes
{
    public const string Legacy = "legacy";
    public const string FullDocument = "full-document-v1";
    public const string Lexical = "lexical-section-v1";
    public const string Semantic = "semantic-dense-v1";
    public const string Unavailable = "unavailable";
}

public sealed record EvidenceQuery(string CriterionId, string Description, IReadOnlyList<string> Alternatives,
    string? CaseId = null);

public enum RetrievalStatus
{
    Found,
    NotFound,
    NotExtracted,
    InvalidSources
}

public sealed record RankedChunk(DocumentChunk Chunk, double Relevance);

public sealed record RetrievalResult(
    string CriterionId,
    RetrievalStatus Status,
    IReadOnlyList<RankedChunk> Chunks);

public interface IEvidenceRetriever
{
    string Version { get; }
    RetrievalResult Retrieve(IReadOnlyList<DocumentChunk> chunks, EvidenceQuery query, int topK);
}

public sealed class FullDocumentEvidenceRetriever : IEvidenceRetriever
{
    public string Version => EvidenceRetrievalModes.FullDocument;

    public RetrievalResult Retrieve(IReadOnlyList<DocumentChunk> chunks, EvidenceQuery query, int topK)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        if (chunks.Count == 0)
        {
            return new(query.CriterionId, RetrievalStatus.NotExtracted, []);
        }

        // The control group deliberately ignores the ranking limit.
        var allChunks = chunks.Select(chunk => new RankedChunk(chunk, 0)).ToArray();
        return new(query.CriterionId, RetrievalStatus.Found, allChunks);
    }
}
