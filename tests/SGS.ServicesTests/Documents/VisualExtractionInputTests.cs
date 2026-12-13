using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Models;
using SGS.Evidence;
using ProcessingFormat = SGS.DocumentProcessing.Models.DocumentFormat;

namespace SGS.ServicesTests.Documents;

public sealed class VisualExtractionInputTests
{
    [Fact]
    public void Availability_is_included_for_ocr_and_for_images_without_any_canonical_block()
    {
        var page = new DocumentSource("page", 1, "Native", SourceExtractionStatus.Extracted);
        var ocr = new DocumentSource("ocr", 1, "OCR output", SourceExtractionStatus.Extracted) { ImageId = "img-000001" };
        var skipped = new VisualEvidenceInfo("hash", null, "page", null, "profile", "skipped", null, null, null, null, "Not approved");
        var first = new DocumentSource("visual1", 1, "", SourceExtractionStatus.EmptyOrUnreadable)
        { ImageId = "img-000001", VisualEvidence = skipped };
        var second = first with { SourceId = "visual2", ImageId = "img-000002" };
        DocumentBlock[] blocks = [new("b1", DocumentContentKind.Paragraph, page.Text, null, page.SourceId, 0),
            new("b2", DocumentContentKind.OcrText, ocr.Text, null, ocr.SourceId, 0)];
        var submission = new PreparedCase("case", "hash", string.Join("\n\n", blocks.Select(b => b.Text)),
            ExtractionStatus.Partial, [], [page, ocr, first, second], [], Blocks: blocks);
        var result = PageInputComparison.BuildTextInput(submission, 1, structuredEvidence: true);
        Assert.Null(result.Failure);
        Assert.Contains("[OCR img-000001]\n" + StructuredEvidenceFormat.VisualUnavailable + "\nOCR output", result.Text);
        Assert.Contains("[Visual img-000002]\n" + StructuredEvidenceFormat.VisualUnavailable, result.Text);
        Assert.DoesNotContain("[Visual img-000001]", result.Text);
        Assert.Equal("Native\n\nOCR output", submission.Text);
        Assert.Equal(2, submission.Blocks!.Count);
        Assert.DoesNotContain(StructuredEvidenceFormat.VisualUnavailable, PageInputComparison.BuildTextInput(submission, 1).Text);
    }

    [Theory]
    [InlineData("readable", false, false, StructuredEvidenceFormat.VisualProvisional)]
    [InlineData("readable", true, false, StructuredEvidenceFormat.VisualLimited)]
    [InlineData("readable", true, true, StructuredEvidenceFormat.VisualUncertain)]
    [InlineData("partial", false, false, StructuredEvidenceFormat.VisualUncertain)]
    [InlineData("unreadable", true, false, StructuredEvidenceFormat.VisualUnavailable)]
    public void Visual_status_distinguishes_caveats_from_explicit_extraction_failure(
        string readability, bool hasLimitations, bool hasUnresolved, string expected)
    {
        var evidence = new VisualRecognition("diagram", readability,
            readability == "unreadable" ? [] : ["Observed output"], [],
            hasLimitations ? ["Some details are not shown."] : [])
        {
            UnresolvedRelationships = hasUnresolved ? [new("Connector", "Endpoint unclear")] : []
        };
        var visual = new VisualEvidenceInfo("hash", null, "page", null, "profile", "completed",
            "model", "provider", null, evidence, null);
        var source = new DocumentSource("ocr", 1, "OCR output", SourceExtractionStatus.Extracted)
        {
            ImageId = "img-000001"
        };
        var block = new DocumentBlock("b", DocumentContentKind.OcrText, source.Text, null, source.SourceId, 0);

        string text = StructuredEvidenceSerializer.SerializeBlock(block, source, visual: visual);

        Assert.Equal($"[OCR img-000001]\n{expected}\nOCR output\n[/]", text);
    }

    [Fact]
    public void Visual_chunks_preserve_complete_relationship_lines_when_they_fit()
    {
        string text = string.Join('\n', Enumerable.Range(1, 16).Select(i => $"Reported relationship: node {i} -> next node"));
        var source = new DocumentSource("visual", 1, text, SourceExtractionStatus.Extracted);
        var block = new DocumentBlock("visual", DocumentContentKind.VisualEvidence, text, null, source.SourceId, 0);
        var document = new ExtractedDocument("doc", ProcessingFormat.Pdf, [source], [block], ExtractionStatus.Partial, []);
        var options = new ChunkingOptions { MaxEstimatedTokens = 64, OverlapEstimatedTokens = 16 };
        var chunks = new StructureAwareChunker().Chunk(document, options);
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk =>
        {
            Assert.InRange(chunk.EstimatedTokens, 1, 64);
            Assert.All(chunk.Text.Split('\n'), line => Assert.StartsWith("Reported relationship:", line));
            Assert.All(chunk.Text.Split('\n'), line => Assert.EndsWith("next node", line));
        });
    }
}
