namespace SGS.Application.Services.Document.Processing;

public sealed record EvidenceVector(string ChunkId, float[] Values);
public sealed record VectorSearchHit(string ChunkId, double Similarity);

// A scope identifies one document in one frozen embedding snapshot.
// A future database adapter must filter by scope BEFORE applying topK.
public interface IEvidenceVectorIndex
{
    Task ReplaceAsync(string scope, IReadOnlyList<EvidenceVector> vectors, CancellationToken token);
    Task<IReadOnlyList<VectorSearchHit>> SearchAsync(string scope, float[] query, int topK,
        CancellationToken token);
}

public sealed class InMemoryEvidenceVectorIndex : IEvidenceVectorIndex
{
    private readonly Dictionary<string, EvidenceVector[]> _documents = new(StringComparer.Ordinal);

    public Task ReplaceAsync(string scope, IReadOnlyList<EvidenceVector> vectors, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<EvidenceVector>();
        int dimensions = vectors.Count == 0 ? 0 : vectors[0].Values.Length;
        foreach (var vector in vectors)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(vector.ChunkId) || !ids.Add(vector.ChunkId))
            {
                throw new InvalidDataException("Missing or duplicate chunk ID in vector index.");
            }
            normalized.Add(new EvidenceVector(vector.ChunkId, Normalize(vector.Values, dimensions)));
        }
        _documents[scope] = normalized.ToArray();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VectorSearchHit>> SearchAsync(string scope, float[] query, int topK,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        if (!_documents.TryGetValue(scope, out var vectors))
        {
            throw new InvalidDataException("Vector index scope has not been prepared.");
        }
        if (vectors.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<VectorSearchHit>>([]);
        }

        float[] normalizedQuery = Normalize(query, vectors[0].Values.Length);
        var candidates = new List<VectorSearchHit>();
        foreach (var vector in vectors)
        {
            token.ThrowIfCancellationRequested();
            double similarity = DotProduct(vector.Values, normalizedQuery);
            candidates.Add(new VectorSearchHit(vector.ChunkId, Math.Clamp(similarity, -1, 1)));
        }

        // Stable ties across adapters: chunk ID, not storage/insertion order.
        IReadOnlyList<VectorSearchHit> ranked = candidates
            .OrderByDescending(hit => hit.Similarity)
            .ThenBy(hit => hit.ChunkId, StringComparer.Ordinal)
            .Take(topK)
            .ToArray();
        return Task.FromResult(ranked);
    }

    private static float[] Normalize(float[] values, int dimensions)
    {
        if (values.Length == 0 || values.Length != dimensions)
        {
            throw new InvalidDataException("Embedding dimensions do not match.");
        }
        double squaredNorm = 0;
        foreach (float value in values)
        {
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException("Embedding contains a non-finite value.");
            }
            squaredNorm += (double)value * value;
        }
        if (squaredNorm <= 0)
        {
            throw new InvalidDataException("Zero embedding cannot be normalized.");
        }
        double norm = Math.Sqrt(squaredNorm);
        return values.Select(value => (float)(value / norm)).ToArray();
    }

    private static double DotProduct(float[] left, float[] right)
    {
        double result = 0;
        for (int i = 0; i < left.Length; i++)
        {
            result += (double)left[i] * right[i];
        }
        return result;
    }
}
