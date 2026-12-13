using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.ServicesTests.Documents;

public sealed class EvidenceSourceResolverTests
{
    [Fact]
    public void Ocr_quote_preserves_source_location_and_rejects_invented_text()
    {
        const string text = "Adjacency state: FULL.";
        var source = new DocumentSource("ocr-p2", 2, text, SourceExtractionStatus.Extracted) { ImageId = "img-2" };
        var block = new DocumentBlock("b1", DocumentContentKind.OcrText, text, "Verification", source.SourceId, 0);
        var chunk = new DocumentChunk("c1", "doc", text, "Verification", 100,
            [new ChunkSourceSpan("b1", source.SourceId, 2, 0, text.Length)]);
        var resolver = new EvidenceSourceResolver([source], [block]);

        Assert.True(resolver.IsValid([chunk]));
        var citation = Assert.Single(resolver.Resolve("FULL", [chunk]));
        Assert.Equal("ocr-p2", citation.SourceId);
        Assert.Equal(2, citation.PageNumber);
        Assert.Equal("Verification", citation.SectionPath);
        Assert.Equal("img-2", citation.ImageId);
        Assert.Equal(EvidenceSourceKind.OcrText, citation.SourceKind);
        Assert.Equal("FULL", source.Text.Substring(citation.StartOffset, citation.Length));
        Assert.Empty(resolver.Resolve("invented quote", [chunk]));
        Assert.False(resolver.MatchesFullText(text + " fabricated evidence", [block]));
        Assert.False(resolver.IsValid([chunk with { Sources = [chunk.Sources[0] with { BlockId = "unknown" }] }]));
    }

    [Fact]
    public void Diagram_citations_identify_reconstruction_not_native_or_ocr_text()
    {
        var graph = new DiagramGraph([], [new DiagramEdge("n1", "n2", 0.9)]);
        string text = graph.ToEvidenceText();
        var source = new DocumentSource("diagram-img-1", 3, text, SourceExtractionStatus.Extracted)
        {
            Diagram = graph,
            ImageId = "img-1"
        };
        var chunk = new DocumentChunk("diagram-chunk", "doc", text, "Topology", 100,
            [new ChunkSourceSpan("diagram-img-1", source.SourceId, 3, 0, text.Length)]);
        var block = new DocumentBlock("diagram-img-1", DocumentContentKind.Diagram, text, "Topology", source.SourceId, 0);
        var resolver = new EvidenceSourceResolver([source], [block]);

        var citation = Assert.Single(resolver.Resolve("n1 --- n2", [chunk]));
        Assert.Equal(EvidenceSourceKind.DiagramReconstruction, citation.SourceKind);
        Assert.Equal("img-1", citation.ImageId);
        Assert.Equal(3, citation.PageNumber);
    }
}
