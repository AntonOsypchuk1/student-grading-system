using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Reporting;
using SGS.Experiments.Configuration;
using SGS.Experiments.Datasets;
using SGS.Experiments.Execution;
using SGS.Experiments.Models;
using SGS.Experiments.Retrieval;
using SGS.Experiments.Serialization;

namespace SGS.Experiments.Commands;

internal static class RunExperimentCommand
{
    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken cancellationToken)
    {
        string output = settings.OutputDirectory;
        string pipeline = settings.Pipeline;
        string modelLabel = settings.ModelLabel;
        int repetitions = settings.Repetitions;
        if (settings.RetrievalMode != EvidenceRetrievalModes.Legacy)
        {
            RetrievalGradingPolicy.ValidatePipeline(pipeline);
        }
        string key = settings.ApiKey!;
        if (!Uri.TryCreate(settings.ServiceUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("Use an HTTPS service endpoint, or HTTP for a loopback service only.");
        }

        if (string.IsNullOrWhiteSpace(pipeline) || string.IsNullOrWhiteSpace(modelLabel))
        {
            throw new ArgumentException("Pipeline and model label are required.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(settings.PreparedPath, cancellationToken);
        var dataset = JsonSerializer.Deserialize<PreparedDataset>(bytes, BenchmarkJson.Options)
                      ?? throw new InvalidDataException("Prepared dataset is empty.");

        DatasetPreparer.Validate(dataset.Dataset);
        PreparedSemanticRetrieval? semantic = null;
        if (settings.RetrievalMode == EvidenceRetrievalModes.Semantic)
        {
            if (string.IsNullOrWhiteSpace(settings.EmbeddingPath))
            {
                throw new ArgumentException("Experiment:EmbeddingPath is required for semantic retrieval.");
            }
            semantic = await SemanticRetrievalPreparation.LoadAsync(dataset, DatasetPreparer.Sha256(bytes),
                settings.EmbeddingPath, settings.RetrievalTopK, cancellationToken);
        }
        var selector = EvidenceContextSelector.Create(settings.RetrievalMode, settings.RetrievalTopK, semantic?.Retriever);

        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            throw new IOException("Run output directory must be empty; existing results will not be overwritten.");
        }

        Directory.CreateDirectory(output);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "run.json"), new
        {
            dataset.Dataset.Id,
            dataset.Dataset.Version,
            preparedSha256 = DatasetPreparer.Sha256(bytes),
            pipeline,
            modelLabel,
            repetitions,
            retrievalMode = settings.RetrievalMode,
            retrievalTopK = settings.RetrievalTopK,
            semantic = semantic?.Metadata,
            endpoint = uri.GetLeftPart(UriPartial.Path),
            startedUtc = DateTimeOffset.UtcNow,
            retrievalReviewPolicy = selector is null ? null : "provisional-zero-v1",
            timeoutSeconds = settings.TimeoutSeconds,
            delayBetweenRequestsMs = settings.DelayBetweenRequestsMs,
            dataset.ExtractionMode,
            dataset.OcrLanguages,
            dataset.Chunking,
            dataset.OcrPageSegmentationMode,
            dataset.OcrImageScaleFactor,
            dataset.OcrConvertToGrayscale,
            dataset.OcrFallbackToSparseText,
            dataset.DiagramRecognitionProfile,
            revision = string.IsNullOrWhiteSpace(settings.Revision) ? null : settings.Revision
        }, cancellationToken);

        using var channel = GrpcChannel.ForAddress(uri);
        var client = new SemanticAnalysisService.SemanticAnalysisServiceClient(channel);
        var runner = new ExperimentRunner(async (request, token) => await client
            .EvaluateDocumentAsync(
                request,
                headers: new Metadata { { "x-api-key", key } },
                deadline: DateTime.UtcNow.AddSeconds(settings.TimeoutSeconds),
                cancellationToken: token), selector);

        var attempts = new List<EvaluationAttempt>();
        await using (var stream = new FileStream(Path.Combine(output, "results.jsonl"), FileMode.CreateNew, FileAccess.Write))
        await using (var writer = new StreamWriter(stream))
        {
            await foreach (var attempt in runner.RunAsync(dataset, pipeline, repetitions, cancellationToken,
                settings.DelayBetweenRequestsMs))
            {
                attempts.Add(attempt);
                await writer.WriteLineAsync(JsonSerializer.Serialize(attempt, BenchmarkJson.Lines).AsMemory(), cancellationToken);
                await writer.FlushAsync(cancellationToken);
                Console.WriteLine($"{attempt.CaseId} [{attempt.Repetition}/{repetitions}]: {attempt.Status}");
            }
        }

        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "summary.json"), ExperimentMetrics.Calculate(attempts), cancellationToken);
        if (selector is not null)
        {
            var summary = RetrievalRunSummary.Calculate(attempts);
            await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "retrieval-summary.json"), summary, cancellationToken);
        }
        Console.WriteLine($"Recorded {attempts.Count} attempts; {attempts.Count(a => a.Status == AttemptStatus.Scored)} scored.");
        return attempts.Any(a => a.Status == AttemptStatus.Scored) ? 0 : 2;
    }
}
