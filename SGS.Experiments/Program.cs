using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Protos;
using SGS.Application.Services.Document.Extraction;
using SGS.Application.Services.Document.Processing;
using SGS.Application.Models.DocumentProcessing;
using SGS.Experiments;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };

try
{
    if ((args.Length is 5 or 6) && args[0] == "retrieve")
    {
        var preparedPath = args[1];
        var annotationPath = args[2];
        var retrievalOutput = args[3];
        var topKText = args[4];
        var embeddingPath = args.Length == 6 ? args[5] : null;
        if (!int.TryParse(topKText, out var topK) || topK is < 1 or > 100)
        {
            throw new ArgumentException("Retrieval topK must be between 1 and 100.");
        }
        var report = await RetrievalBenchmark.RunAsync(preparedPath, annotationPath, topK, cancellation.Token, embeddingPath);
        await WriteNewJsonAsync(retrievalOutput, report, cancellation.Token);
        Console.WriteLine($"Recorded {report.Rows.Count} criterion/retriever rows. No grading calls or embedding inference.");
        return 0;
    }
    if (!ExperimentConfiguration.IsSupportedCommand(args))
    {
        Console.WriteLine("Configure SGS.Experiments/appsettings.json or .env, then run:\n  prepare\n  ablate\n  run\n  compare\n  compare-input\n  compare-atomic\n  retrieve <prepared.json> <annotations.json> <output.json> <topK> [embeddings.json]");
        return 1;
    }

    var settings = ExperimentConfiguration.Load(args, AppContext.BaseDirectory);
    switch (args[0])
    {
        case "compare-atomic":
            return await AtomicGradingComparison.RunAsync(settings, cancellation.Token);
        case "compare-input":
            return await PageInputComparison.RunAsync(settings, cancellation.Token);
        case "ablate":
        {
            var bytes = await File.ReadAllBytesAsync(settings.PreparedPath, cancellation.Token);
            var full = JsonSerializer.Deserialize<PreparedDataset>(bytes, BenchmarkJson.Options)
                ?? throw new InvalidDataException("Prepared dataset is empty.");
            var (native, ocr) = EvidenceAblation.Derive(full);
            var output = settings.OutputDirectory;
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Ablation output directory must be empty.");
            await WriteNewJsonAsync(Path.Combine(output, "native.json"), native, cancellation.Token);
            await WriteNewJsonAsync(Path.Combine(output, "ocr.json"), ocr, cancellation.Token);
            await WriteNewJsonAsync(Path.Combine(output, "ablation.json"), new
            {
                full.ManifestSha256, fullPreparedSha256 = DatasetPreparer.Sha256(bytes),
                nativePreparedSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(Path.Combine(output, "native.json"), cancellation.Token)),
                ocrPreparedSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(Path.Combine(output, "ocr.json"), cancellation.Token))
            }, cancellation.Token);
            Console.WriteLine("Derived native and OCR-only snapshots from the exact full snapshot. No model calls.");
            return 0;
        }
        case "compare":
        {
            var comparison = await StrategyComparison.CompareAsync(settings.PreparedPath,
                settings.ComparisonSourceDirectory, cancellation.Token);
            await WriteNewJsonAsync(settings.ComparisonOutputPath, comparison, cancellation.Token);
            Console.WriteLine($"Compared {comparison.Methods.Count} strategies on {comparison.PairedAttempts}/{comparison.PlannedAttempts} shared evidence sets.");
            return comparison.PairedAttempts > 0 ? 0 : 2;
        }
        case "prepare":
        {
            var ocrOptions = settings.Ocr;

            var pdfExtractor = new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance);
            var docxExtractor = new DocxDocumentTextExtractor();
        
            using var provider = new TesseractImageOcrProvider(ocrOptions);
            using var processor = new DocumentProcessor(
                [pdfExtractor, docxExtractor],
                new StructureAwareChunker(),
                ocrProvider: provider,
                diagramRecognizer: settings.EnableDiagramRecognition ? new OpenCvDiagramRecognizer(provider) : null);
        
            var result = await DatasetPreparer
                .PrepareAsync(settings.DatasetPath, processor, settings.ExtractionMode, ocrOptions.Languages,
                    cancellation.Token, settings.Chunking, ocrOptions.PageSegmentationMode,
                    ocrOptions.ImageScaleFactor, ocrOptions.ConvertToGrayscale, ocrOptions.FallbackToSparseText,
                    settings.EnableDiagramRecognition ? DiagramGraph.Profile : "disabled");
        
            await WriteNewJsonAsync(settings.PreparedPath, result, cancellation.Token);
            Console.WriteLine($"Prepared {result.Submissions.Count} cases; " +
                              $"{result.Submissions.Count(s => s.Status != SGS.Application.Models.DocumentProcessing.ExtractionStatus.Complete)} partial/unreadable. No model calls.");
            foreach (var submission in result.Submissions.Where(s => s.OcrSummary is not null))
            {
                var summary = submission.OcrSummary!;
                Console.WriteLine($"{submission.CaseId}: {summary.Detected} images; recognized {summary.Recognized}, " +
                    $"no text {summary.NoText}, skipped {summary.Skipped}, failed {summary.Failed}; " +
                    $"fallback recovered {summary.FallbackRecovered}/{summary.FallbackAttempts}; " +
                    $"diagrams {submission.Sources.Count(s => s.Diagram is not null)}.");
            }
            return 0;
        }
        case "run":
        {
            var output = settings.OutputDirectory;
            var pipeline = settings.Pipeline;
            var modelLabel = settings.ModelLabel;
            var repetitions = settings.Repetitions;
            if (settings.RetrievalMode != EvidenceRetrievalModes.Legacy)
            {
                RetrievalGradingPolicy.ValidatePipeline(pipeline);
            }
            var key = settings.ApiKey!;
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
            
            var bytes = await File.ReadAllBytesAsync(settings.PreparedPath, cancellation.Token);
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
                    settings.EmbeddingPath, settings.RetrievalTopK, cancellation.Token);
            }
            var selector = EvidenceContextSelector.Create(settings.RetrievalMode, settings.RetrievalTopK, semantic?.Retriever);
            
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            {
                throw new IOException("Run output directory must be empty; existing results will not be overwritten.");
            }
            
            Directory.CreateDirectory(output);
            await WriteNewJsonAsync(Path.Combine(output, "run.json"), new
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
            }, cancellation.Token);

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
                await foreach (var attempt in runner.RunAsync(dataset, pipeline, repetitions, cancellation.Token,
                    settings.DelayBetweenRequestsMs))
                {
                    attempts.Add(attempt);
                    await writer.WriteLineAsync(JsonSerializer.Serialize(attempt, BenchmarkJson.Lines).AsMemory(), cancellation.Token);
                    await writer.FlushAsync(cancellation.Token);
                    Console.WriteLine($"{attempt.CaseId} [{attempt.Repetition}/{repetitions}]: {attempt.Status}");
                }
            }
            
            await WriteNewJsonAsync(Path.Combine(output, "summary.json"), ExperimentMetrics.Calculate(attempts), cancellation.Token);
            if (selector is not null)
            {
                var summary = RetrievalRunSummary.Calculate(attempts);
                await WriteNewJsonAsync(Path.Combine(output, "retrieval-summary.json"), summary, cancellation.Token);
            }
            Console.WriteLine($"Recorded {attempts.Count} attempts; {attempts.Count(a => a.Status == AttemptStatus.Scored)} scored.");
            return attempts.Any(a => a.Status == AttemptStatus.Scored) ? 0 : 2;
        }
        default:
            return 1;
    }
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Cancelled. Completed result lines remain on disk.");
    return 130;
}
catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or JsonException or RpcException or InvalidOperationException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static async Task WriteNewJsonAsync<T>(string file, T value, CancellationToken token)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
    await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
    await JsonSerializer.SerializeAsync(stream, value, BenchmarkJson.Options, token);
}
