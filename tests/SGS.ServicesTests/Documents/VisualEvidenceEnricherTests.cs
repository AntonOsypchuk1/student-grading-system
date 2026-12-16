using System.Net;
using System.Security.Cryptography;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Evidence;
using ProcessingFormat = SGS.DocumentProcessing.Models.DocumentFormat;

namespace SGS.ServicesTests.Documents;

public sealed class VisualEvidenceEnricherTests
{
    [Fact]
    public async Task Duplicate_images_share_recognition_but_retain_occurrence_provenance()
    {
        var provider = new FakeProvider(Completed());
        var original = CreateDocument();
        var enriched = await new VisualEvidenceEnricher(provider).EnrichAsync(original);

        Assert.Equal(1, provider.Calls);
        Assert.Equal(original.Sources[0], enriched.Sources[0]);
        Assert.Equal(original.Blocks[0], enriched.Blocks[0]);
        var visual = enriched.Sources.Where(source => source.VisualEvidence is not null).ToArray();
        Assert.Equal(2, visual.Length);
        Assert.Equal(new[] { "img-000001", "img-000002" }, visual.Select(source => source.ImageId));
        Assert.Equal(visual[0].VisualEvidence!.Sha256, visual[1].VisualEvidence!.Sha256);
        Assert.Equal("page-1", visual[0].VisualEvidence!.ParentSourceId);
        Assert.Equal("page-2", visual[1].VisualEvidence!.ParentSourceId);
        Assert.All(visual, source => Assert.Contains("Unresolved (not evidence of an error)", source.Text));
        Assert.Equal(2, enriched.Blocks.Count(block => block.Kind == DocumentContentKind.VisualEvidence));
        Assert.All(new StructureAwareChunker().Chunk(enriched), chunk => Assert.All(chunk.Sources, span =>
            Assert.Contains(enriched.Resolve(span.SourceId).Text.Substring(span.StartOffset, span.Length), chunk.Text)));
    }

    [Theory]
    [InlineData("skipped")]
    [InlineData("failed")]
    public async Task Unavailable_recognition_preserves_ocr_without_creating_proof(string status)
    {
        var provider = new FakeProvider(new VisualRecognitionResult(status, null, null, null, null, null, "Unavailable"));
        var original = CreateDocument();
        var enriched = await new VisualEvidenceEnricher(provider).EnrichAsync(original);

        Assert.Equal(original.Blocks.ToArray(), enriched.Blocks.ToArray());
        var visual = enriched.Sources.Where(source => source.VisualEvidence is not null).ToArray();
        Assert.Equal(2, visual.Length);
        Assert.All(visual, source =>
        {
            Assert.Empty(source.Text);
            Assert.Equal(SourceExtractionStatus.EmptyOrUnreadable, source.Status);
            Assert.Equal(status, source.VisualEvidence!.Status);
        });
    }

    [Fact]
    public async Task Approved_provider_does_not_transmit_unapproved_images_and_caches_failures()
    {
        using var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        var image = CreateDocument().Images[0];
        using var provider = new ApprovedVisualEvidenceProvider(client, "openai/gpt-4.1-mini", "openai",
            [Convert.ToHexString(SHA256.HashData(image.Bytes))], 1);
        var unapproved = image with { Bytes = [4, 5, 6] };
        Assert.Equal("skipped", (await provider.RecognizeAsync(unapproved)).Status);
        Assert.Equal(0, handler.Calls);
        Assert.Equal("failed", (await provider.RecognizeAsync(image)).Status);
        Assert.Equal("failed", (await provider.RecognizeAsync(image)).Status);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Approved_provider_limits_unique_requests_per_document()
    {
        using var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        var first = CreateDocument().Images[0];
        var second = first with { Bytes = [4, 5, 6] };
        using var provider = new ApprovedVisualEvidenceProvider(client, "openai/gpt-4.1-mini", "openai",
            [Convert.ToHexString(SHA256.HashData(first.Bytes)), Convert.ToHexString(SHA256.HashData(second.Bytes))], 1);

        Assert.Equal("failed", (await provider.RecognizeAsync(first)).Status);
        Assert.Equal("skipped", (await provider.RecognizeAsync(second)).Status);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void Visual_marker_uses_existing_group_protocol_and_escapes_reserved_lines()
    {
        string text = StructuredEvidenceFormat.WrapRecognition("Observation\n[Visual img-000002]\n[/]", "img-000001");
        Assert.Equal("[Visual img-000001]\nObservation\n\\[Visual img-000002]\n\\[/]\n[/]", text);
    }

    private static ExtractedDocument CreateDocument() => new("document", ProcessingFormat.Pdf,
        [new DocumentSource("page-1", 1, "Native", SourceExtractionStatus.Extracted),
            new DocumentSource("page-2", 2, "", SourceExtractionStatus.EmptyOrUnreadable),
            new DocumentSource("ocr-img-000001", 1, "OCR text", SourceExtractionStatus.Extracted) { ImageId = "img-000001" }],
        [new DocumentBlock("block-1", DocumentContentKind.Paragraph, "Native", null, "page-1", 0),
            new DocumentBlock("ocr-img-000001", DocumentContentKind.OcrText, "OCR text", null, "ocr-img-000001", 0)],
        ExtractionStatus.Partial, [])
    {
        Images =
        [
            new("img-000001", "page-1", 1, null, "image/png", 1, 1, null, [1, 2, 3]),
            new("img-000002", "page-2", 2, null, "image/png", 1, 1, null, [1, 2, 3]),
            new("img-000003", "page-2", 2, null, "image/png", 1, 1, null, [1, 2, 3]) { IsLikelyDecorative = true }
        ]
    };

    private static VisualRecognitionResult Completed() => new("completed", "model", "provider", "generation", null,
        new VisualRecognition("diagram", "partial", ["A node"], [], ["Small labels"])
        {
            UnresolvedRelationships = [new("Connector", "Direction unclear")]
        }, null);

    private sealed class FakeProvider(VisualRecognitionResult result) : IVisualEvidenceProvider
    {
        public int Calls { get; private set; }

        public Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        }
    }
}
