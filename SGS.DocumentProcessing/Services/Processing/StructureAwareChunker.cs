using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

public sealed partial class StructureAwareChunker(ITextTokenEstimator? estimator = null) : IDocumentChunker
{
    private readonly ITextTokenEstimator _estimator = estimator ?? new Utf8TokenEstimator();

    private sealed record ChunkUnit(DocumentBlock Block, int Start, int End, int Weight);

    public IReadOnlyList<DocumentChunk> Chunk(ExtractedDocument document,
        ChunkingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new ChunkingOptions();
        options.Validate();

        var units = Tokenize(document.Blocks, options.MaxEstimatedTokens);
        var chunks = new List<DocumentChunk>();
        var sourceMap = document.Sources.ToDictionary(s => s.SourceId);
        int start = 0;

        while (start < units.Count)
        {
            (int end, int budget) = SelectChunkEnd(units, sourceMap, start, options);
            chunks.Add(BuildChunk(document.DocumentId, chunks.Count, units, sourceMap, start, end, budget));

            if (end == units.Count)
            {
                break;
            }

            start = FindNextStart(units, sourceMap, start, end, options);
        }

        return chunks;
    }

    private static (int End, int Budget) SelectChunkEnd(IReadOnlyList<ChunkUnit> units,
        IReadOnlyDictionary<string, DocumentSource> sourceMap, int start, ChunkingOptions options)
    {
        int index = start;
        string? section = units[index].Block.SectionPath;
        int budget = 0;
        int lastBlockBoundary = -1;
        int weightAtLastBlockBoundary = 0;
        while (index < units.Count)
        {
            var next = units[index];
            if (index > start && options.SplitAtSectionBoundaries &&
                !string.Equals(section, next.Block.SectionPath, StringComparison.Ordinal))
            {
                break;
            }

            if (index > start && options.SplitAtPageBoundaries &&
                sourceMap[units[index - 1].Block.SourceId].PageNumber != sourceMap[next.Block.SourceId].PageNumber)
            {
                break;
            }

            if (index > start &&
                !string.Equals(units[index - 1].Block.BlockId, next.Block.BlockId,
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
            throw new InvalidOperationException("A unit exceeds the estimated chunk budget.");
        }

        // When an oversized paragraph would be split, prefer completing the
        // preceding paragraph if that already fills a meaningful chunk.
        if (options.PreferBlockBoundaries && index < units.Count &&
            index > start && units[index - 1].Block.BlockId == units[index].Block.BlockId &&
            lastBlockBoundary > start &&
            weightAtLastBlockBoundary >= options.MaxEstimatedTokens * 0.6)
        {
            index = lastBlockBoundary;
            budget = weightAtLastBlockBoundary;
        }

        return (index, budget);
    }

    private static DocumentChunk BuildChunk(string documentId, int chunkIndex, IReadOnlyList<ChunkUnit> units,
        IReadOnlyDictionary<string, DocumentSource> sourceMap, int start, int index, int budget)
    {
        var slices = new List<ChunkSourceSpan>();
        var pieces = new List<string>();
        for (int j = start; j < index;)
        {
            var current = units[j];
            int finish = current.End;
            int k = j + 1;
            while (k < index && units[k].Block.BlockId == current.Block.BlockId)
            {
                finish = units[k].End;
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
            text, units[start].Block.SectionPath, budget, slices);
    }

    private static int FindNextStart(IReadOnlyList<ChunkUnit> units,
        IReadOnlyDictionary<string, DocumentSource> sourceMap, int start, int index, ChunkingOptions options)
    {
        int nextStart = index;
        int overlap = 0;
        while (nextStart > start + 1 && options.OverlapEstimatedTokens > 0)
        {
            var prev = units[nextStart - 1];
            bool sameSection = !options.SplitAtSectionBoundaries ||
                string.Equals(prev.Block.SectionPath, units[index].Block.SectionPath,
                    StringComparison.Ordinal);
            bool samePage = !options.SplitAtPageBoundaries ||
                sourceMap[prev.Block.SourceId].PageNumber == sourceMap[units[index].Block.SourceId].PageNumber;
            if (!sameSection || !samePage || overlap + prev.Weight > options.OverlapEstimatedTokens)
            {
                break;
            }

            overlap += prev.Weight;
            nextStart--;
        }

        return nextStart;
    }

    private List<ChunkUnit> Tokenize(IReadOnlyList<DocumentBlock> blocks, int limit)
    {
        var units = new List<ChunkUnit>();
        foreach (var block in blocks)
        {
            if (string.IsNullOrWhiteSpace(block.Text))
            {
                continue;
            }

            if (block.Kind is DocumentContentKind.Table or DocumentContentKind.Diagram or DocumentContentKind.VisualEvidence)
            {
                AddStructuredUnits(block, limit, units);
            }
            else
            {
                AddTextUnits(block, 0, block.Text.Length, limit, units);
            }
        }

        return units;
    }

    private void AddStructuredUnits(DocumentBlock block, int limit, List<ChunkUnit> units)
    {
        int weight = EstimateWeight(block.Text);
        if (weight <= limit)
        {
            units.Add(new ChunkUnit(block, 0, block.Text.Length, weight));
            return;
        }

        // Prefer complete rows or diagram lines. Only an individually oversized line
        // falls back to word-level splitting to respect the existing hard chunk budget.
        foreach (Match line in Lines().Matches(block.Text))
        {
            if (string.IsNullOrWhiteSpace(line.Value))
            {
                continue;
            }

            weight = EstimateWeight(line.Value);
            if (weight <= limit)
            {
                units.Add(new ChunkUnit(block, line.Index, line.Index + line.Length, weight));
            }
            else
            {
                AddTextUnits(block, line.Index, line.Length, limit, units);
            }
        }
    }

    private void AddTextUnits(DocumentBlock block, int start, int length, int limit, List<ChunkUnit> units)
    {
        foreach (Match word in Words().Matches(block.Text.Substring(start, length)))
        {
            int offset = start + word.Index;
            int weight = EstimateWeight(word.Value);
            if (weight <= limit)
            {
                units.Add(new ChunkUnit(block, offset, offset + word.Length, weight));
            }
            else
            {
                SplitOversizedWord(block, offset, word.Length, limit, units);
            }
        }
    }

    private int EstimateWeight(string text) => Math.Max(1, _estimator.Estimate(text) + 1);

    private void SplitOversizedWord(DocumentBlock block, int start, int length, int limit, List<ChunkUnit> units)
    {
        // Oversized run with no spaces: split without breaking surrogate pairs.
        int index = start;
        int end = start + length;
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

            units.Add(new ChunkUnit(block, index, next,
                _estimator.Estimate(block.Text[index..next]) + 1));
            index = next;
        }
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex Words();

    [GeneratedRegex(@"[^\r\n]+")]
    private static partial Regex Lines();
}
