using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using Microsoft.Extensions.Logging.Abstractions;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Extraction.Tables;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.ServicesTests.Documents;

public sealed class PdfTableIntegrationTests
{
    [Fact]
    public async Task Structured_pdf_replaces_native_grid_without_losing_page_provenance()
    {
        byte[] bytes = CreatePdf();
        var extractor = new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance);
        var doc = await extractor.ExtractStructuredAsync(bytes);
        var table = Assert.Single(doc.Blocks.Where(b => b.Kind == DocumentContentKind.Table));
        var source = doc.Resolve(table.SourceId);
        var region = Assert.IsType<PdfTableRegion>(source.TableRegion);
        var parent = doc.Resolve(region.ParentSourceId);
        Assert.Equal(1, source.PageNumber);
        Assert.Equal(1, parent.PageNumber);
        Assert.Equal(3, region.RowCount);
        Assert.Equal(3, region.ColumnCount);
        Assert.Equal("[Table 1.1]\n|Field|PK|FK|\n|PurchaseKey|+||\n|UserKey||+|", table.Text);
        Assert.Contains("PurchaseKey", parent.Text.Substring(region.NativeStartOffset, region.NativeLength));
        Assert.Contains("UserKey", parent.Text.Substring(region.NativeStartOffset, region.NativeLength));
        Assert.DoesNotContain(doc.Blocks.Where(b => b.Kind != DocumentContentKind.Table),
            b => b.Text.Contains("PurchaseKey") || b.Text.Contains("UserKey"));
        Assert.Equal(new[] { "Task 1. Database", "Schema description", table.Text, "After the table" },
            doc.Blocks.Select(b => b.Text));
        Assert.Equal("Task 1. Database", table.SectionPath);

        // The raw source and legacy extraction API remain byte-for-byte compatible.
        Assert.Equal(parent.Text + Environment.NewLine, await extractor.ExtractTextAsync(bytes));
        foreach (var block in doc.Blocks)
        {
            Assert.Equal(block.Text, doc.Resolve(block.SourceId).Text.Substring(block.StartOffset, block.Length));
        }

        // The image extractor must no longer assume exactly one source per page.
        var enriched = new DocumentImageExtractor().ExtractImages(bytes, doc);
        var chunks = new StructureAwareChunker().Chunk(enriched);
        var resolver = new EvidenceSourceResolver(enriched.Sources, enriched.Blocks);
        Assert.True(resolver.IsValid(chunks));
        Assert.True(resolver.MatchesFullText(string.Join("\n\n", enriched.Blocks.Select(b => b.Text)), enriched.Blocks));
        Assert.Contains(resolver.Resolve("PurchaseKey", chunks), citation =>
            citation.SourceId == source.SourceId && citation.PageNumber == 1);
    }

    [Fact]
    public async Task Rotated_page_falls_back_to_native_text_without_replacement()
    {
        byte[] bytes = CreatePdf(rotated: true);
        var extractor = new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance);
        var doc = await extractor.ExtractStructuredAsync(bytes);
        Assert.Equal(ExtractionStatus.Partial, doc.Status);
        Assert.DoesNotContain(doc.Blocks, b => b.Kind == DocumentContentKind.Table);
        Assert.Contains(doc.Warnings, w => w.Contains("unsupported-page-geometry"));
        Assert.Contains("PurchaseKey", Assert.Single(doc.Sources).Text);
    }

    [Fact]
    public void Native_span_matching_rejects_duplicates_partial_lines_and_missing_cell_content()
    {
        CellResult Cell(string text) => new(text, false, false, new Bounds(0, 0, 1, 1));
        CellResult[][] rows = [[Cell("Field"), Cell("PK")], [Cell("Id"), Cell("+")]];
        const string region = "Field PK\nId +";
        const string page = "Heading\nField PK\nId +\nAfter";
        var match = NativeTableSpanMatcher.Find(page, region, rows);
        Assert.NotNull(match);
        Assert.Equal(region, page.Substring(match!.Value.Start, match.Value.Length));
        Assert.Null(NativeTableSpanMatcher.Find(page + "\n" + region, region, rows));
        Assert.Null(NativeTableSpanMatcher.Find("Before " + region, region, rows));
        Assert.Null(NativeTableSpanMatcher.Find(page, region, [[Cell("Field"), Cell("PK")], [Cell("Id"), Cell("")]]));
        Assert.Null(NativeTableSpanMatcher.Find(page, "PK Field\nId +", rows));
    }

    [Fact]
    public void Native_span_matching_accepts_only_explicit_typographic_equivalences()
    {
        CellResult Cell(string text) => new(text, false, false, new Bounds(0, 0, 1, 1));
        const string region = "№ Value\n1 0 … 100";
        CellResult[][] rows = [[Cell("No"), Cell("Value")], [Cell("1"), Cell("0 ... 100")]];
        Assert.NotNull(NativeTableSpanMatcher.Find(region, region, rows));
        Assert.Null(NativeTableSpanMatcher.Find(region, region,
            [[Cell("No"), Cell("Value")], [Cell("1"), Cell("0 ... 101")]]));
    }

    private static byte[] CreatePdf(bool rotated = false)
    {
        using var stream = new MemoryStream();
        using (var pdf = new PdfDocument(new PdfWriter(stream)))
        {
            var page = pdf.AddNewPage();
            if (rotated)
            {
                page.SetRotation(90);
            }

            var canvas = new PdfCanvas(page);
            var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
            void Draw(float x, float y, string text) => canvas.BeginText().SetFontAndSize(font, 11)
                .MoveText(x, y).ShowText(text).EndText();
            Draw(50, 740, "Task 1. Database");
            Draw(50, 715, "Schema description");
            for (int i = 0; i <= 3; i++)
            {
                canvas.MoveTo(50, 690 - i * 24).LineTo(410, 690 - i * 24);
            }

            foreach (float x in new[] { 50f, 230f, 320f, 410f })
            {
                canvas.MoveTo(x, 690).LineTo(x, 618);
            }

            canvas.Stroke();
            Draw(55, 675, "Field");
            Draw(235, 675, "PK");
            Draw(325, 675, "FK");
            Draw(55, 651, "PurchaseKey");
            Draw(235, 651, "+");
            Draw(55, 627, "UserKey");
            Draw(325, 627, "+");
            Draw(50, 590, "After the table");
        }
        return stream.ToArray();
    }
}
