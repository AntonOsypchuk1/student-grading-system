using System.Diagnostics;
using System.Text.Json;
using SGS.Application.Services.Document.Processing;

namespace SGS.Experiments;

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

public static class SemanticRetrievalPreparation
{
    public const string InputFormat = "criterion-description-alternatives-chunk-section-text-v1";

    public static async Task<PreparedSemanticRetrieval> LoadAsync(PreparedDataset prepared, string preparedHash,
        string embeddingPath, int topK, CancellationToken token = default, IEvidenceVectorIndex? index = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        var watch = Stopwatch.StartNew();
        byte[] bytes = await File.ReadAllBytesAsync(embeddingPath, token);
        var snapshot = JsonSerializer.Deserialize<EmbeddingSnapshot>(bytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Embedding snapshot is empty.");
        ValidateMetadata(snapshot, preparedHash);
        string embeddingHash = DatasetPreparer.Sha256(bytes);
        index ??= new InMemoryEvidenceVectorIndex();

        var documents = GetUniqueEntries(snapshot.Documents, document => document.CaseId);
        var submissions = GetUniqueEntries(prepared.Submissions, submission => submission.CaseId);
        var cases = GetUniqueEntries(prepared.Dataset.Cases, rubric => rubric.Id);
        if (!documents.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(cases.Keys) ||
            !submissions.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(cases.Keys))
        {
            throw new InvalidDataException("Embedding documents must match the prepared dataset cases.");
        }

        var rankings = new List<PreparedSemanticRanking>();
        double searchLatency = 0;
        foreach (var rubric in prepared.Dataset.Cases)
        {
            token.ThrowIfCancellationRequested();
            var submission = submissions[rubric.Id];
            var document = documents[rubric.Id];
            var chunkVectors = ValidateEntries(document.Chunks, submission.Chunks.Select(chunk => chunk.ChunkId), snapshot.Dimensions);
            var queryVectors = ValidateEntries(document.Queries, rubric.Criteria.Select(criterion => criterion.Id), snapshot.Dimensions);
            var vectors = submission.Chunks.Select(chunk => new EvidenceVector(chunk.ChunkId, chunkVectors[chunk.ChunkId].Vector)).ToArray();
            string scope = $"{preparedHash}:{embeddingHash}:{rubric.Id}";
            await index.ReplaceAsync(scope, vectors, token);

            foreach (var criterion in rubric.Criteria)
            {
                string[] alternatives = criterion.Concepts.SelectMany(concept => concept.Alternatives).ToArray();
                var query = new EvidenceQuery(criterion.Id, criterion.Description, alternatives, rubric.Id);
                var searchWatch = Stopwatch.StartNew();
                var hits = await index.SearchAsync(scope, queryVectors[criterion.Id].Vector, topK, token);
                searchLatency += searchWatch.Elapsed.TotalMilliseconds;
                rankings.Add(new PreparedSemanticRanking(query, submission.Chunks, hits));
            }
        }

        var retriever = new SemanticEvidenceRetriever(rankings, topK);
        var metadata = new SemanticRetrievalMetadata(embeddingHash, snapshot.Model, snapshot.ModelRevision,
            snapshot.InputFormat, snapshot.Dimensions, snapshot.MaxSequenceLength, snapshot.MaxInputTokens,
            snapshot.EmbeddingLatencyMs, snapshot.Backend, index.GetType().Name,
            watch.Elapsed.TotalMilliseconds, searchLatency, rankings.Count);
        return new PreparedSemanticRetrieval(retriever, metadata);
    }

    private static void ValidateMetadata(EmbeddingSnapshot snapshot, string preparedHash)
    {
        if (snapshot.PreparedSha256 != preparedHash || snapshot.InputFormat != InputFormat)
        {
            throw new InvalidDataException("Embeddings must match the exact prepared snapshot and input format.");
        }
        if (string.IsNullOrWhiteSpace(snapshot.Model) || string.IsNullOrWhiteSpace(snapshot.ModelRevision) ||
            string.IsNullOrWhiteSpace(snapshot.Backend) || snapshot.Dimensions <= 0 ||
            snapshot.MaxSequenceLength <= 0 || snapshot.MaxInputTokens <= 0 ||
            snapshot.MaxInputTokens > snapshot.MaxSequenceLength ||
            !double.IsFinite(snapshot.EmbeddingLatencyMs) || snapshot.EmbeddingLatencyMs < 0)
        {
            throw new InvalidDataException("Invalid embedding model metadata.");
        }
    }

    private static Dictionary<string, EmbeddingEntry> ValidateEntries(IReadOnlyList<EmbeddingEntry> entries,
        IEnumerable<string> expectedIds, int dimensions)
    {
        var byId = GetUniqueEntries(entries, entry => entry.Id);
        if (!byId.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedIds))
        {
            throw new InvalidDataException("Embedding IDs must match all expected chunks or criteria.");
        }
        foreach (var entry in entries)
        {
            if (entry.Vector is null || entry.Vector.Length != dimensions ||
                entry.Vector.Any(value => !float.IsFinite(value)) || entry.Vector.All(value => value == 0))
            {
                throw new InvalidDataException($"Invalid embedding for {entry.Id}.");
            }
        }
        return byId;
    }

    private static Dictionary<string, T> GetUniqueEntries<T>(IEnumerable<T> entries, Func<T, string> getId)
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            string id = getId(entry);
            if (string.IsNullOrWhiteSpace(id) || !result.TryAdd(id, entry))
            {
                throw new InvalidDataException("Missing or duplicate embedding or dataset ID.");
            }
        }
        return result;
    }
}
