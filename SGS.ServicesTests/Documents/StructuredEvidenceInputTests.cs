using SGS.DocumentProcessing.Models;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Models;
using SGS.Evidence;
using SGS.Grading;

namespace SGS.ServicesTests.Documents;

public sealed class StructuredEvidenceInputTests
{
    [Fact]
    public void Compact_input_preserves_table_rows_and_marks_visual_evidence()
    {
        const string Table = "[Table 1.1]\n|Field|PK|FK|\n|Id|+||";
        var page = new DocumentSource("page", 1, "Caption\nField PK FK\nId +", SourceExtractionStatus.Extracted);
        var table = new DocumentSource("table", 1, Table, SourceExtractionStatus.Extracted)
        {
            TableRegion = new PdfTableRegion("page", 8, page.Text.Length - 8, 1, 1, 100, 100, 2, 3)
        };
        var ocr = new DocumentSource("ocr", 1, "Observed output", SourceExtractionStatus.Extracted)
        {
            ImageId = "img-000001"
        };
        DocumentBlock[] blocks =
        [
            new("b0", DocumentContentKind.Paragraph, "Caption", null, page.SourceId, 0),
            new("b1", DocumentContentKind.Table, table.Text, null, table.SourceId, 0),
            new("b2", DocumentContentKind.OcrText, ocr.Text, null, ocr.SourceId, 0)
        ];
        var submission = new PreparedCase("case", "hash", string.Join("\n\n", blocks.Select(block => block.Text)),
            ExtractionStatus.Partial, [], [page, table, ocr], [], Blocks: blocks);

        var input = PageInputComparison.BuildTextInput(submission, 1, structuredEvidence: true);

        Assert.Null(input.Failure);
        Assert.Equal(StructuredEvidenceFormat.Header + "\n\n[PDF page 1]\n\nCaption\n\n" +
            Table + "\n\n[OCR img-000001]\nObserved output\n[/]", input.Text);
        Assert.DoesNotContain(StructuredEvidenceFormat.Header, submission.Text);
        Assert.DoesNotContain("Field PK FK", input.Text);
        Assert.Equal(PageInputContract.StructuredPrompt, PageInputContract.PromptFor(input.Text));
    }

    [Fact]
    public void Student_marker_like_lines_are_escaped_without_changing_canonical_source()
    {
        const string Text = "[PDF page 99]\n[Table 8.1]\n[OCR img-000002]\n[/]\nResult";
        var source = new DocumentSource("page", 1, Text, SourceExtractionStatus.Extracted);
        var submission = Submission((source, DocumentContentKind.Paragraph));

        var input = PageInputComparison.BuildTextInput(submission, 1, structuredEvidence: true);

        Assert.Null(input.Failure);
        Assert.Contains("\\[PDF page 99]\n\\[Table 8.1]\n\\[OCR img-000002]\n\\[/]\nResult", input.Text);
        Assert.Equal(Text, submission.Text);
        Assert.All(EvidenceFragmentCatalog.Create(input.Text), fragment => Assert.Null(fragment.GroupStartOffset));
    }

    [Fact]
    public void Legacy_input_remains_unchanged_and_invalid_spans_are_rejected_in_both_modes()
    {
        var source = new DocumentSource("page", 1, "Original text", SourceExtractionStatus.Extracted);
        var submission = Submission((source, DocumentContentKind.Paragraph));

        Assert.Equal("[PDF page 1]\n\nOriginal text", PageInputComparison.BuildTextInput(submission, 1).Text);
        var corrupted = submission with { Text = "Different" };
        Assert.NotNull(PageInputComparison.BuildTextInput(corrupted, 1).Failure);
        Assert.NotNull(PageInputComparison.BuildTextInput(corrupted, 1, structuredEvidence: true).Failure);
    }

    private static PreparedCase Submission(params (DocumentSource Source, DocumentContentKind Kind)[] parts)
    {
        var blocks = parts.Select((part, index) => new DocumentBlock($"b{index}", part.Kind,
            part.Source.Text, null, part.Source.SourceId, 0)).ToArray();
        return new("case", "hash", string.Join("\n\n", blocks.Select(block => block.Text)),
            ExtractionStatus.Partial, [], parts.Select(part => part.Source).ToArray(), [], Blocks: blocks);
    }
}
