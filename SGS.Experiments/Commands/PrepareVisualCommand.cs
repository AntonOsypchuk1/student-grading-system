using System.Globalization;
using System.Text.Json;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.Experiments.Datasets;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;
using SGS.Experiments.Visual;

namespace SGS.Experiments.Commands;

internal static class PrepareVisualCommand
{
    private const int MaxSourceBytes = 32 * 1024 * 1024;
    private const string Profile = "visual-inventory-v1";

    public static async Task<int> RunAsync(string manifestPath, string preparedPath, string outputDirectory,
        CancellationToken cancellationToken, bool normalizeSoftMasks = false)
    {
        byte[] manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
        byte[] preparedBytes = await File.ReadAllBytesAsync(preparedPath, cancellationToken);
        var dataset = Deserialize<BenchmarkDataset>(manifestBytes);
        var prepared = Deserialize<PreparedDataset>(preparedBytes);
        DatasetPreparer.Validate(dataset);
        ValidateSnapshot(dataset, prepared, manifestBytes);

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(outputDirectory,
            "Visual inventory needs an empty output directory.");
        Directory.CreateDirectory(Path.Combine(outputDirectory, "images"));

        string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        var submissions = prepared.Submissions.ToDictionary(submission => submission.CaseId, StringComparer.Ordinal);
        var assets = new Dictionary<(string ContentType, string Hash), VisualAsset>();
        var cases = new List<VisualCaseSummary>();
        var normalizations = new List<VisualNormalization>();
        var extractor = new DocumentImageExtractor();
        foreach (var benchmarkCase in dataset.Cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var submission = submissions[benchmarkCase.Id];
            byte[] bytes = await ReadVerifiedPdfAsync(benchmarkCase, submission, sourceDirectory, cancellationToken);
            var document = new ExtractedDocument(submission.SourceSha256, DocumentProcessing.Models.DocumentFormat.Pdf,
                submission.Sources, submission.Blocks!, submission.Status, submission.Warnings);
            var extracted = normalizeSoftMasks
                ? extractor.ExtractImagesWithNormalizedSoftMasks(bytes, document, cancellationToken)
                : extractor.ExtractImages(bytes, document, cancellationToken);
            ValidateImages(submission, extracted);

            foreach (var image in extracted.Images.Where(image => !image.IsLikelyDecorative))
            {
                bool suggested = VisualPilotSelection.IsSuggested(submission.CaseId, image.ImageId) &&
                    (!normalizeSoftMasks || image.OriginalSha256 is not null);
                await AddOccurrenceAsync(assets, submission, image, outputDirectory, suggested, cancellationToken);
                if (image.OriginalSha256 is { } original)
                {
                    normalizations.Add(new VisualNormalization(submission.CaseId, image.ImageId, image.PageNumber,
                        original, DatasetPreparer.Sha256(image.Bytes)));
                }
            }

            cases.Add(Summarize(submission, extracted));
        }

        var inventory = new VisualInventory(Profile, prepared.ManifestSha256, DatasetPreparer.Sha256(preparedBytes),
            cases, assets.Values.ToArray());
        if (normalizeSoftMasks && !inventory.Assets.Any(asset => asset.SuggestedPilot && asset.SupportedImageFormat))
        {
            throw new InvalidDataException("No supported pilot soft masks were normalized.");
        }

        await WriteReviewAsync(outputDirectory, inventory.Assets, cancellationToken);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(outputDirectory, "inventory.json"), inventory,
            cancellationToken, createDirectory: false);

        if (normalizeSoftMasks)
        {
            await WriteNormalizationArtifactsAsync(outputDirectory, inventory, normalizations, cancellationToken);
        }

        Console.WriteLine($"{cases.Sum(item => item.Detected)} image occurrences; " +
                          $"{cases.Sum(item => item.Decorative)} decorative; " +
                          $"{assets.Count} unique nondecorative assets; " +
                          $"{assets.Values.Count(asset => asset.SuggestedPilot && asset.SupportedImageFormat)} suggested pilot assets.");
        Console.WriteLine("Local inventory only. No model requests. Review and redact images before any external processing.");
        return 0;
    }

    private sealed record VisualNormalization(string CaseId, string ImageId, int? PageNumber,
        string OriginalSha256, string NormalizedSha256);

    private static async Task WriteNormalizationArtifactsAsync(string directory, VisualInventory inventory,
        IReadOnlyList<VisualNormalization> normalizations, CancellationToken cancellationToken)
    {
        string inventoryHash = DatasetPreparer.Sha256(
            await File.ReadAllBytesAsync(Path.Combine(directory, "inventory.json"), cancellationToken));
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(directory, "normalization.json"), new
        {
            profile = "pdf-black-matte-on-white-v1", inventorySha256 = inventoryHash,
            inventory.PreparedSha256, occurrences = normalizations
        }, cancellationToken, createDirectory: false);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(directory, "approvals.json"), new
        {
            inventorySha256 = inventoryHash,
            assets = inventory.Assets.Where(asset => asset.SuggestedPilot && asset.SupportedImageFormat)
                .Select(asset => new { asset.Sha256, approved = false })
        }, cancellationToken, createDirectory: false);
    }

    private static T Deserialize<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes, BenchmarkJson.Options) ?? throw new InvalidDataException("Empty JSON input.");

    internal static void ValidateSnapshot(BenchmarkDataset dataset, PreparedDataset prepared, byte[] manifestBytes)
    {
        var caseIds = dataset.Cases.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (prepared.ManifestSha256 != DatasetPreparer.Sha256(manifestBytes) ||
            prepared.Dataset.Id != dataset.Id || prepared.Dataset.Version != dataset.Version ||
            prepared.ExtractionMode != "ocr" || prepared.Submissions.Count != caseIds.Count ||
            !caseIds.SetEquals(prepared.Submissions.Select(item => item.CaseId)) ||
            prepared.Submissions.Any(item => item.Blocks is null || item.OcrSummary is null))
        {
            throw new InvalidDataException("Inventory requires the matching frozen OCR extraction snapshot.");
        }
    }

    internal static async Task<byte[]> ReadVerifiedPdfAsync(BenchmarkCase benchmarkCase, PreparedCase submission,
        string sourceDirectory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(benchmarkCase.SubmissionFile) ||
            !Path.GetExtension(benchmarkCase.SubmissionFile).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{benchmarkCase.Id}: the visual pilot supports PDF submissions only.");
        }

        string path = Path.GetFullPath(benchmarkCase.SubmissionFile, sourceDirectory);
        if (new FileInfo(path).Length > MaxSourceBytes)
        {
            throw new InvalidDataException($"{benchmarkCase.Id}: PDF exceeds the source byte limit.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        if (DatasetPreparer.Sha256(bytes) != submission.SourceSha256)
        {
            throw new InvalidDataException($"{benchmarkCase.Id}: PDF hash differs from the frozen snapshot.");
        }

        return bytes;
    }

    internal static void ValidateImages(PreparedCase submission, ExtractedDocument extracted)
    {
        var images = extracted.Images.ToDictionary(image => image.ImageId, StringComparer.Ordinal);
        if (images.Count != submission.OcrSummary!.Detected)
        {
            throw new InvalidDataException($"{submission.CaseId}: image occurrence count changed.");
        }

        foreach (var source in submission.Sources.Where(source => source.ImageId is not null))
        {
            if (!images.TryGetValue(source.ImageId!, out var image) || image.IsLikelyDecorative ||
                image.PageNumber != source.PageNumber)
            {
                throw new InvalidDataException($"{submission.CaseId}: image provenance differs from the snapshot.");
            }
        }
    }

    private static async Task AddOccurrenceAsync(Dictionary<(string ContentType, string Hash), VisualAsset> assets,
        PreparedCase submission, DocumentImage image, string outputDirectory, bool suggested, CancellationToken cancellationToken)
    {
        string hash = DatasetPreparer.Sha256(image.Bytes);
        var key = (image.ContentType, hash);
        if (!assets.TryGetValue(key, out var asset))
        {
            string path = $"images/{hash}{GetExtension(image.ContentType)}";
            // Different MIME types with the same bytes remain separate assets.
            if (assets.Values.Any(existing => existing.RelativePath == path))
            {
                throw new InvalidDataException("Conflicting image MIME types for identical asset bytes.");
            }

            await using var stream = new FileStream(Path.Combine(outputDirectory, path), FileMode.CreateNew, FileAccess.Write);
            await stream.WriteAsync(image.Bytes.AsMemory(), cancellationToken);
            asset = new VisualAsset(hash, image.ContentType, path, image.Bytes.Length, image.PixelWidth, image.PixelHeight, []);
            assets.Add(key, asset);
        }

        var sources = submission.Sources.Where(source => source.ImageId == image.ImageId).ToArray();
        int ocrCharacters = sources.Where(source => source.Diagram is null).Sum(source => source.Text.Length);
        asset.Occurrences.Add(new VisualOccurrence(submission.CaseId, image.ImageId, image.SourceId,
            image.PageNumber, image.Bounds, ocrCharacters, sources.Any(source => source.Diagram is not null),
            suggested));
    }

    private static string GetExtension(string contentType) => contentType switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/tiff" => ".tiff",
        "image/jp2" => ".jp2",
        "image/jbig2" => ".jbig2",
        _ => ".bin"
    };

    private static VisualCaseSummary Summarize(PreparedCase submission, ExtractedDocument document)
    {
        int decorative = document.Images.Count(image => image.IsLikelyDecorative);
        return new VisualCaseSummary(submission.CaseId, document.Images.Count, decorative,
            document.Images.Count - decorative, submission.OcrSummary!.Recognized,
            submission.Sources.Count(source => source.Diagram is not null));
    }

    private static async Task WriteReviewAsync(string directory, IReadOnlyList<VisualAsset> assets,
        CancellationToken cancellationToken)
    {
        using var writer = ExperimentArtifactWriter.CreateCsv(Path.Combine(directory, "review.csv"));
        await ExperimentArtifactWriter.WriteCsvRowAsync(writer,
            ["sha256", "relativePath", "occurrences", "suggestedPilot", "supportedImageFormat", "visualType",
                "expectedObservations", "unreadableRegions", "redactedPath", "redactedSha256", "approvedForExternalProcessing"], cancellationToken);
        foreach (var asset in assets)
        {
            string occurrences = string.Join(";", asset.Occurrences.Select(item => $"{item.CaseId}/{item.ImageId}"));
            await ExperimentArtifactWriter.WriteCsvRowAsync(writer,
                [asset.Sha256, asset.RelativePath, occurrences, asset.SuggestedPilot.ToString(CultureInfo.InvariantCulture),
                    asset.SupportedImageFormat.ToString(CultureInfo.InvariantCulture), "", "", "", "", "", "false"], cancellationToken);
        }
    }
}
