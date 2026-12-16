using System.Runtime.InteropServices;
using System.Text.Json;
using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Services.Processing;
using SGS.DocumentProcessing.Service.Storage;

namespace SGS.DocumentProcessing.Service.Extraction;

public sealed class ExtractionProfile
{
    public ExtractionProfile(IConfiguration configuration)
    {
        Chunking = configuration.GetSection("DocumentProcessing:Chunking").Get<ChunkingOptions>() ?? new();
        Chunking.Validate();
        var ocr = configuration.GetSection("DocumentOcr").Get<TesseractOcrOptions>() ?? new();
        ocr.Validate();
        string revision = configuration["DocumentProcessing:ProfileRevision"] ?? "1";
        if (string.IsNullOrWhiteSpace(revision))
        {
            throw new InvalidOperationException("An extraction profile revision is required.");
        }

        // Bump the revision when the extraction implementation, trained data or
        // native dependencies change. Include settings so a configuration change
        // cannot silently reuse a previous extraction.
        string definition = JsonSerializer.Serialize(new
        {
            Revision = revision,
            Chunking,
            Ocr = ocr,
            DiagramRecognition = configuration.GetValue<bool>("DocumentDiagramRecognition:Enabled"),
            Platform = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString()
        });
        string? cachePath = configuration["DocumentVisualEvidence:CachePath"];
        bool liveRecognition = configuration.GetValue<bool>("DocumentVisualEvidence:Enabled");
        if (liveRecognition && !string.IsNullOrWhiteSpace(cachePath))
        {
            throw new InvalidOperationException("Choose either frozen visual evidence or live visual recognition, not both.");
        }

        if (liveRecognition)
        {
            LiveVision = new LiveVisualEvidence(configuration);
            definition += ":live-vision:" + LiveVision.Fingerprint;
        }
        else if (!string.IsNullOrWhiteSpace(cachePath))
        {
            VisualEvidence = new CachedVisualEvidence(cachePath);
            definition += ":" + VisualEvidence.Fingerprint;
        }
        Id = "sgs-pdf-local-v1:" + DiskDocumentStore.HashText(definition);
    }

    public ChunkingOptions Chunking { get; }
    public string Id { get; }
    internal CachedVisualEvidence? VisualEvidence { get; }
    internal LiveVisualEvidence? LiveVision { get; }
}
