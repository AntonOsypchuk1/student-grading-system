using SGS.DocumentProcessing.Models;
using SGS.Evidence;

namespace SGS.DocumentProcessing.Services.Processing;

public sealed record GradingTextInput(string Text, int PageCount, ExtractionStatus Status, string? Failure = null)
{
    public bool PartialExtraction => Status == ExtractionStatus.Partial;
}

/// <summary>Builds the grading context from canonical blocks, never overlapping chunks or benchmark labels.</summary>
public static class GradingTextInputBuilder
{
    public static GradingTextInput Build(ExtractedDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        string text = string.Join("\n\n", document.Blocks.Select(b => b.Text));
        bool paged = document.Format == Models.DocumentFormat.Pdf;
        int pageCount = paged ? document.Sources.Select(s => s.PageNumber ?? 0).DefaultIfEmpty().Max() : 0;
        return BuildCore(text, document.Status, document.Sources, document.Blocks, pageCount,
            structuredEvidence: true, paged: paged);
    }

    // Preserve the historical PDF input contract and the optional legacy serialization mode.
    public static GradingTextInput BuildPageText(string text, ExtractionStatus status,
        IReadOnlyList<DocumentSource> sourceList, IReadOnlyList<DocumentBlock>? blocks, int pageCount,
        bool structuredEvidence = true) =>
        BuildCore(text, status, sourceList, blocks, pageCount, structuredEvidence, paged: true);

    private static GradingTextInput BuildCore(string text, ExtractionStatus status,
        IReadOnlyList<DocumentSource> sourceList, IReadOnlyList<DocumentBlock>? blocks, int pageCount,
        bool structuredEvidence, bool paged)
    {
        GradingTextInput Failed(string reason) => new("", pageCount, status, reason);
        if (status == ExtractionStatus.Unreadable || blocks is not { Count: > 0 } || string.IsNullOrWhiteSpace(text))
        {
            return Failed("No usable SGS extraction.");
        }

        if (sourceList.Select(s => s.SourceId).Distinct(StringComparer.Ordinal).Count() != sourceList.Count ||
            string.Join("\n\n", blocks.Select(b => b.Text)) != text)
        {
            return Failed("Invalid canonical block provenance.");
        }

        // DOCX and plain text have no trustworthy physical-page locations. Never invent them.
        bool IsValidPage(int? page) => paged ? page is int number && number >= 1 && number <= pageCount : page is null;
        var sources = sourceList.ToDictionary(s => s.SourceId, StringComparer.Ordinal);
        var continuations = structuredEvidence ? TableContinuationResolver.Resolve(blocks, sources) : null;
        DocumentSource[] visualSources = structuredEvidence ? sourceList.Where(s => s.VisualEvidence is not null).ToArray() : [];
        if (visualSources.Any(s => s.ImageId is null || !IsValidPage(s.PageNumber) ||
            !sources.TryGetValue(s.VisualEvidence!.ParentSourceId, out var parent) || parent.PageNumber != s.PageNumber) ||
            visualSources.Select(s => s.ImageId).Distinct(StringComparer.Ordinal).Count() != visualSources.Length)
        {
            return Failed("Invalid visual occurrence provenance.");
        }

        var visualByImage = visualSources.ToDictionary(s => s.ImageId!, s => s.VisualEvidence!, StringComparer.Ordinal);
        var parts = new List<string>();
        if (structuredEvidence)
        {
            parts.Add(StructuredEvidenceFormat.Header);
        }

        int? lastPage = null;
        foreach (var block in blocks)
        {
            if (!sources.TryGetValue(block.SourceId, out var source) || !IsValidPage(source.PageNumber) ||
                source.Status != SourceExtractionStatus.Extracted || block.StartOffset < 0 || block.StartOffset > source.Text.Length ||
                block.Length > source.Text.Length - block.StartOffset || source.Text.Substring(block.StartOffset, block.Length) != block.Text)
            {
                return Failed("Invalid canonical block source span or page.");
            }

            AddPageMarker(source.PageNumber);
            string? rootText = continuations is not null && continuations.TryGetValue(source.SourceId, out string? rootId)
                ? sources[rootId].Text : null;
            var visual = source.ImageId is not null ? visualByImage.GetValueOrDefault(source.ImageId) : null;
            parts.Add(structuredEvidence ? StructuredEvidenceSerializer.SerializeBlock(block, source, rootText, visual) : block.Text);
        }

        // Metadata-only records are not canonical blocks and cannot support an achievement.
        var representedImages = blocks.Select(b => sources[b.SourceId].ImageId).ToHashSet(StringComparer.Ordinal);
        foreach (var source in visualSources.Where(s => !representedImages.Contains(s.ImageId)))
        {
            AddPageMarker(source.PageNumber);
            parts.Add(StructuredEvidenceSerializer.SerializeUnavailable(source));
        }

        return new(string.Join("\n\n", parts), pageCount, status);

        void AddPageMarker(int? page)
        {
            if (paged && lastPage != page)
            {
                parts.Add($"[PDF page {page}]");
                lastPage = page;
            }
        }
    }
}
