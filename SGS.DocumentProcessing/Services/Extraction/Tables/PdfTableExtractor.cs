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
    public static (IReadOnlyList<DocumentSource> Sources, bool Incomplete) Extract(
        byte[] bytes, PdfDocument nativePdf, IReadOnlyList<DocumentSource> nativeSources,
        List<string> warnings, CancellationToken cancellationToken)
    {
        var tables = new List<DocumentSource>();
        bool incomplete = false;
        void Warn(int? page, string reason)
        {
            incomplete = true;
            warnings.Add($"PDF{(page is int n ? $" page {n}" : "")}: table reconstruction incomplete ({reason}); native text retained for unresolved regions.");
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
                    var nativePage = nativePdf.GetPage(page);
                    var crop = nativePage.GetCropBox();
                    var media = nativePage.GetMediaBox();
                    // The two readers' coordinate systems are aligned for the ordinary
                    // unrotated, origin-zero pages used by this extraction profile.
                    // Do not suppress native text on unsupported page geometry.
                    if (nativePage.GetRotation() != 0 || Math.Abs(crop.GetLeft()) > 0.01 ||
                        Math.Abs(crop.GetBottom()) > 0.01 || Math.Abs(media.GetLeft()) > 0.01 ||
                        Math.Abs(media.GetBottom()) > 0.01 || Math.Abs(crop.GetWidth() - media.GetWidth()) > 0.01 ||
                        Math.Abs(crop.GetHeight() - media.GetHeight()) > 0.01)
                    {
                        Warn(page, "unsupported-page-geometry");
                        continue;
                    }

                    PageArea area = ObjectExtractor.Extract(pdf, page);
                    var candidates = new List<TableResult>();
                    foreach (var table in new SpreadsheetExtractionAlgorithm().Extract(area)
                        .OrderByDescending(t => t.Top).ThenBy(t => t.Left))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var rows = table.Rows.Select(row => row.Select(cell => new CellResult(
                            cell.GetText(true), cell.IsSpanning, cell.IsPlaceholder,
                            new Bounds(cell.Left, cell.Bottom, cell.Right, cell.Top))).ToArray()).ToArray();
                        candidates.Add(new TableResult($"T{++candidateNumber}", page,
                            new Bounds(table.Left, table.Bottom, table.Right, table.Top),
                            table.RowCount, table.ColumnCount, rows, ""));
                    }
                    var result = TableCandidateFilter.Filter(candidates);
                    if (result.Events.Any(e => e.Reason is "ambiguous-overlap" or "invalid-cell-geometry" or "row-without-geometry"))
                    {
                        Warn(page, "ambiguous-or-invalid-grid");
                    }

                    var matched = new List<DocumentSource>();
                    foreach (var table in result.Tables)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var bounds = table.Bounds;
                        if (bounds.Left < -0.5 || bounds.Bottom < -0.5 ||
                            bounds.Right > crop.GetWidth() + 0.5 || bounds.Top > crop.GetHeight() + 0.5)
                        {
                            Warn(page, "out-of-page-bounds");
                            continue;
                        }
                        var rect = new Rectangle((float)bounds.Left, (float)bounds.Bottom,
                            (float)(bounds.Right - bounds.Left), (float)(bounds.Top - bounds.Bottom));
                        var strategy = new FilteredTextEventListener(new LocationTextExtractionStrategy(),
                            new TextRegionEventFilter(rect));
                        string region = ExtractionTextUtilities.Normalize(PdfTextExtractor.GetTextFromPage(nativePage, strategy));
                        var span = NativeTableSpanMatcher.Find(source.Text, region, table.Rows);
                        if (span is not { } range)
                        {
                            Warn(page, "unmatched-native-span");
                            continue;
                        }
                        string id = $"{source.SourceId}-table-{matched.Count + 1:D3}";
                        // Page-qualified ID is stable and compact; no XML/cell metadata in the prompt.
                        string compact = TableNormalizer.Render($"{page}.{matched.Count + 1}", page,
                            bounds, table.Rows, []).Compact;
                        matched.Add(new DocumentSource(id, page, compact, SourceExtractionStatus.Extracted)
                        {
                            TableRegion = new PdfTableRegion(source.SourceId, range.Start, range.Length,
                                bounds.Left, bounds.Bottom, bounds.Right, bounds.Top, table.RowCount, table.ColumnCount)
                        });
                    }

                    // A matching interval may not be claimed by two reconstructions.
                    // Exclude all conflicts rather than deciding which interpretation is correct.
                    var conflicts = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < matched.Count; i++)
                    for (int j = i + 1; j < matched.Count; j++)
                    {
                        var a = matched[i].TableRegion!;
                        var b = matched[j].TableRegion!;
                        if (a.NativeStartOffset < b.NativeStartOffset + b.NativeLength &&
                            b.NativeStartOffset < a.NativeStartOffset + a.NativeLength)
                        {
                            conflicts.Add(matched[i].SourceId);
                            conflicts.Add(matched[j].SourceId);
                        }
                    }
                    if (conflicts.Count > 0)
                    {
                        Warn(page, "overlapping-native-spans");
                    }

                    tables.AddRange(matched.Where(t => !conflicts.Contains(t.SourceId)));
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    Warn(page, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn(null, ex.GetType().Name);
        }
        return (tables, incomplete);
    }
}
