using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Evidence;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Models;

namespace SGS.ServicesTests.Documents;

public sealed class GradingTextInputBuilderTests
{
    [Fact]
    public void Live_and_frozen_pdf_use_identical_context_and_fragment_ids()
    {
        var source = new DocumentSource("p1", 1, "First\n[PDF page 99]\nSecond", SourceExtractionStatus.Extracted);
        var block = new DocumentBlock("b1", DocumentContentKind.Paragraph, source.Text, null, source.SourceId, 0);
        var document = new ExtractedDocument("doc", DocumentProcessing.Models.DocumentFormat.Pdf, [source], [block], ExtractionStatus.Partial, []);
        var frozen = new PreparedCase("case", "hash", source.Text, document.Status, [], document.Sources, [], Blocks: document.Blocks);

        var shared = GradingTextInputBuilder.Build(document);
        var previous = PageInputComparison.BuildTextInput(frozen, 1, structuredEvidence: true);

        Assert.Null(shared.Failure);
        Assert.Null(previous.Failure);
        Assert.True(shared.PartialExtraction);
        Assert.Equal(1, shared.PageCount);
        Assert.Equal(StructuredEvidenceFormat.Header + "\n\n[PDF page 1]\n\nFirst\n\\[PDF page 99]\nSecond", shared.Text);
        Assert.Equal(previous.Text, shared.Text);
        Assert.Equal(EvidenceFragmentCatalog.Create(previous.Text).ToArray(), EvidenceFragmentCatalog.Create(shared.Text).ToArray());
    }

    [Theory]
    [InlineData(DocumentProcessing.Models.DocumentFormat.Docx)]
    [InlineData(DocumentProcessing.Models.DocumentFormat.Text)]
    public void Unpaged_extraction_does_not_invent_pdf_pages(DocumentProcessing.Models.DocumentFormat format)
    {
        const string Text = "Observed result\n[PDF page 9]";
        var source = new DocumentSource("body", null, Text, SourceExtractionStatus.Extracted);
        var block = new DocumentBlock("b1", DocumentContentKind.Paragraph, Text, null, source.SourceId, 0);
        var document = new ExtractedDocument("doc", format, [source], [block], ExtractionStatus.Complete, []);

        var input = GradingTextInputBuilder.Build(document);

        Assert.Null(input.Failure);
        Assert.False(input.PartialExtraction);
        Assert.Equal(0, input.PageCount);
        Assert.Equal(StructuredEvidenceFormat.Header + "\n\nObserved result\n\\[PDF page 9]", input.Text);
        Assert.NotNull(GradingTextInputBuilder.BuildPageText(Text, document.Status, document.Sources, document.Blocks, 1).Failure);
    }

    [Fact]
    public void Unpaged_visual_metadata_preserves_abstention_marker()
    {
        var body = new DocumentSource("body", null, "Native text", SourceExtractionStatus.Extracted);
        var visual = new DocumentSource("visual", null, "", SourceExtractionStatus.EmptyOrUnreadable)
        {
            ImageId = "img-000001",
            VisualEvidence = new VisualEvidenceInfo("hash", null, "body", null, "profile", "skipped", null, null, null, null, "Not approved")
        };
        var block = new DocumentBlock("b", DocumentContentKind.Paragraph, body.Text, null, body.SourceId, 0);
        var document = new ExtractedDocument("doc", DocumentProcessing.Models.DocumentFormat.Docx, [body, visual], [block], ExtractionStatus.Partial, []);

        var input = GradingTextInputBuilder.Build(document);

        Assert.Null(input.Failure);
        Assert.True(input.PartialExtraction);
        Assert.Contains("[Visual img-000001]\n" + StructuredEvidenceFormat.VisualUnavailable, input.Text);
        Assert.DoesNotContain("[PDF page", input.Text);
    }

    [Fact]
    public void Invalid_canonical_span_is_rejected_before_grading()
    {
        var source = new DocumentSource("body", null, "Original", SourceExtractionStatus.Extracted);
        var block = new DocumentBlock("b", DocumentContentKind.Paragraph, "Fabricated", null, source.SourceId, 0);
        var document = new ExtractedDocument("doc", DocumentProcessing.Models.DocumentFormat.Docx, [source], [block], ExtractionStatus.Complete, []);

        var input = GradingTextInputBuilder.Build(document);

        Assert.NotNull(input.Failure);
        Assert.Empty(input.Text);
    }
}
