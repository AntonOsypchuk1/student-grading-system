using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Models;
using SGS.Evidence;

namespace SGS.ServicesTests.Documents;

public sealed class LogicalDocumentStructureTests
{
    [Theory]
    [InlineData("|TP02|Open|\n|TP03|Closed|", "|TP04|Open|\n|TP05|Closed|")]
    [InlineData("|Action|Start|\n|Steps|First step|", "||Next step|\n|Result|Done|")]
    public void Adjacent_table_parts_share_logical_group_without_rewriting_sources(string firstRows, string secondRows)
    {
        var first = Table(1, firstRows);
        var second = Table(2, secondRows);
        DocumentBlock[] blocks = [Block(first), Block(second)];
        var sources = new[] { first, second };
        string text = string.Join("\n\n", blocks.Select(block => block.Text));
        var submission = new PreparedCase("case", "hash", text, ExtractionStatus.Complete,
            [], sources, [], Blocks: blocks);

        var input = PageInputComparison.BuildTextInput(submission, 2, structuredEvidence: true);
        var fragments = EvidenceFragmentCatalog.Create(input.Text);

        Assert.Null(input.Failure);
        Assert.Contains("[Table 2.1 continues 1.1]", input.Text);
        Assert.Contains("[PDF page 2]", input.Text);
        Assert.Single(fragments.Where(fragment => fragment.GroupStartOffset.HasValue)
            .Select(fragment => fragment.GroupStartOffset).Distinct());
        Assert.Equal("[Table 2.1]\n" + secondRows, second.Text);
        Assert.Equal(text, submission.Text);
        Assert.All(fragments, fragment => Assert.Equal(fragment.Text,
            input.Text.Substring(fragment.StartOffset, fragment.Text.Length)));
    }

    [Theory]
    [InlineData("|Id|Name|\n|1|User|", "|Id|Name|\n|2|Course|")]
    [InlineData("|1|User|\n|2|Course|", "|5|Date|\n|6|Status|")]
    public void Matching_geometry_without_row_continuity_does_not_link_tables(string firstRows, string secondRows)
    {
        var first = Table(1, firstRows);
        var second = Table(2, secondRows);
        var sources = new[] { first, second }.ToDictionary(source => source.SourceId);

        var groups = TableContinuationResolver.Resolve([Block(first), Block(second)], sources);

        Assert.Empty(groups);
    }

    [Fact]
    public void New_caption_or_section_prevents_linking_even_with_consecutive_identifiers()
    {
        var first = Table(1, "|1|A|\n|2|B|");
        var second = Table(2, "|3|C|\n|4|D|");
        var caption = new DocumentSource("caption", 2, "Another table", SourceExtractionStatus.Extracted);
        var sources = new[] { first, second, caption }.ToDictionary(source => source.SourceId);
        var paragraph = new DocumentBlock("caption", DocumentContentKind.Paragraph, caption.Text,
            null, caption.SourceId, 0);

        Assert.Empty(TableContinuationResolver.Resolve([Block(first), paragraph, Block(second)], sources));
        Assert.Empty(TableContinuationResolver.Resolve([Block(first), Block(second) with { SectionPath = "New section" }], sources));
    }

    [Fact]
    public void Page_boundaries_are_optional_and_source_spans_remain_valid()
    {
        var first = Table(1, "|1|A|\n|2|B|");
        var second = Table(2, "|3|C|\n|4|D|");
        var document = new ExtractedDocument("doc", DocumentProcessing.Models.DocumentFormat.Pdf, [first, second],
            [Block(first), Block(second)], ExtractionStatus.Complete, []);
        var options = new ChunkingOptions { MaxEstimatedTokens = 128, OverlapEstimatedTokens = 0 };
        var chunker = new StructureAwareChunker();

        Assert.Equal(2, chunker.Chunk(document, options).Count);
        var chunks = chunker.Chunk(document, options with { SplitAtPageBoundaries = false });

        var chunk = Assert.Single(chunks);
        Assert.Equal(new int?[] { 1, 2 }, chunk.Sources.Select(span => span.PageNumber));
        Assert.True(new EvidenceSourceResolver(document.Sources, document.Blocks).IsValid(chunks));
    }

    [Fact]
    public void Oversized_table_splits_between_rows_when_each_row_fits()
    {
        string[] rows = Enumerable.Range(1, 6).Select(index => $"|{index}|A multi word value|").ToArray();
        var source = Table(1, string.Join("\n", rows));
        var document = new ExtractedDocument("doc", DocumentProcessing.Models.DocumentFormat.Pdf, [source], [Block(source)],
            ExtractionStatus.Complete, []);
        var options = new ChunkingOptions { MaxEstimatedTokens = 16, OverlapEstimatedTokens = 0 };

        var chunks = new StructureAwareChunker().Chunk(document, options);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk => Assert.InRange(chunk.EstimatedTokens, 1, 16));
        Assert.Equal(source.Text, string.Join("\n", chunks.Select(chunk => chunk.Text)));
        Assert.True(new EvidenceSourceResolver(document.Sources, document.Blocks).IsValid(chunks));
        Assert.All(rows, row => Assert.Contains(chunks, chunk => chunk.Text.Contains(row, StringComparison.Ordinal)));
    }

    private static DocumentSource Table(int page, string rows) => new($"table-{page}", page,
        $"[Table {page}.1]\n{rows}", SourceExtractionStatus.Extracted)
    {
        TableRegion = new PdfTableRegion($"page-{page}", 0, rows.Length, 72, 80, 523, 770,
            rows.Split('\n').Length, 2)
    };

    private static DocumentBlock Block(DocumentSource source) => new($"block-{source.SourceId}",
        DocumentContentKind.Table, source.Text, null, source.SourceId, 0);
}
