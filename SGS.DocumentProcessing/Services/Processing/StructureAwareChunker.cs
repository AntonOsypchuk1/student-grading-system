using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

public sealed class StructureAwareChunker(ITextTokenEstimator? estimator = null) : IDocumentChunker
{
    private static readonly Regex WordRegex = new(@"\S+", RegexOptions.Compiled);
    private readonly ITextTokenEstimator _estimator = estimator ?? new Utf8TokenEstimator();

    private sealed record Word(DocumentBlock Block, int Start, int End, int Weight);

    public IReadOnlyList<DocumentChunk> Chunk(ExtractedDocument document,
        ChunkingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new ChunkingOptions();
        options.Validate();

        var words = Tokenize(document.Blocks, options.MaxEstimatedTokens);
        var chunks = new List<DocumentChunk>();
        var sourceMap = document.Sources.ToDictionary(s => s.SourceId);
        int start = 0;

        while (start < words.Count)
        {
            (int end, int budget) = SelectChunkEnd(words, start, options);
            chunks.Add(BuildChunk(document.DocumentId, chunks.Count, words, sourceMap, start, end, budget));

            if (end == words.Count)
            {
                break;
            }

            start = FindNextStart(words, start, end, options);
        }

        return chunks;
    }

    private static (int End, int Budget) SelectChunkEnd(IReadOnlyList<Word> words, int start,
        ChunkingOptions options)
    {
        int index = start;
        string? section = words[index].Block.SectionPath;
        int budget = 0;
        int lastBlockBoundary = -1;
        int weightAtLastBlockBoundary = 0;
        while (index < words.Count)
        {
            var next = words[index];
            if (index > start && options.SplitAtSectionBoundaries &&
                !string.Equals(section, next.Block.SectionPath, StringComparison.Ordinal))
            {
                break;
            }

            if (index > start && options.SplitAtPageBoundaries &&
                !string.Equals(words[index - 1].Block.SourceId, next.Block.SourceId,
                    StringComparison.Ordinal))
            {
                break;
            }

            if (index > start &&
                !string.Equals(words[index - 1].Block.BlockId, next.Block.BlockId,
                    StringComparison.Ordinal))
            {
                lastBlockBoundary = index;
                weightAtLastBlockBoundary = budget;
            }
            if (budget + next.Weight > options.MaxEstimatedTokens)
            {
                break;
            }

            budget += next.Weight;
            index++;
        }
        if (index == start)
        {
            throw new InvalidOperationException("A word exceeds the estimated chunk budget.");
        }

        // When an oversized paragraph would be split, prefer completing the
        // preceding paragraph if that already fills a meaningful chunk.
        if (options.PreferBlockBoundaries && index < words.Count &&
            index > start && words[index - 1].Block.BlockId == words[index].Block.BlockId &&
            lastBlockBoundary > start &&
            weightAtLastBlockBoundary >= options.MaxEstimatedTokens * 0.6)
        {
            index = lastBlockBoundary;
            budget = weightAtLastBlockBoundary;
        }

        return (index, budget);
    }

    private static DocumentChunk BuildChunk(string documentId, int chunkIndex, IReadOnlyList<Word> words,
        IReadOnlyDictionary<string, DocumentSource> sourceMap, int start, int index, int budget)
    {
        var slices = new List<ChunkSourceSpan>();
        var pieces = new List<string>();
        for (int j = start; j < index;)
        {
            var current = words[j];
            int finish = current.End;
            int k = j + 1;
            while (k < index && words[k].Block.BlockId == current.Block.BlockId)
            {
                finish = words[k].End;
                k++;
            }
            string piece = current.Block.Text[current.Start..finish];
            pieces.Add(piece);
            slices.Add(new ChunkSourceSpan(current.Block.BlockId, current.Block.SourceId,
                sourceMap[current.Block.SourceId].PageNumber,
                current.Block.StartOffset + current.Start, finish - current.Start));
            j = k;
        }
        string text = string.Join("\n", pieces);
        string identity = $"{documentId}|{chunkIndex}|" +
            string.Join(";", slices.Select(s => $"{s.SourceId}:{s.StartOffset}:{s.Length}"));
        string chunkId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))
            .ToLowerInvariant()[..16];
        return new DocumentChunk($"c-{chunkId}", documentId,
            text, words[start].Block.SectionPath, budget, slices);
    }

    private static int FindNextStart(IReadOnlyList<Word> words, int start, int index, ChunkingOptions options)
    {
        int nextStart = index;
        int overlap = 0;
        while (nextStart > start + 1 && options.OverlapEstimatedTokens > 0)
        {
            var prev = words[nextStart - 1];
            bool sameSection = !options.SplitAtSectionBoundaries ||
                string.Equals(prev.Block.SectionPath, words[index].Block.SectionPath,
                    StringComparison.Ordinal);
            bool samePage = !options.SplitAtPageBoundaries ||
                string.Equals(prev.Block.SourceId, words[index].Block.SourceId,
                    StringComparison.Ordinal);
            if (!sameSection || !samePage || overlap + prev.Weight > options.OverlapEstimatedTokens)
            {
                break;
            }

            overlap += prev.Weight;
            nextStart--;
        }

        return nextStart;
    }

    private List<Word> Tokenize(IReadOnlyList<DocumentBlock> blocks, int limit)
    {
        var words = new List<Word>();
        foreach (var block in blocks)
        {
            foreach (Match match in WordRegex.Matches(block.Text))
            {
                string token = match.Value;
                int weight = Math.Max(1, _estimator.Estimate(token) + 1); // separators
                if (weight <= limit)
                {
                    words.Add(new Word(block, match.Index, match.Index + match.Length, weight));
                    continue;
                }
                SplitOversizedWord(block, match, limit, words);
            }
        }

        return words;
    }

    private void SplitOversizedWord(DocumentBlock block, Match match, int limit, List<Word> words)
    {
        // Oversized run with no spaces: split without breaking surrogate pairs.
        int index = match.Index;
        int end = match.Index + match.Length;
        while (index < end)
        {
            int next = index;
            while (next < end)
            {
                int increment = char.IsHighSurrogate(block.Text[next]) &&
                    next + 1 < end && char.IsLowSurrogate(block.Text[next + 1]) ? 2 : 1;
                if (_estimator.Estimate(block.Text[index..(next + increment)]) + 1 > limit)
                {
                    break;
                }

                next += increment;
            }
            if (next == index)
            {
                throw new InvalidOperationException("The token estimator cannot fit one character.");
            }

            words.Add(new Word(block, index, next,
                _estimator.Estimate(block.Text[index..next]) + 1));
            index = next;
        }
    }
}
