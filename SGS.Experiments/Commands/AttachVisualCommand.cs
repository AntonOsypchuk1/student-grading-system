using System.Text;
using System.Text.Json;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Datasets;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;
using SGS.Experiments.Visual;
using ProcessingFormat = SGS.DocumentProcessing.Models.DocumentFormat;

namespace SGS.Experiments.Commands;

/// <summary>Replays a frozen precision run through the shared enrichment path, without OCR or HTTP calls.</summary>
internal static class AttachVisualCommand
{
    public static async Task<int> RunAsync(string manifestPath, string preparedPath, string inventoryPath,
        string runPath, string resultsPath, string outputPath, CancellationToken cancellationToken)
    {
        byte[] manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
        byte[] preparedBytes = await File.ReadAllBytesAsync(preparedPath, cancellationToken);
        byte[] inventoryBytes = await File.ReadAllBytesAsync(inventoryPath, cancellationToken);
        byte[] runBytes = await File.ReadAllBytesAsync(runPath, cancellationToken);
        byte[] resultsBytes = await File.ReadAllBytesAsync(resultsPath, cancellationToken);

        var dataset = Deserialize<BenchmarkDataset>(manifestBytes);
        var prepared = Deserialize<PreparedDataset>(preparedBytes);
        var inventory = Deserialize<VisualInventory>(inventoryBytes);
        var run = Deserialize<VisualRun>(runBytes);
        DatasetPreparer.Validate(dataset);
        PrepareVisualCommand.ValidateSnapshot(dataset, prepared, manifestBytes);
        ValidateInputs(prepared, preparedBytes, inventory, inventoryBytes, run);
        var results = ReadResults(resultsBytes, inventory, run);
        var occurrences = inventory.Assets.SelectMany(asset => asset.Occurrences.Select(occurrence => (asset, occurrence)))
            .ToDictionary(item => (item.occurrence.CaseId, item.occurrence.ImageId));
        var submissions = prepared.Submissions.ToDictionary(item => item.CaseId, StringComparer.Ordinal);
        var extractor = new DocumentImageExtractor(normalizeSoftMasks: true);
        var enricher = new VisualEvidenceEnricher(new FrozenVisualProvider(results));
        var chunker = new StructureAwareChunker();
        var updated = new List<PreparedCase>();
        string directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        int matchedOccurrences = 0;
        foreach (var benchmarkCase in dataset.Cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var submission = submissions[benchmarkCase.Id];
            byte[] bytes = await PrepareVisualCommand.ReadVerifiedPdfAsync(benchmarkCase, submission, directory, cancellationToken);
            var document = new ExtractedDocument(submission.SourceSha256, ProcessingFormat.Pdf,
                submission.Sources, submission.Blocks!, submission.Status, submission.Warnings);
            var extracted = extractor.ExtractImages(bytes, document, cancellationToken);
            PrepareVisualCommand.ValidateImages(submission, extracted);
            foreach (var image in extracted.Images.Where(image => !image.IsLikelyDecorative))
            {
                if (!occurrences.TryGetValue((submission.CaseId, image.ImageId), out var match) ||
                    !Matches(image, match.asset, match.occurrence))
                {
                    throw new InvalidDataException($"{submission.CaseId}/{image.ImageId}: normalized image or provenance changed.");
                }
                matchedOccurrences++;
            }

            var enriched = await enricher.EnrichAsync(extracted, cancellationToken);
            updated.Add(submission with
            {
                Text = string.Join("\n\n", enriched.Blocks.Select(block => block.Text)),
                Sources = enriched.Sources,
                Blocks = enriched.Blocks,
                Warnings = enriched.Warnings,
                Status = enriched.Status,
                Chunks = chunker.Chunk(enriched, prepared.Chunking ?? new ChunkingOptions())
            });
        }

        if (matchedOccurrences != occurrences.Count)
        {
            throw new InvalidDataException("Not every inventory occurrence was recovered from the original PDFs.");
        }

        var snapshot = prepared with
        {
            Submissions = updated,
            VisualPreparation = new VisualPreparationProvenance(run.Profile, DatasetPreparer.Sha256(preparedBytes),
                run.InventorySha256, DatasetPreparer.Sha256(runBytes), DatasetPreparer.Sha256(resultsBytes), run.Model, run.Provider)
        };
        await ExperimentArtifactWriter.WriteNewJsonAsync(outputPath, snapshot, cancellationToken);
        var visual = updated.SelectMany(item => item.Sources).Where(source => source.VisualEvidence is not null).ToArray();
        Console.WriteLine($"Attached {visual.Count(source => source.VisualEvidence!.Status == "completed")} visual interpretations " +
                          $"from {results.Count} unique assets; {visual.Count(source => source.VisualEvidence!.Status == "skipped")} unavailable occurrences. No model calls or OCR rerun.");
        return 0;
    }

    private static void ValidateInputs(PreparedDataset prepared, byte[] preparedBytes, VisualInventory inventory,
        byte[] inventoryBytes, VisualRun run)
    {
        if (prepared.VisualPreparation is not null || inventory.Profile != "visual-inventory-v1" ||
            inventory.ManifestSha256 != prepared.ManifestSha256 || inventory.PreparedSha256 != DatasetPreparer.Sha256(preparedBytes) ||
            run.InventorySha256 != DatasetPreparer.Sha256(inventoryBytes) || run.Profile != VisualRecognitionClient.PrecisionProfile ||
            run.PromptSha256 != DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(VisualRecognitionClient.PrecisionPrompt)) ||
            run.Temperature != 0 || run.MaxOutputTokens != VisualRecognitionClient.MaxOutputTokens ||
            run.PlannedRequests < 1 || run.PlannedRequests > run.AuthorizedMaximumRequests ||
            run.Assets.Count != run.PlannedRequests || run.Assets.Distinct(StringComparer.Ordinal).Count() != run.Assets.Count ||
            string.IsNullOrWhiteSpace(run.Model) || string.IsNullOrWhiteSpace(run.Provider))
        {
            throw new InvalidDataException("Replay requires the exact original prepared snapshot, matching inventory and precision run.");
        }
    }

    private static Dictionary<string, VisualRecognitionResult> ReadResults(byte[] bytes, VisualInventory inventory, VisualRun run)
    {
        var pilot = inventory.Assets.Where(asset => asset.SuggestedPilot && asset.SupportedImageFormat)
            .ToDictionary(asset => asset.Sha256, StringComparer.Ordinal);
        var results = new Dictionary<string, VisualRecognitionResult>(StringComparer.Ordinal);
        foreach (string line in Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var row = JsonSerializer.Deserialize<VisualRunRow>(line, BenchmarkJson.Options)
                ?? throw new InvalidDataException("Empty recognition result.");
            var result = row.Result;
            if (!pilot.TryGetValue(row.Sha256, out var asset) || !row.Occurrences.SequenceEqual(asset.Occurrences) ||
                result.Status != "completed" || result.Model != run.Model ||
                !string.Equals(result.Provider, run.Provider, StringComparison.OrdinalIgnoreCase) ||
                !VisualRecognitionClient.IsValid(result.Evidence, precisionOriented: true) || !results.TryAdd(row.Sha256, result))
            {
                throw new InvalidDataException("Replay result has invalid provenance, route, contract or duplicate identity.");
            }
        }
        if (!results.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(run.Assets))
        {
            throw new InvalidDataException("Recognition results are incomplete or do not match the run asset list.");
        }
        return results;
    }

    private static bool Matches(DocumentImage image, VisualAsset asset, VisualOccurrence occurrence) =>
        asset.Sha256 == DatasetPreparer.Sha256(image.Bytes) && asset.ContentType == image.ContentType &&
        asset.Bytes == image.Bytes.Length && asset.PixelWidth == image.PixelWidth && asset.PixelHeight == image.PixelHeight &&
        occurrence.SourceId == image.SourceId && occurrence.PageNumber == image.PageNumber && occurrence.Bounds == image.Bounds;

    private static T Deserialize<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes, BenchmarkJson.Options) ?? throw new InvalidDataException("Empty JSON input.");

    private sealed record VisualRun(string Profile, string Model, string Provider, int Temperature, int MaxOutputTokens,
        int AuthorizedMaximumRequests, int PlannedRequests, string InventorySha256, string ApprovalSha256,
        string PromptSha256, IReadOnlyList<string> Assets, DateTimeOffset StartedUtc);

    private sealed record VisualRunRow(string Sha256, IReadOnlyList<VisualOccurrence> Occurrences, double LatencyMs,
        VisualRecognitionResult Result);

    private sealed class FrozenVisualProvider(IReadOnlyDictionary<string, VisualRecognitionResult> results) : IVisualEvidenceProvider
    {
        public Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = results.TryGetValue(DatasetPreparer.Sha256(image.Bytes), out var cached) ? cached :
                new VisualRecognitionResult("skipped", null, null, null, null, null, "No frozen precision recognition result.");
            return Task.FromResult(result);
        }
    }
}
