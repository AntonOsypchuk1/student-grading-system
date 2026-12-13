using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Filter;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using SGS.DocumentProcessing.Models;
using Tabula;
using Tabula.Extractors;
using PigDocument = UglyToad.PdfPig.PdfDocument;
using PigOptions = UglyToad.PdfPig.ParsingOptions;

namespace SGS.DocumentProcessing.Services.Extraction.Tables;

/// <summary>Optional evidence enrichment: a parser failure never discards native text.</summary>
internal static class PdfTableExtractor
{
    private const double PageGeometryTolerance = 0.01;
    private const double PageBoundsTolerance = 0.5;

    public static (IReadOnlyList<DocumentSource> Sources, bool Incomplete) Extract(
        byte[] bytes, PdfDocument nativePdf, IReadOnlyList<DocumentSource> nativeSources,
        List<string> warnings, CancellationToken cancellationToken)
    {
        var tables = new List<DocumentSource>();
        bool incomplete = false;

        void Warn(int? page, string reason)
        {
            incomplete = true;
            string location = page is int number ? $"PDF page {number}" : "PDF";
            warnings.Add($"{location}: table reconstruction incomplete ({reason}); " +
                "native text retained for unresolved regions.");
        }

        try
        {
            using var pdf = PigDocument.Open(bytes, new PigOptions { ClipPaths = true });
            if (pdf.NumberOfPages != nativeSources.Count)
            {
                Warn(null, "page-count-mismatch");
                return (tables, incomplete);
            }

            int candidateNumber = 0;
            for (int page = 1; page <= pdf.NumberOfPages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = nativeSources[page - 1];
                if (string.IsNullOrWhiteSpace(source.Text))
                {
                    continue;
                }

                try
                {
                    tables.AddRange(ExtractPage(pdf, nativePdf.GetPage(page), source, page,
                        ref candidateNumber, reason => Warn(page, reason), cancellationToken));
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    Warn(page, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            Warn(null, ex.GetType().Name);
        }

        return (tables, incomplete);
    }

    private static IReadOnlyList<DocumentSource> ExtractPage(PigDocument pdf, PdfPage nativePage,
        DocumentSource source, int page, ref int candidateNumber, Action<string> warn,
        CancellationToken cancellationToken)
    {
        var crop = nativePage.GetCropBox();
        if (!HasSupportedGeometry(nativePage, crop))
        {
            warn("unsupported-page-geometry");
            return [];
        }

        var candidates = ReadCandidates(pdf, page, ref candidateNumber, cancellationToken);
        var result = TableCandidateFilter.Filter(candidates);
        if (result.Events.Any(entry => entry.Reason is
            "ambiguous-overlap" or "invalid-cell-geometry" or "row-without-geometry"))
        {
            warn("ambiguous-or-invalid-grid");
        }

        var matched = MatchSources(result.Tables, nativePage, crop, source, page, warn, cancellationToken);
        return RemoveOverlappingSources(matched, warn);
    }

    private static bool HasSupportedGeometry(PdfPage page, Rectangle crop)
    {
        var media = page.GetMediaBox();
        // The PDF readers agree on ordinary, unrotated, origin-zero pages.
        return page.GetRotation() == 0 &&
            !(Math.Abs(crop.GetLeft()) > PageGeometryTolerance ||
              Math.Abs(crop.GetBottom()) > PageGeometryTolerance ||
              Math.Abs(media.GetLeft()) > PageGeometryTolerance ||
              Math.Abs(media.GetBottom()) > PageGeometryTolerance ||
              Math.Abs(crop.GetWidth() - media.GetWidth()) > PageGeometryTolerance ||
              Math.Abs(crop.GetHeight() - media.GetHeight()) > PageGeometryTolerance);
    }

    private static List<TableResult> ReadCandidates(PigDocument pdf, int page, ref int candidateNumber,
        CancellationToken cancellationToken)
    {
        var area = ObjectExtractor.Extract(pdf, page);
        var candidates = new List<TableResult>();
        var tables = new SpreadsheetExtractionAlgorithm().Extract(area)
            .OrderByDescending(t => t.Top)
            .ThenBy(t => t.Left);

        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = table.Rows.Select(row => row.Select(cell => new CellResult(
                cell.GetText(true), cell.IsSpanning, cell.IsPlaceholder,
                new Bounds(cell.Left, cell.Bottom, cell.Right, cell.Top))).ToArray()).ToArray();
            candidates.Add(new TableResult($"T{++candidateNumber}", page,
                new Bounds(table.Left, table.Bottom, table.Right, table.Top),
                table.RowCount, table.ColumnCount, rows));
        }

        return candidates;
    }

    private static List<DocumentSource> MatchSources(IReadOnlyList<TableResult> tables, PdfPage nativePage,
        Rectangle crop, DocumentSource source, int page, Action<string> warn, CancellationToken cancellationToken)
    {
        var matched = new List<DocumentSource>();
        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsOutsidePage(table.Bounds, crop))
            {
                warn("out-of-page-bounds");
                continue;
            }

            string regionText = ReadRegionText(nativePage, table.Bounds);
            var span = NativeTableSpanMatcher.Find(source.Text, regionText, table.Rows);
            if (span is not { } range)
            {
                warn("unmatched-native-span");
                continue;
            }

            matched.Add(CreateSource(source, page, matched.Count + 1, table, range));
        }

        return matched;
    }

    private static bool IsOutsidePage(Bounds bounds, Rectangle crop)
    {
        return bounds.Left < -PageBoundsTolerance || bounds.Bottom < -PageBoundsTolerance ||
            bounds.Right > crop.GetWidth() + PageBoundsTolerance || bounds.Top > crop.GetHeight() + PageBoundsTolerance;
    }

    private static string ReadRegionText(PdfPage page, Bounds bounds)
    {
        var rectangle = new Rectangle((float)bounds.Left, (float)bounds.Bottom,
            (float)(bounds.Right - bounds.Left), (float)(bounds.Top - bounds.Bottom));
        var strategy = new FilteredTextEventListener(new LocationTextExtractionStrategy(),
            new TextRegionEventFilter(rectangle));

        return ExtractionTextUtilities.Normalize(PdfTextExtractor.GetTextFromPage(page, strategy));
    }

    private static DocumentSource CreateSource(DocumentSource parent, int page, int tableNumber,
        TableResult table, (int Start, int Length) span)
    {
        string id = $"{parent.SourceId}-table-{tableNumber:D3}";
        string text = TableTextSerializer.Serialize($"{page}.{tableNumber}", table.Rows);
        var bounds = table.Bounds;

        return new DocumentSource(id, page, text, SourceExtractionStatus.Extracted)
        {
            TableRegion = new PdfTableRegion(parent.SourceId, span.Start, span.Length,
                bounds.Left, bounds.Bottom, bounds.Right, bounds.Top, table.RowCount, table.ColumnCount)
        };
    }

    private static IReadOnlyList<DocumentSource> RemoveOverlappingSources(
        IReadOnlyList<DocumentSource> matched, Action<string> warn)
    {
        // Exclude both reconstructions if they claim the same native text.
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < matched.Count; i++)
        {
            for (int j = i + 1; j < matched.Count; j++)
            {
                var first = matched[i];
                var second = matched[j];
                if (Overlaps(first.TableRegion!, second.TableRegion!))
                {
                    conflicts.Add(first.SourceId);
                    conflicts.Add(second.SourceId);
                }
            }
        }

        if (conflicts.Count > 0)
        {
            warn("overlapping-native-spans");
        }

        return matched.Where(source => !conflicts.Contains(source.SourceId)).ToArray();
    }

    private static bool Overlaps(PdfTableRegion first, PdfTableRegion second)
    {
        return first.NativeStartOffset < second.NativeStartOffset + second.NativeLength &&
            second.NativeStartOffset < first.NativeStartOffset + first.NativeLength;
    }
}
