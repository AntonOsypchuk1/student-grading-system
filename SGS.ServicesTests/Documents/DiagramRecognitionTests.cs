using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.ServicesTests.Documents;

public sealed class DiagramRecognitionTests
{
    private static async Task<ExtractedDocument> ExtractImages(string file)
    {
        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Documents", "Fixtures", file));
        var native = await new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance)
            .ExtractStructuredAsync(bytes);
        return new DocumentImageExtractor().ExtractImages(bytes, native);
    }

    // The expected topology sizes were inspected in the four existing lab PDFs.
    // Probe every embedded image, including non-diagram screenshots.
    [OpenCvTheory]
    [InlineData("lab1.pdf", "2:1,3:2")]
    [InlineData("lab2.pdf", "7:6")]
    [InlineData("lab3.pdf", "12:11")]
    [InlineData("lab4.pdf", "12:11")]
    public async Task GNS3_geometry_recovers_expected_graphs_without_classifying_other_images(string file, string expected)
    {
        var document = await ExtractImages(file);
        var recognizer = new OpenCvDiagramRecognizer(new LabelOcr());
        var graphs = new List<DiagramGraph>();
        foreach (var image in document.Images)
        {
            var graph = await recognizer.RecognizeAsync(image);
            if (graph is not null)
            {
                graphs.Add(graph);
            }
        }
        Assert.Equal(expected, string.Join(",", graphs.OrderBy(g => g.Nodes.Count)
            .Select(g => $"{g.Nodes.Count}:{g.Edges.Count}")));
        foreach (var graph in graphs)
        {
            Assert.Equal(graph.Nodes.Count, graph.Nodes.Select(n => n.Id).Distinct().Count());
            Assert.All(graph.Edges, edge =>
            {
                Assert.Contains(graph.Nodes, n => n.Id == edge.From);
                Assert.Contains(graph.Nodes, n => n.Id == edge.To);
                Assert.NotEqual(edge.From, edge.To);
                Assert.InRange(edge.LineCoverage, .85, 1);
            });
            // IDs follow icon position, ordered top to bottom and left to right.
            string expectedEdges = graph.Nodes.Count switch
            {
                2 => "n1-n2",
                3 => "n1-n3,n2-n3",
                7 => "n1-n2,n2-n3,n2-n4,n3-n5,n5-n6,n5-n7",
                12 => "n1-n2,n2-n3,n2-n4,n3-n6,n4-n8,n5-n6,n6-n7,n6-n9,n8-n10,n10-n11,n10-n12",
                _ => throw new InvalidDataException("Unexpected graph.")
            };
            Assert.Equal(expectedEdges, string.Join(",", graph.Edges.Select(e => $"{e.From}-{e.To}")));
        }
    }

    [OpenCvFact]
    public async Task Diagram_evidence_survives_empty_ocr_and_preserves_chunk_provenance()
    {
        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Documents", "Fixtures", "lab1.pdf"));
        using var processor = new DocumentProcessor(
            [new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance)],
            new StructureAwareChunker(), ocrProvider: new LabelOcr(),
            diagramRecognizer: new OpenCvDiagramRecognizer(new LabelOcr()));
        var native = await processor.ProcessAsync("lab1.pdf", bytes);
        Assert.DoesNotContain(native.Document.Sources, s => s.Diagram is not null);
        var result = await processor.ProcessWithOcrAsync("lab1.pdf", bytes);
        var sources = result.Document.Sources.Where(s => s.Diagram is not null).ToArray();
        Assert.Equal(2, sources.Length);
        Assert.Equal(ExtractionStatus.Partial, result.Document.Status);
        Assert.All(sources, source =>
        {
            Assert.NotNull(source.ImageId);
            Assert.Contains("flowchart LR", source.Text);
            Assert.Contains(result.Chunks, c => c.Sources.Any(s => s.SourceId == source.SourceId));
            Assert.Contains(result.Document.OcrResults, r => r.ImageId == source.ImageId && r.Status == OcrStatus.NoText);
        });
        Assert.All(result.Chunks, chunk => Assert.All(chunk.Sources, span =>
            Assert.Contains(result.Document.Resolve(span.SourceId).Text.Substring(span.StartOffset, span.Length), chunk.Text)));
    }

    [Fact]
    public void Mermaid_escapes_untrusted_label_punctuation()
    {
        var graph = new DiagramGraph([new("n1", "x\"] --> injected", .8f, new(0, 0, 1, 1))], []);
        Assert.DoesNotContain("\"] --> injected", graph.ToMermaid());
        Assert.Contains("#34;#93;", graph.ToMermaid());
    }

    [OcrIntegrationFact]
    public async Task Empty_primary_result_attempts_sparse_fallback_without_inventing_text()
    {
        using var blank = new Mat(100, 240, MatType.CV_8UC3, Scalar.All(255));
        Cv2.ImEncode(".png", blank, out byte[] bytes);
        using var ocr = new TesseractImageOcrProvider(new TesseractOcrOptions
        {
            TessDataPath = Environment.GetEnvironmentVariable("SGS_OCR_TESSDATA_PATH") ?? "tessdata",
            NativeLibraryDirectory = Environment.GetEnvironmentVariable("SGS_OCR_NATIVE_LIBRARY_DIRECTORY"),
            FallbackToSparseText = true
        });
        var result = await ocr.RecognizeAsync(new DocumentImage("blank", "page", 1, null,
            "image/png", 240, 100, null, bytes));
        Assert.Equal(OcrStatus.NoText, result.Status);
        Assert.True(result.FallbackUsed);
        Assert.Empty(result.Text);
    }

    private sealed class LabelOcr : IImageOcrProvider
    {
        public Task<OcrRecognition> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
            => Task.FromResult(new OcrRecognition(OcrStatus.NoText));

        public Task<OcrRecognition> RecognizeLabelAsync(DocumentImage image, CancellationToken cancellationToken = default)
            => Task.FromResult(new OcrRecognition(OcrStatus.Recognized, "Device") { MeanConfidence = .9f });
    }
}

internal static class OpenCvTestRuntime
{
    public static string? SkipReason =>
        RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            ? null
            : "The bundled OpenCvSharp native runtime requires Windows x64 or Linux x64.";
}

internal sealed class OpenCvFactAttribute : FactAttribute
{
    public OpenCvFactAttribute() => Skip = OpenCvTestRuntime.SkipReason;
}

internal sealed class OpenCvTheoryAttribute : TheoryAttribute
{
    public OpenCvTheoryAttribute() => Skip = OpenCvTestRuntime.SkipReason;
}
