using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Datasets;
using SGS.Experiments.Reporting;
using SGS.Experiments.Visual;

namespace SGS.Experiments.Commands;

internal static class RecognizeVisualCommand
{
    public static async Task<int> RunAsync(string inventoryPath, string approvalPath, string outputDirectory,
        string model, string provider, string requestBudget, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model) || !model.Contains('/') || string.IsNullOrWhiteSpace(provider) ||
            !int.TryParse(requestBudget, out int budget) || budget is < 1 or > 12)
        {
            throw new ArgumentException("Specify an exact model, provider and a request budget of 1–12.");
        }

        string language = SGS.Grading.EvaluationLanguage.Normalize(Environment.GetEnvironmentVariable("SGS_EXPERIMENT_VISUAL_LANGUAGE"));
        var inputs = await VisualApprovalPreflight.LoadAsync(inventoryPath, approvalPath, budget, cancellationToken);
        string key = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") ?? "";
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Set OPENROUTER_API_KEY in the process environment.");
        }

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(outputDirectory, "Visual recognition needs an empty output directory.");
        Directory.CreateDirectory(outputDirectory);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(outputDirectory, "run.json"), new
        {
            profile = VisualRecognitionClient.PrecisionProfile,
            model, provider, language, temperature = 0,
            maxOutputTokens = VisualRecognitionClient.MaxOutputTokens, authorizedMaximumRequests = budget,
            plannedRequests = inputs.Count, inventorySha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(inventoryPath, cancellationToken)),
            approvalSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(approvalPath, cancellationToken)),
            promptSha256 = DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(VisualRecognitionClient.PromptForLanguage(language))),
            assets = inputs.Select(input => input.Asset.Sha256), startedUtc = DateTimeOffset.UtcNow
        }, cancellationToken, createDirectory: false);

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var recognizer = new ApprovedVisualEvidenceProvider(client, model, provider,
            inputs.Select(input => input.Asset.Sha256), budget, language);
        using var writer = ExperimentArtifactWriter.CreateJsonLines(Path.Combine(outputDirectory, "results.jsonl"));
        int completed = 0;
        foreach (var input in inputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var asset = input.Asset;
            var occurrence = asset.Occurrences.First();
            var image = new DocumentImage(occurrence.ImageId, occurrence.SourceId, occurrence.PageNumber, null,
                asset.ContentType, asset.PixelWidth, asset.PixelHeight, occurrence.Bounds, input.Bytes);
            var result = await recognizer.RecognizeAsync(image, cancellationToken);
            await ExperimentArtifactWriter.WriteJsonLineAsync(writer, new
            {
                sha256 = input.Asset.Sha256, input.Asset.Occurrences, latencyMs = watch.Elapsed.TotalMilliseconds, result
            }, cancellationToken);
            if (result.Status != "completed")
            {
                Console.Error.WriteLine($"Visual recognition stopped after {completed} completed assets: {result.Failure}");
                return 2;
            }

            completed++;
            Console.WriteLine($"Completed {completed}/{inputs.Count} assets.");
            if (completed < inputs.Count)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        return 0;
    }
}
