using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Datasets;
using SGS.Experiments.Reporting;
using SGS.Experiments.Visual;

namespace SGS.Experiments.Commands;

internal static class CompareVisualCommand
{
    public static async Task<int> RunAsync(string inventoryPath, string approvalPath, string outputDirectory,
        string model, string provider, string requestBudget, CancellationToken cancellationToken,
        bool precisionOriented = false)
    {
        if (string.IsNullOrWhiteSpace(model) || !model.Contains('/') || string.IsNullOrWhiteSpace(provider) ||
            !int.TryParse(requestBudget, out int budget) || budget is < 1 or > 12)
        {
            throw new ArgumentException("Specify an exact model, provider and a request budget of 1–12.");
        }

        var inputs = await VisualPilotPreflight.LoadAsync(inventoryPath, approvalPath, budget, cancellationToken);
        string key = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") ?? "";
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Set OPENROUTER_API_KEY in the process environment.");
        }

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(outputDirectory, "Visual comparison needs an empty output directory.");
        Directory.CreateDirectory(outputDirectory);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(outputDirectory, "run.json"), new
        {
            profile = precisionOriented ? "visual-recognition-precision-v2" : "visual-recognition-pilot-v1",
            model, provider, temperature = 0,
            maxOutputTokens = VisualRecognitionClient.MaxOutputTokens, authorizedMaximumRequests = budget,
            plannedRequests = inputs.Count, inventorySha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(inventoryPath, cancellationToken)),
            approvalSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(approvalPath, cancellationToken)),
            promptSha256 = DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(VisualRecognitionClient.GetPrompt(precisionOriented))),
            assets = inputs.Select(input => input.Asset.Sha256), startedUtc = DateTimeOffset.UtcNow
        }, cancellationToken, createDirectory: false);

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var recognizer = new VisualRecognitionClient(client, model, provider, precisionOriented);
        using var writer = ExperimentArtifactWriter.CreateJsonLines(Path.Combine(outputDirectory, "results.jsonl"));
        int completed = 0;
        foreach (var input in inputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var result = await recognizer.RecognizeAsync(input.Asset.ContentType, input.Bytes, cancellationToken);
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
