using SGS.Application.Models.DocumentProcessing;

namespace SGS.Application.Services.Document.Processing;

public sealed record PreparedSemanticRanking(
    EvidenceQuery Query,
    IReadOnlyList<DocumentChunk> Chunks,
    IReadOnlyList<VectorSearchHit> Hits);

// Search is prepared asynchronously once; the existing synchronous selector
// only materializes hits from the exact frozen document. No blocking I/O.
public sealed class SemanticEvidenceRetriever : IEvidenceRetriever
{
    private readonly int _preparedTopK;
    private readonly Dictionary<(string CaseId, string CriterionId), PreparedSemanticRanking> _rankings = new();

    public SemanticEvidenceRetriever(IEnumerable<PreparedSemanticRanking> rankings, int preparedTopK)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(preparedTopK);
        _preparedTopK = preparedTopK;
        foreach (var ranking in rankings)
        {
            string? caseId = ranking.Query.CaseId;
            if (string.IsNullOrWhiteSpace(caseId))
            {
                throw new InvalidDataException("Semantic ranking needs a case ID.");
            }
            ValidateHits(ranking, preparedTopK);
            _rankings.Add((caseId, ranking.Query.CriterionId), ranking);
        }
    }

    public string Version => EvidenceRetrievalModes.Semantic;

    public RetrievalResult Retrieve(IReadOnlyList<DocumentChunk> chunks, EvidenceQuery query, int topK)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        if (topK > _preparedTopK)
        {
            throw new ArgumentOutOfRangeException(nameof(topK), "Requested depth exceeds prepared search depth.");
        }
        if (chunks.Count == 0)
        {
            return new(query.CriterionId, RetrievalStatus.NotExtracted, []);
        }
        if (query.CaseId is null || !_rankings.TryGetValue((query.CaseId, query.CriterionId), out var ranking))
        {
            return new(query.CriterionId, RetrievalStatus.InvalidSources, []);
        }
        if (!MatchesQuery(query, ranking.Query) || !MatchesChunks(chunks, ranking.Chunks))
        {
            return new(query.CriterionId, RetrievalStatus.InvalidSources, []);
        }
        var chunksById = chunks.ToDictionary(chunk => chunk.ChunkId, StringComparer.Ordinal);
        var hits = ranking.Hits.Take(topK)
            .Select(hit => new RankedChunk(chunksById[hit.ChunkId], hit.Similarity))
            .ToArray();
        var status = hits.Length == 0 ? RetrievalStatus.NotFound : RetrievalStatus.Found;
        return new(query.CriterionId, status, hits);
    }

    private static bool MatchesQuery(EvidenceQuery actual, EvidenceQuery expected) =>
        actual.Description == expected.Description && actual.Alternatives.SequenceEqual(expected.Alternatives);

    private static bool MatchesChunks(IReadOnlyList<DocumentChunk> actual, IReadOnlyList<DocumentChunk> expected)
    {
        if (actual.Count != expected.Count)
        {
            return false;
        }
        for (int i = 0; i < actual.Count; i++)
        {
            var left = actual[i];
            var right = expected[i];
            if (left.ChunkId != right.ChunkId || left.DocumentId != right.DocumentId ||
                left.Text != right.Text || left.SectionPath != right.SectionPath ||
                !left.Sources.SequenceEqual(right.Sources))
            {
                return false;
            }
        }
        return true;
    }

    private static void ValidateHits(PreparedSemanticRanking ranking, int topK)
    {
        var knownIds = ranking.Chunks.Select(chunk => chunk.ChunkId).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (knownIds.Count != ranking.Chunks.Count || ranking.Hits.Count > topK)
        {
            throw new InvalidDataException("Invalid semantic search result size or chunk IDs.");
        }
        double previous = double.PositiveInfinity;
        foreach (var hit in ranking.Hits)
        {
            if (!knownIds.Contains(hit.ChunkId) || !seen.Add(hit.ChunkId) ||
                !double.IsFinite(hit.Similarity) || hit.Similarity is < -1 or > 1 || hit.Similarity > previous)
            {
                throw new InvalidDataException("Invalid semantic search hit.");
            }
            previous = hit.Similarity;
        }
    }
}
