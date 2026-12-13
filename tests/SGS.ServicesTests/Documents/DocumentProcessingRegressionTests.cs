using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Services.Processing;
using Format = SGS.DocumentProcessing.Models.DocumentFormat;

namespace SGS.ServicesTests.Documents;

public sealed class DocumentProcessingRegressionTests
{
    [Fact]
    public void Chunk_ids_text_offsets_and_token_budgets_match_the_reference_algorithm()
    {
        const string first = "alpha beta gamma\none two three four five six";
        string second = string.Concat(Enumerable.Repeat("😀", 10)) + " end";
        var document = new ExtractedDocument("fixture", Format.Pdf,
            [new("page-1", 1, first, SourceExtractionStatus.Extracted),
                new("page-2", 2, second, SourceExtractionStatus.Extracted)],
            [new("b1", DocumentContentKind.Paragraph, "alpha beta gamma", "A", "page-1", 0),
                new("b2", DocumentContentKind.Paragraph, "one two three four five six", "A", "page-1", 17),
                new("b3", DocumentContentKind.Paragraph, second, "B", "page-2", 0)],
            ExtractionStatus.Complete, []);
        var options = new ChunkingOptions { MaxEstimatedTokens = 12, OverlapEstimatedTokens = 4 };

        var chunks = new StructureAwareChunker().Chunk(document, options);

        Assert.Collection(chunks,
            chunk => AssertChunk(chunk, "c-76ae607f0193b902", "alpha beta gamma", "A", 9,
                [new("b1", "page-1", 1, 0, 16)]),
            chunk => AssertChunk(chunk, "c-df1ebcd87626037a", "gamma\none two three", "A", 10,
                [new("b1", "page-1", 1, 11, 5), new("b2", "page-1", 1, 17, 13)]),
            chunk => AssertChunk(chunk, "c-dc7d29ef4d979a7f", "three four five six", "A", 11,
                [new("b2", "page-1", 1, 25, 19)]),
            chunk => AssertChunk(chunk, "c-8edb98935ffc6336", string.Concat(Enumerable.Repeat("😀", 8)), "B", 12,
                [new("b3", "page-2", 2, 0, 16)]),
            chunk => AssertChunk(chunk, "c-c46f45c19ed64f62", "😀😀 end", "B", 6,
                [new("b3", "page-2", 2, 16, 8)]));
    }

    [Fact]
    public async Task Duplicate_images_share_recognition_but_preserve_each_occurrence_and_document_scope()
    {
        var native = CreateDocument();
        var ocr = new FakeOcr(new(OcrStatus.Recognized, "Router output") { MeanConfidence = .8f });
        var diagrams = new FakeDiagram(_ => CreateGraph());
        using var processor = CreateProcessor(native, ocr, diagrams);

        var textOnly = await processor.ProcessAsync("report.pdf", [1]);
        Assert.Equal(0, ocr.Calls);
        Assert.Equal(0, diagrams.Calls);
        Assert.Empty(textOnly.Document.OcrResults);

        var first = await processor.ProcessWithOcrAsync("report.pdf", [1]);
        Assert.Equal(2, ocr.Calls); // PNG occurrences are cached, JPEG has a separate key.
        Assert.Equal(2, diagrams.Calls);
        Assert.Equal(ExtractionStatus.Partial, first.Document.Status);
        Assert.Equal(new[] { "page-1", "page-2", "ocr-img-1", "diagram-img-1", "ocr-img-2", "diagram-img-2",
            "ocr-img-4", "diagram-img-4" }, first.Document.Sources.Select(source => source.SourceId));
        Assert.Equal(new[] { OcrStatus.Recognized, OcrStatus.Recognized, OcrStatus.Skipped, OcrStatus.Recognized },
            first.Document.OcrResults.Select(result => result.Status));
        Assert.Equal(2, first.Document.Resolve("ocr-img-2").PageNumber);
        Assert.Equal(2, first.Document.Resolve("diagram-img-2").PageNumber);
        Assert.Equal("B", first.Document.Blocks.Single(block => block.BlockId == "ocr-img-2").SectionPath);
        Assert.Equal(native.Sources, first.Document.Sources.Take(2).ToArray());
        Assert.Equal(native.Blocks, first.Document.Blocks.Take(2).ToArray());
        Assert.All(first.Chunks, chunk => Assert.All(chunk.Sources, span =>
            Assert.Contains(first.Document.Resolve(span.SourceId).Text.Substring(span.StartOffset, span.Length),
                chunk.Text, StringComparison.Ordinal)));

        var second = await processor.ProcessWithOcrAsync("report.pdf", [1]);
        Assert.Equal(4, ocr.Calls);
        Assert.Equal(4, diagrams.Calls);
        Assert.Equal(first.Chunks.Select(chunk => chunk.ChunkId), second.Chunks.Select(chunk => chunk.ChunkId));
        Assert.Equal(2, native.Sources.Count);
        Assert.Empty(native.OcrResults);
    }

    [Fact]
    public async Task Failed_ocr_does_not_prevent_diagram_evidence_and_diagram_failures_are_reported_per_occurrence()
    {
        var document = CreateDocument();
        var ocr = new FakeOcr(new(OcrStatus.Failed, Reason: "test failure"));
        var diagrams = new FakeDiagram(image => image.ContentType == "image/png"
            ? throw new InvalidDataException("test failure")
            : CreateGraph());
        using var processor = CreateProcessor(document, ocr, diagrams);

        var result = await processor.ProcessWithOcrAsync("report.pdf", [1]);

        Assert.Equal(2, ocr.Calls);
        Assert.Equal(3, diagrams.Calls); // Exceptions are not cached.
        Assert.DoesNotContain(result.Document.Blocks, block => block.Kind == DocumentContentKind.OcrText);
        Assert.Equal("diagram-img-4", Assert.Single(result.Document.Blocks,
            block => block.Kind == DocumentContentKind.Diagram).BlockId);
        Assert.Equal(new[]
        {
            "OCR failed for img-1: test failure",
            "Diagram recognition failed for img-1 (InvalidDataException).",
            "OCR failed for img-2: test failure",
            "Diagram recognition failed for img-2 (InvalidDataException).",
            "OCR failed for img-4: test failure"
        }, result.Document.Warnings);
        Assert.Equal(ExtractionStatus.Partial, result.Document.Status);
    }

    [Fact]
    public async Task Diagram_cancellation_is_not_converted_into_a_warning()
    {
        using var processor = CreateProcessor(CreateDocument(), new FakeOcr(new(OcrStatus.NoText)),
            new FakeDiagram(_ => throw new OperationCanceledException()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ProcessWithOcrAsync("report.pdf", [1]));
    }

    [Fact]
    public async Task Ocr_configuration_validation_preserves_unsupported_format_short_circuit()
    {
        using var provider = new TesseractImageOcrProvider(new TesseractOcrOptions { ImageScaleFactor = 0 });
        var image = CreateDocument().Images[0];

        var skipped = await provider.RecognizeAsync(image with { ContentType = "image/jp2" });
        Assert.Equal(OcrStatus.Skipped, skipped.Status);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.RecognizeAsync(image));
        Assert.Equal("Invalid DocumentOcr configuration.", error.Message);
    }

    [Fact]
    public void Processor_does_not_dispose_an_injected_ocr_provider()
    {
        using var ocr = new FakeOcr(new(OcrStatus.NoText));
        var processor = CreateProcessor(CreateDocument(), ocr, new FakeDiagram(_ => null));

        processor.Dispose();

        Assert.False(ocr.Disposed);
    }

    private static void AssertChunk(DocumentChunk chunk, string id, string text, string section, int budget,
        ChunkSourceSpan[] spans)
    {
        Assert.Equal(id, chunk.ChunkId);
        Assert.Equal("fixture", chunk.DocumentId);
        Assert.Equal(text, chunk.Text);
        Assert.Equal(section, chunk.SectionPath);
        Assert.Equal(budget, chunk.EstimatedTokens);
        Assert.Equal(spans, chunk.Sources.ToArray());
    }

    private static DocumentProcessor CreateProcessor(ExtractedDocument document, FakeOcr ocr, FakeDiagram diagrams) =>
        new([new FakeExtractor(document)], new StructureAwareChunker(), new PassThroughImageExtractor(), ocr, diagrams);

    private static ExtractedDocument CreateDocument() => new("fixture", Format.Pdf,
        [new("page-1", 1, "Native first", SourceExtractionStatus.Extracted, true),
            new("page-2", 2, "Native second", SourceExtractionStatus.Extracted, true)],
        [new("b1", DocumentContentKind.Paragraph, "Native first", "A", "page-1", 0),
            new("b2", DocumentContentKind.Paragraph, "Native second", "B", "page-2", 0)],
        ExtractionStatus.Partial, [])
    {
        Images = [
            new("img-1", "page-1", 1, "A", "image/png", 200, 200, null, [1, 2, 3]),
            new("img-2", "page-2", 2, "B", "image/png", 200, 200, null, [1, 2, 3]),
            new("img-3", "page-2", 2, "B", "image/png", 200, 200, null, [1, 2, 3]) { IsLikelyDecorative = true },
            new("img-4", "page-2", 2, "B", "image/jpeg", 200, 200, null, [1, 2, 3])]
    };

    private static DiagramGraph CreateGraph() => new(
        [new("n1", "R1", .9f, new(0, 0, 20, 20)), new("n2", "R2", .9f, new(40, 0, 20, 20))],
        [new("n1", "n2", .95)]);

    private sealed class FakeExtractor(ExtractedDocument document) : IStructuredDocumentTextExtractor
    {
        public bool CanExtract(string filePath) => true;

        public Task<string> ExtractTextAsync(byte[] fileBytes, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Join("\n", document.Blocks.Select(block => block.Text)));

        public Task<ExtractedDocument> ExtractStructuredAsync(byte[] fileBytes,
            CancellationToken cancellationToken = default) => Task.FromResult(document);
    }

    private sealed class PassThroughImageExtractor : IDocumentImageExtractor
    {
        public ExtractedDocument ExtractImages(byte[] fileBytes, ExtractedDocument document,
            CancellationToken cancellationToken = default) => document;
    }

    private sealed class FakeOcr(OcrRecognition result) : IImageOcrProvider, IDisposable
    {
        public int Calls { get; private set; }
        public bool Disposed { get; private set; }

        public Task<OcrRecognition> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(result);
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeDiagram(Func<DocumentImage, DiagramGraph?> recognize) : IDiagramRecognizer
    {
        public int Calls { get; private set; }

        public Task<DiagramGraph?> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(recognize(image));
        }
    }
}
