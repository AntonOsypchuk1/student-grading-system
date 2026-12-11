using SGS.Application.Models.DocumentProcessing;

namespace SGS.Application.Services.Document.Processing;

public enum EvidenceSourceKind
{
    NativeText,
    OcrText,
    DiagramReconstruction
}

public sealed record EvidenceCitation(
    string ChunkId,
    string SourceId,
    int? PageNumber,
    string? SectionPath,
    int StartOffset,
    int Length,
    string? ImageId,
    EvidenceSourceKind SourceKind);

public sealed class EvidenceSourceResolver
{
    private readonly Dictionary<string, DocumentSource> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DocumentBlock> _blocks = new(StringComparer.Ordinal);
    private readonly bool _valid;
    private readonly bool _hasBlocks;

    public EvidenceSourceResolver(IReadOnlyList<DocumentSource> sources, IReadOnlyList<DocumentBlock>? blocks = null)
    {
        _hasBlocks = blocks is not null;
        _valid = IndexSources(sources) && IndexBlocks(blocks ?? []);
    }

    public bool IsValid(IReadOnlyList<DocumentChunk> chunks)
    {
        if (!_valid)
        {
            return false;
        }
        var chunkIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in chunks)
        {
            if (!chunkIds.Add(chunk.ChunkId) || !IsValidChunk(chunk))
            {
                return false;
            }
        }
        return true;
    }

    public bool MatchesFullText(string text, IReadOnlyList<DocumentBlock>? blocks) =>
        _valid && (blocks is null || string.Equals(text, string.Join("\n\n", blocks.Select(block => block.Text)), StringComparison.Ordinal));

    public static bool AreValid(IReadOnlyList<DocumentChunk> chunks, IReadOnlyList<DocumentSource> sources) =>
        new EvidenceSourceResolver(sources).IsValid(chunks);

    public static IReadOnlyList<EvidenceCitation> Resolve(string quote, IReadOnlyList<DocumentChunk> chunks,
        IReadOnlyList<DocumentSource> sources) => new EvidenceSourceResolver(sources).Resolve(quote, chunks);

    public IReadOnlyList<EvidenceCitation> Resolve(string quote, IReadOnlyList<DocumentChunk> chunks)
    {
        if (string.IsNullOrWhiteSpace(quote) || !IsValid(chunks))
        {
            return [];
        }
        var citations = new List<EvidenceCitation>();
        foreach (var chunk in chunks)
        {
            foreach (var span in chunk.Sources)
            {
                AddMatches(quote, chunk, span, citations);
            }
        }
        return citations.Distinct().ToArray();
    }

    private bool IndexSources(IReadOnlyList<DocumentSource> sources)
    {
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.SourceId) || !_sources.TryAdd(source.SourceId, source))
            {
                return false;
            }
            if (source.Diagram is not null && (string.IsNullOrWhiteSpace(source.ImageId) ||
                source.Text.ReplaceLineEndings("\n") != source.Diagram.ToEvidenceText().ReplaceLineEndings("\n")))
            {
                return false;
            }
        }
        return true;
    }

    private bool IndexBlocks(IReadOnlyList<DocumentBlock> blocks)
    {
        foreach (var block in blocks)
        {
            if (!_blocks.TryAdd(block.BlockId, block) || !_sources.TryGetValue(block.SourceId, out var source))
            {
                return false;
            }
            if ((block.Kind == DocumentContentKind.Diagram) != (source.Diagram is not null) ||
                !IsValidRange(source, block.StartOffset, block.Length) ||
                source.Text.Substring(block.StartOffset, block.Length) != block.Text)
            {
                return false;
            }
        }
        return true;
    }

    private bool IsValidChunk(DocumentChunk chunk)
    {
        if (string.IsNullOrWhiteSpace(chunk.ChunkId) || string.IsNullOrWhiteSpace(chunk.Text) || chunk.Sources.Count == 0)
        {
            return false;
        }
        var pieces = new List<string>();
        foreach (var span in chunk.Sources)
        {
            if (!_sources.TryGetValue(span.SourceId, out var source) || source.PageNumber != span.PageNumber ||
                !IsValidRange(source, span.StartOffset, span.Length) || !MatchesBlock(span))
            {
                return false;
            }
            pieces.Add(source.Text.Substring(span.StartOffset, span.Length));
        }
        return string.Equals(chunk.Text, string.Join("\n", pieces), StringComparison.Ordinal);
    }

    private bool MatchesBlock(ChunkSourceSpan span)
    {
        if (!_hasBlocks)
        {
            return true; // Compatibility with snapshots prepared before PR #29.
        }
        if (!_blocks.TryGetValue(span.BlockId, out var block) || block.SourceId != span.SourceId)
        {
            return false;
        }
        return span.StartOffset >= block.StartOffset &&
            span.StartOffset + span.Length <= block.StartOffset + block.Length;
    }

    private static bool IsValidRange(DocumentSource source, int start, int length) =>
        source.Status == SourceExtractionStatus.Extracted && start >= 0 && length > 0 &&
        start <= source.Text.Length - length;

    private void AddMatches(string quote, DocumentChunk chunk, ChunkSourceSpan span, List<EvidenceCitation> citations)
    {
        var source = _sources[span.SourceId];
        string text = source.Text.Substring(span.StartOffset, span.Length);
        int start = 0;
        while (start <= text.Length - quote.Length)
        {
            int index = text.IndexOf(quote, start, StringComparison.Ordinal);
            if (index < 0)
            {
                break;
            }
            string? section = _blocks.TryGetValue(span.BlockId, out var block) ? block.SectionPath : chunk.SectionPath;
            citations.Add(new EvidenceCitation(chunk.ChunkId, source.SourceId, source.PageNumber, section,
                span.StartOffset + index, quote.Length, source.ImageId, GetSourceKind(source)));
            start = index + 1;
        }
    }

    private static EvidenceSourceKind GetSourceKind(DocumentSource source)
    {
        if (source.Diagram is not null)
        {
            return EvidenceSourceKind.DiagramReconstruction;
        }
        return source.ImageId is null ? EvidenceSourceKind.NativeText : EvidenceSourceKind.OcrText;
    }
}
