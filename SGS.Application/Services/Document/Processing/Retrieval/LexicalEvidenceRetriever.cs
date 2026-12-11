using System.Text;
using System.Text.RegularExpressions;
using SGS.Application.Models.DocumentProcessing;

namespace SGS.Application.Services.Document.Processing;

public sealed partial class LexicalEvidenceRetriever : IEvidenceRetriever
{
    private const double SectionWeight = 0.5;
    public string Version => EvidenceRetrievalModes.Lexical;

    public RetrievalResult Retrieve(IReadOnlyList<DocumentChunk> chunks, EvidenceQuery query, int topK)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        if (chunks.Count == 0)
        {
            return new(query.CriterionId, RetrievalStatus.NotExtracted, []);
        }

        var queryTerms = GetQueryTerms(query);
        var indexedChunks = chunks.Select(IndexChunk).ToArray();
        var termWeights = CalculateTermWeights(queryTerms, indexedChunks);
        var candidates = new List<RankedChunk>();

        foreach (var chunk in indexedChunks)
        {
            double relevance = CalculateRelevance(chunk, termWeights);
            if (relevance > 0)
            {
                candidates.Add(new RankedChunk(chunk.Chunk, relevance));
            }
        }

        // Stable sort: equally relevant chunks retain document order.
        var ranked = candidates.OrderByDescending(chunk => chunk.Relevance).Take(topK).ToArray();
        var status = ranked.Length == 0 ? RetrievalStatus.NotFound : RetrievalStatus.Found;
        return new(query.CriterionId, status, ranked);
    }

    private static HashSet<string> GetQueryTerms(EvidenceQuery query)
    {
        var terms = Tokenize(query.Description);
        foreach (string alternative in query.Alternatives)
        {
            terms.UnionWith(Tokenize(alternative));
        }
        return terms;
    }

    private static IndexedChunk IndexChunk(DocumentChunk chunk) =>
        new(chunk, Tokenize(chunk.Text), Tokenize(chunk.SectionPath ?? string.Empty));

    private static Dictionary<string, double> CalculateTermWeights(
        HashSet<string> queryTerms, IReadOnlyList<IndexedChunk> chunks)
    {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string term in queryTerms.Order(StringComparer.Ordinal))
        {
            int documentFrequency = chunks.Count(chunk => chunk.BodyTerms.Contains(term));
            weights.Add(term, 1 + Math.Log((chunks.Count + 1.0) / (documentFrequency + 1.0)));
        }
        return weights;
    }

    private static double CalculateRelevance(IndexedChunk chunk, Dictionary<string, double> weights)
    {
        double score = 0;
        foreach ((string term, double weight) in weights)
        {
            // Presence is a relevance signal only. Repetition does not add weight.
            if (chunk.BodyTerms.Contains(term))
            {
                score += weight;
            }
            if (chunk.SectionTerms.Contains(term))
            {
                score += SectionWeight * weight;
            }
        }
        return score;
    }

    private static HashSet<string> Tokenize(string text)
    {
        var terms = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in WordRegex().Matches(text.Normalize(NormalizationForm.FormKC)))
        {
            terms.Add(match.Value.ToLowerInvariant());
        }
        return terms;
    }

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();

    private sealed record IndexedChunk(DocumentChunk Chunk, HashSet<string> BodyTerms, HashSet<string> SectionTerms);
}
