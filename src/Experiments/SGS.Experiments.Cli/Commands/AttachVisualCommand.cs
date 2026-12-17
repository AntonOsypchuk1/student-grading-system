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

/// <summary>Replays frozen precision runs through the shared enrichment path, without OCR or HTTP calls.</summary>
internal static class AttachVisualCommand
{
    internal sealed record ReplayInput(string InventoryPath, string RunPath, string ResultsPath);

    public static Task<int> RunAsync(string manifestPath, string preparedPath, string inventoryPath,
        string runPath, string resultsPath, string outputPath, CancellationToken cancellationToken) =>
        RunAsync(manifestPath, preparedPath, inventoryPath, outputPath,
            [new ReplayInput(inventoryPath, runPath, resultsPath)], cancellationToken);

    public static async Task<int> RunAsync(string manifestPath, string preparedPath, string inventoryPath,
        string outputPath, IReadOnlyList<ReplayInput> inputs, CancellationToken cancellationToken)
    {
        if (inputs.Count == 0)
        {
            throw new ArgumentException("At least one frozen recognition run is required.");
        }

        byte[] manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
        byte[] preparedBytes = await File.ReadAllBytesAsync(preparedPath, cancellationToken);
        byte[] inventoryBytes = await File.ReadAllBytesAsync(inventoryPath, cancellationToken);

        var dataset = Deserialize<BenchmarkDataset>(manifestBytes);
        var prepared = Deserialize<PreparedDataset>(preparedBytes);
        var inventory = Deserialize<VisualInventory>(inventoryBytes);
        DatasetPreparer.Validate(dataset);
        PrepareVisualCommand.ValidateSnapshot(dataset, prepared, manifestBytes);
        ValidateInventory(prepared, preparedBytes, inventory);
        var replay = await ReadRunsAsync(prepared, preparedBytes, inventory, inputs, cancellationToken);
        var results = replay.Results;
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

        string inventoryHash = DatasetPreparer.Sha256(inventoryBytes);
        bool singleInventoryRun = replay.Runs.Count == 1 && replay.Runs[0].InventorySha256 == inventoryHash;
        var snapshot = prepared with
        {
            Submissions = updated,
            VisualPreparation = new VisualPreparationProvenance(VisualRecognitionClient.PrecisionProfile,
                DatasetPreparer.Sha256(preparedBytes), inventoryHash,
                singleInventoryRun ? replay.Runs[0].RunSha256 : null,
                singleInventoryRun ? replay.Runs[0].ResultsSha256 : null, replay.Model, replay.Provider)
            {
                Runs = singleInventoryRun ? null : replay.Runs
            }
        };
        await ExperimentArtifactWriter.WriteNewJsonAsync(outputPath, snapshot, cancellationToken);
        var visual = updated.SelectMany(item => item.Sources).Where(source => source.VisualEvidence is not null).ToArray();
        Console.WriteLine($"Attached {visual.Count(source => source.VisualEvidence!.Status == "completed")} visual interpretations " +
                          $"from {results.Count} unique assets; {visual.Count(source => source.VisualEvidence!.Status == "skipped")} unavailable occurrences. No model calls or OCR rerun.");
        return 0;
    }

    private sealed record FrozenReplay(string Model, string Provider, Dictionary<string, VisualRecognitionResult> Results,
        IReadOnlyList<VisualPreparationRun> Runs);

    private static async Task<FrozenReplay> ReadRunsAsync(PreparedDataset prepared, byte[] preparedBytes,
        VisualInventory finalInventory, IReadOnlyList<ReplayInput> inputs, CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, VisualRecognitionResult>(StringComparer.Ordinal);
        var provenance = new List<VisualPreparationRun>();
        VisualRun? first = null;
        foreach (var input in inputs)
        {
            byte[] inventoryBytes = await File.ReadAllBytesAsync(input.InventoryPath, cancellationToken);
            byte[] runBytes = await File.ReadAllBytesAsync(input.RunPath, cancellationToken);
            byte[] resultsBytes = await File.ReadAllBytesAsync(input.ResultsPath, cancellationToken);
            var inventory = Deserialize<VisualInventory>(inventoryBytes);
            var run = Deserialize<VisualRun>(runBytes);
            ValidateInventory(prepared, preparedBytes, inventory);
            ValidateRun(inventoryBytes, run);
            ValidateEquivalentInventories(finalInventory, inventory);
            first ??= run;
            if (run.Model != first.Model || !string.Equals(run.Provider, first.Provider, StringComparison.OrdinalIgnoreCase) ||
                SGS.Grading.EvaluationLanguage.Normalize(run.Language) != SGS.Grading.EvaluationLanguage.Normalize(first.Language))
            {
                throw new InvalidDataException("All frozen runs must use the same model, provider and language.");
            }

            foreach (var (hash, result) in ReadResults(resultsBytes, inventory, run))
            {
                if (!results.TryAdd(hash, result))
                {
                    throw new InvalidDataException($"Duplicate recognition result across runs: {hash}.");
                }
            }

            provenance.Add(new VisualPreparationRun(run.InventorySha256, DatasetPreparer.Sha256(runBytes),
                DatasetPreparer.Sha256(resultsBytes), run.Assets.Count));
        }

        return new FrozenReplay(first!.Model, first.Provider, results, provenance.AsReadOnly());
    }

    private static void ValidateEquivalentInventories(VisualInventory finalInventory, VisualInventory inventory)
    {
        // Pilot selection is not evidence provenance. All other asset and occurrence metadata must match.
        if (!finalInventory.Cases.SequenceEqual(inventory.Cases) || finalInventory.Assets.Count != inventory.Assets.Count)
        {
            throw new InvalidDataException("Frozen run inventory differs from the final image inventory.");
        }

        var assets = finalInventory.Assets.ToDictionary(asset => asset.Sha256, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in inventory.Assets)
        {
            if (!seen.Add(asset.Sha256) || !assets.TryGetValue(asset.Sha256, out var expected) ||
                asset.ContentType != expected.ContentType || asset.RelativePath != expected.RelativePath ||
                asset.Bytes != expected.Bytes || asset.PixelWidth != expected.PixelWidth || asset.PixelHeight != expected.PixelHeight ||
                !asset.Occurrences.Select(WithoutSelection).SequenceEqual(expected.Occurrences.Select(WithoutSelection)))
            {
                throw new InvalidDataException($"Frozen run asset or occurrence provenance differs: {asset.Sha256}.");
            }
        }
    }

    private static VisualOccurrence WithoutSelection(VisualOccurrence occurrence) => occurrence with { SuggestedPilot = false };

    private static void ValidateInventory(PreparedDataset prepared, byte[] preparedBytes, VisualInventory inventory)
    {
        if (prepared.VisualPreparation is not null || inventory.Profile != "visual-inventory-v1" ||
            inventory.ManifestSha256 != prepared.ManifestSha256 || inventory.PreparedSha256 != DatasetPreparer.Sha256(preparedBytes))
        {
            throw new InvalidDataException("Replay requires the exact original prepared snapshot and matching inventory.");
        }
    }

    private static void ValidateRun(byte[] inventoryBytes, VisualRun run)
    {
        if (run.InventorySha256 != DatasetPreparer.Sha256(inventoryBytes) || run.Profile != VisualRecognitionClient.PrecisionProfile ||
            run.PromptSha256 != DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(VisualRecognitionClient.PromptForLanguage(run.Language))) ||
            run.Temperature != 0 || run.MaxOutputTokens != VisualRecognitionClient.MaxOutputTokens ||
            run.PlannedRequests < 1 || run.PlannedRequests > run.AuthorizedMaximumRequests ||
            run.Assets.Count != run.PlannedRequests || run.Assets.Distinct(StringComparer.Ordinal).Count() != run.Assets.Count ||
            string.IsNullOrWhiteSpace(run.Model) || string.IsNullOrWhiteSpace(run.Provider))
        {
            throw new InvalidDataException("Replay requires the exact run inventory and matching precision configuration.");
        }
    }

    private static Dictionary<string, VisualRecognitionResult> ReadResults(byte[] bytes, VisualInventory inventory, VisualRun run)
    {
        var eligible = inventory.Assets.Where(asset => asset.SuggestedPilot && asset.SupportedImageFormat)
            .ToDictionary(asset => asset.Sha256, StringComparer.Ordinal);
        var results = new Dictionary<string, VisualRecognitionResult>(StringComparer.Ordinal);
        foreach (string line in Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var row = JsonSerializer.Deserialize<VisualRunRow>(line, BenchmarkJson.Options)
                ?? throw new InvalidDataException("Empty recognition result.");
            var result = row.Result;
            if (!eligible.TryGetValue(row.Sha256, out var asset) || !row.Occurrences.SequenceEqual(asset.Occurrences) ||
                result.Status != "completed" || result.Model != run.Model ||
                !string.Equals(result.Provider, run.Provider, StringComparison.OrdinalIgnoreCase) ||
                !VisualRecognitionClient.IsValid(result.Evidence) || !results.TryAdd(row.Sha256, result))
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
        string PromptSha256, IReadOnlyList<string> Assets, DateTimeOffset StartedUtc, string? Language = null);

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
