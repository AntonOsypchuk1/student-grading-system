using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using iText.Kernel.Pdf;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Configuration;
using SGS.Experiments.Datasets;
using SGS.Experiments.Execution;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;
using SGS.Grading;

namespace SGS.Experiments.Comparisons;

// A real, paired .NET experiment. Both arms reuse ExperimentRunner and EvaluateDocument.
public static class PageInputComparison
{
    private sealed record PdfInput(BenchmarkCase Case, string Hash, ByteString Bytes, int Pages);

    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken token)
    {
        if (settings.ModelLabel != PageInputContract.Model)
        {
            throw new ArgumentException($"Set Experiment:ModelLabel to {PageInputContract.Model}.");
        }

        if (!ExperimentGrpcClient.TryValidateEndpoint(settings.ServiceUrl, out var uri))
        {
            throw new ArgumentException("Use HTTPS or an HTTP loopback semantic service.");
        }

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(settings.OutputDirectory,
            "Comparison output directory must be empty.");

        // The previous snapshot is provenance/configuration, NOT model input. Reprocess the real PDFs.
        byte[] snapshotBytes = await File.ReadAllBytesAsync(settings.PreparedPath, token);
        var snapshot = JsonSerializer.Deserialize<PreparedDataset>(snapshotBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Missing previous snapshot.");
        byte[] manifestBytes = await File.ReadAllBytesAsync(settings.DatasetPath, token);
        var dataset = JsonSerializer.Deserialize<BenchmarkDataset>(manifestBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Missing dataset manifest.");
        DatasetPreparer.Validate(dataset);
        if (JsonSerializer.Serialize(dataset, BenchmarkJson.Lines) != JsonSerializer.Serialize(snapshot.Dataset, BenchmarkJson.Lines))
        {
            throw new InvalidDataException("Manifest and previous snapshot must describe the same dataset and rubric.");
        }

        if (snapshot.ExtractionMode != "ocr" || snapshot.DiagramRecognitionProfile != DiagramGraph.Profile ||
            snapshot.Chunking is null || snapshot.OcrPageSegmentationMode is null || snapshot.OcrImageScaleFactor is null ||
            snapshot.OcrConvertToGrayscale is null || snapshot.OcrFallbackToSparseText is null)
        {
            throw new InvalidDataException("Use the previous full OCR + diagram snapshot (c-diagrams.json).");
        }

        var previous = snapshot.Submissions.ToDictionary(s => s.CaseId, StringComparer.Ordinal);
        if (!previous.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(dataset.Cases.Select(c => c.Id)))
        {
            throw new InvalidDataException("Snapshot submissions do not match the manifest.");
        }

        var pdfs = new List<PdfInput>();
        string directory = Path.GetDirectoryName(settings.DatasetPath)!;
        foreach (var c in dataset.Cases)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(c.SubmissionFile) || !string.IsNullOrEmpty(c.SubmissionText))
            {
                throw new InvalidDataException($"{c.Id}: real PDF file required.");
            }

            string path = Path.GetFullPath(c.SubmissionFile, directory);
            string relative = Path.GetRelativePath(directory, path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                !path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{c.Id}: PDF must be within the dataset directory.");
            }

            if (new FileInfo(path).Length > PageInputContract.MaxPdfBytes)
            {
                throw new InvalidDataException($"{c.Id}: PDF exceeds the 3 MiB pilot transport limit.");
            }

            byte[] bytes = await File.ReadAllBytesAsync(path, token);
            string hash = DatasetPreparer.Sha256(bytes);
            if (!string.Equals(hash, previous[c.Id].SourceSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{c.Id}: original PDF hash differs from previous experiment.");
            }

            // Reading the physical page count is common preflight; no native-arm text extraction or OCR.
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new PdfReader(stream);
            using var pdf = new PdfDocument(reader);
            int pages = pdf.GetNumberOfPages();
            if (pages <= 0)
            {
                throw new InvalidDataException($"{c.Id}: empty PDF.");
            }

            pdfs.Add(new(c, hash, ByteString.CopyFrom(bytes), pages));
        }

        // Preserve frozen algorithm settings but use local OCR library/tessdata paths.
        var ocr = settings.Ocr;
        ocr.Languages = snapshot.OcrLanguages;
        ocr.PageSegmentationMode = snapshot.OcrPageSegmentationMode.Value;
        ocr.ImageScaleFactor = snapshot.OcrImageScaleFactor.Value;
        ocr.ConvertToGrayscale = snapshot.OcrConvertToGrayscale.Value;
        ocr.FallbackToSparseText = snapshot.OcrFallbackToSparseText.Value;
        Console.WriteLine($"Verified {pdfs.Count} original PDFs, {pdfs.Sum(p => p.Pages)} pages. Preparing fresh SGS extraction.");
        var extraction = Stopwatch.StartNew();
        PreparedDataset fresh;
        using (var ocrProvider = new TesseractImageOcrProvider(ocr))
        using (var processor = new DocumentProcessor(
            [new PdfDocumentTextExtractor(NullLogger<PdfDocumentTextExtractor>.Instance), new DocxDocumentTextExtractor()],
            new StructureAwareChunker(), ocrProvider: ocrProvider,
            diagramRecognizer: new OpenCvDiagramRecognizer(ocrProvider)))
        {
            fresh = await DatasetPreparer.PrepareAsync(settings.DatasetPath, processor, "ocr", ocr.Languages, token,
                snapshot.Chunking, ocr.PageSegmentationMode, ocr.ImageScaleFactor, ocr.ConvertToGrayscale,
                ocr.FallbackToSparseText, DiagramGraph.Profile);
        }
        if (fresh.ManifestSha256 != DatasetPreparer.Sha256(manifestBytes))
        {
            throw new InvalidDataException("Manifest changed during preparation.");
        }

        var submissions = fresh.Submissions.ToDictionary(s => s.CaseId, StringComparer.Ordinal);
        var textInputs = new Dictionary<string, PageComparisonInput>(StringComparer.Ordinal);
        foreach (var p in pdfs)
        {
            var sub = submissions[p.Case.Id];
            if (!string.Equals(p.Hash, sub.SourceSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{p.Case.Id}: PDF changed during preparation.");
            }

            textInputs[p.Case.Id] = BuildTextInput(sub, p.Pages);
        }

        extraction.Stop();
        string output = settings.OutputDirectory;
        Directory.CreateDirectory(output);
        string freshPath = Path.Combine(output, "prepared.json");
        await ExperimentArtifactWriter.WriteNewJsonAsync(freshPath, fresh, token, createDirectory: false);
        string freshHash = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(freshPath, token));
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "run.json"), new
        {
            datasetId = dataset.Id, datasetVersion = dataset.Version,
            revision = settings.Revision, originalPreparedSha256 = DatasetPreparer.Sha256(snapshotBytes),
            freshPreparedSha256 = freshHash, manifestSha256 = fresh.ManifestSha256,
            pipeline = GradingStrategies.PageEvidence, model = PageInputContract.Model, provider = PageInputContract.Provider,
            promptSha256 = DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(PageInputContract.Prompt)),
            temperature = 0, maxTokens = PageInputContract.MaxTokens, nativePdfEngine = "native",
            repetitions = settings.Repetitions, timeoutSeconds = settings.TimeoutSeconds, delayBetweenRequestsMs = settings.DelayBetweenRequestsMs,
            plannedModelRequests = 2 * pdfs.Count * settings.Repetitions, retryPolicy = "none",
            extractionTotalMs = extraction.Elapsed.TotalMilliseconds, extractionMeasuredOnce = true, extractionIncludesPageTagging = true,
            fresh.ExtractionMode, fresh.OcrLanguages, fresh.Chunking, fresh.OcrPageSegmentationMode, fresh.OcrImageScaleFactor,
            fresh.OcrConvertToGrayscale, fresh.OcrFallbackToSparseText, fresh.DiagramRecognitionProfile,
            modes = new[] { PageInputContract.SgsText, PageInputContract.NativePdf },
            startedUtc = DateTimeOffset.UtcNow,
            referencePolicy = "provisional-human-review", nativeExtractionStatusNote = "ExtractionStatus in attempts describes the SGS preparation only; not applied to native arm.",
            cases = pdfs.Select(p => new
            {
                caseId = p.Case.Id, pdfSha256 = p.Hash, pages = p.Pages,
                extractionStatus = submissions[p.Case.Id].Status, textMatchesPrevious = submissions[p.Case.Id].Text == previous[p.Case.Id].Text,
                textCharacters = textInputs[p.Case.Id].Text.Length, textFailure = textInputs[p.Case.Id].Failure
            })
        }, token, createDirectory: false);

        // One authenticated gRPC endpoint, shared evaluation runner and model provider; pair order alternates.
        using var client = new ExperimentGrpcClient(uri, settings.ApiKey!, settings.TimeoutSeconds);
        var runner = new ExperimentRunner(client.EvaluateDocumentAsync);
        var attempts = new List<EvaluationAttempt>();
        await using (var writer = ExperimentArtifactWriter.CreateJsonLines(Path.Combine(output, "results.jsonl")))
        {
            for (int repetition = 1; repetition <= settings.Repetitions; repetition++)
            {
                for (int index = 0; index < pdfs.Count; index++)
                {
                    var p = pdfs[index];
                    var text = textInputs[p.Case.Id];
                    var native = new PageComparisonInput(PageInputContract.NativePdf, "", p.Bytes, p.Pages);
                    PageComparisonInput[] inputs = (index + repetition) % 2 == 1 ? [text, native] : [native, text];
                    foreach (var input in inputs)
                    {
                        token.ThrowIfCancellationRequested();
                        if (attempts.Count > 0 && settings.DelayBetweenRequestsMs > 0)
                        {
                            await Task.Delay(settings.DelayBetweenRequestsMs, token);
                        }

                        var attempt = await runner.EvaluatePageInputAsync(p.Case, submissions[p.Case.Id], input, repetition, token);
                        attempts.Add(attempt);
                        await ExperimentArtifactWriter.WriteJsonLineAsync(writer, attempt, token);
                        Console.WriteLine($"{attempt.CaseId} [{repetition}/{settings.Repetitions}] {input.Mode}: {attempt.Status} {attempt.Score}");
                    }
                }
            }
        }
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "summary.json"), Summarize(dataset, attempts, extraction.Elapsed.TotalMilliseconds), token, createDirectory: false);
        await WriteReviewCsvAsync(Path.Combine(output, "evidence-review.csv"), dataset, attempts, token);
        Console.WriteLine($"Recorded {attempts.Count} attempts; {attempts.Count(a => a.Status == AttemptStatus.Scored)} scored.");
        return attempts.Any(a => a.Status == AttemptStatus.Scored) ? 0 : 2;
    }

    // Keep the original PDF comparison input available; the atomic protocol opts into compact block markers.
    public static PageComparisonInput BuildTextInput(PreparedCase submission, int pageCount,
        bool structuredEvidence = false)
    {
        PageComparisonInput Failed(string reason) => new(PageInputContract.SgsText, "", ByteString.Empty, pageCount, reason);
        if (submission.Status == ExtractionStatus.Unreadable || submission.Blocks is not { Count: > 0 } || string.IsNullOrWhiteSpace(submission.Text))
        {
            return Failed("No usable SGS extraction.");
        }

        if (submission.Sources.Select(s => s.SourceId).Distinct(StringComparer.Ordinal).Count() != submission.Sources.Count ||
            string.Join("\n\n", submission.Blocks.Select(b => b.Text)) != submission.Text)
        {
            return Failed("Invalid canonical block provenance.");
        }

        var sources = submission.Sources.ToDictionary(s => s.SourceId, StringComparer.Ordinal);
        var continuations = structuredEvidence ? TableContinuationResolver.Resolve(submission.Blocks, sources) : null;
        DocumentSource[] visualSources = structuredEvidence ? submission.Sources.Where(s => s.VisualEvidence is not null).ToArray() : [];
        if (visualSources.Any(s => s.ImageId is null || s.PageNumber is not int page || page < 1 || page > pageCount ||
            !sources.TryGetValue(s.VisualEvidence!.ParentSourceId, out var parent) || parent.PageNumber != page) ||
            visualSources.Select(s => s.ImageId).Distinct(StringComparer.Ordinal).Count() != visualSources.Length)
        {
            return Failed("Invalid visual occurrence provenance.");
        }
        var visualByImage = visualSources.ToDictionary(s => s.ImageId!, s => s.VisualEvidence!, StringComparer.Ordinal);
        var parts = new List<string>();
        if (structuredEvidence)
        {
            parts.Add(StructuredEvidenceFormat.Header);
        }

        int? lastPage = null;
        foreach (var block in submission.Blocks)
        {
            if (!sources.TryGetValue(block.SourceId, out var source) || source.PageNumber is not int page || page < 1 || page > pageCount ||
                source.Status != SourceExtractionStatus.Extracted || block.StartOffset < 0 || block.StartOffset > source.Text.Length ||
                block.Length > source.Text.Length - block.StartOffset || source.Text.Substring(block.StartOffset, block.Length) != block.Text)
            {
                return Failed("Invalid canonical block source span or page.");
            }

            if (lastPage != page)
            {
                parts.Add($"[PDF page {page}]");
                lastPage = page;
            }
            string? rootText = continuations is not null && continuations.TryGetValue(source.SourceId, out string? rootId)
                ? sources[rootId].Text : null;
            var visual = source.ImageId is not null ? visualByImage.GetValueOrDefault(source.ImageId) : null;
            parts.Add(structuredEvidence ? StructuredEvidenceSerializer.SerializeBlock(block, source, rootText, visual) : block.Text);
        }

        // Metadata-only records are not canonical blocks and cannot support an achievement.
        var representedImages = submission.Blocks.Select(b => sources[b.SourceId].ImageId).ToHashSet(StringComparer.Ordinal);
        foreach (var source in visualSources.Where(s => !representedImages.Contains(s.ImageId)))
        {
            if (lastPage != source.PageNumber)
            {
                parts.Add($"[PDF page {source.PageNumber}]");
                lastPage = source.PageNumber;
            }
            parts.Add(StructuredEvidenceSerializer.SerializeUnavailable(source));
        }
        return new(PageInputContract.SgsText, string.Join("\n\n", parts), ByteString.Empty, pageCount);
    }

    private static EvaluateDocumentResponse? Response(EvaluationAttempt attempt) => attempt.Response is { } raw
        ? JsonParser.Default.Parse<EvaluateDocumentResponse>(raw.GetRawText()) : null;

    private static double? Mean(IEnumerable<double> values) => values.Select(x => (double?)x).Average();
    private static double? Mae(IEnumerable<EvaluationAttempt> attempts) => Mean(attempts.Where(a => a.Score.HasValue && a.ReferenceScore.HasValue)
        .Select(a => Math.Abs(a.Score!.Value - a.ReferenceScore!.Value) / a.MaxScore * 100));
    private static double? TaskMae(IEnumerable<EvaluationAttempt> attempts) => Mean(attempts.SelectMany(a => a.CriterionComparisons ?? [])
        .Where(c => c.Score.HasValue).Select(c => Math.Abs(c.Score!.Value - c.ReferenceScore) / c.MaxScore * 100));

    public static object Summarize(BenchmarkDataset dataset, IReadOnlyList<EvaluationAttempt> attempts, double extractionTotalMs)
    {
        var rubric = dataset.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var modes = new[] { PageInputContract.SgsText, PageInputContract.NativePdf }.ToDictionary(mode => mode, mode =>
        {
            var rows = attempts.Where(a => a.InputMode == mode).ToArray();
            var scored = rows.Where(a => a.Status == AttemptStatus.Scored).ToArray();
            var calls = rows.Select(a => Response(a)?.ModelCall).OfType<ModelCallDiagnostics>().ToArray();
            var positive = scored.SelectMany(a => Response(a)!.Criteria.Where(c => c.NormalizedScore > 0)
                .Select(c => (Evidence: c.Evidence.Single(), Label: rubric[a.CaseId].Reference.Criteria?.SingleOrDefault(l => l.CriterionId == c.Id)))).ToArray();
            double[] costs = calls.Where(c => c.HasCostUsd).Select(c => c.CostUsd).ToArray();
            return new
            {
                attempts = rows.Length, scored = scored.Length, failed = rows.Length - scored.Length,
                maePp = Mae(scored), taskMaePp = TaskMae(scored), metrics = ExperimentMetrics.Calculate(rows),
                positiveCriteria = positive.Length,
                positiveCriteriaWithoutCitationIssues = positive.Count(p => p.Evidence.CitationIssues.Count == 0 && p.Evidence.PageObservations.Count > 0),
                validPageReferences = positive.Sum(p => p.Evidence.PageObservations.Count),
                positiveCriteriaWithReferencePageLabels = positive.Count(p => p.Label is not null),
                positiveCriteriaOverlappingReferencePages = positive.Count(p => p.Label is not null && p.Evidence.PageObservations.Any(o => p.Label.Pages.Contains(o.Page))),
                meanRpcLatencyMs = Mean(rows.Where(a => a.LatencyMs.HasValue).Select(a => a.LatencyMs!.Value)),
                meanModelLatencyMs = Mean(calls.Select(c => c.LatencyMs)),
                totalRpcLatencyMs = rows.Where(a => a.LatencyMs.HasValue).Sum(a => a.LatencyMs!.Value),
                measuredWorkMs = rows.Where(a => a.LatencyMs.HasValue).Sum(a => a.LatencyMs!.Value) + (mode == PageInputContract.SgsText ? extractionTotalMs : 0),
                extractionTotalMs = mode == PageInputContract.SgsText ? extractionTotalMs : 0,
                modelRequestsRecorded = calls.Sum(c => c.Requests), transportComparable = calls.Count(c => c.TransportComparable),
                promptTokensReported = calls.Where(c => c.HasPromptTokens).Sum(c => (long)c.PromptTokens),
                promptTokenRecords = calls.Count(c => c.HasPromptTokens),
                completionTokensReported = calls.Where(c => c.HasCompletionTokens).Sum(c => (long)c.CompletionTokens),
                completionTokenRecords = calls.Count(c => c.HasCompletionTokens),
                costUsdReported = costs.Length == 0 ? (double?)null : costs.Sum(), costRecords = costs.Length
            };
        });
        var pairs = attempts.GroupBy(a => (a.CaseId, a.Repetition)).Select(group =>
        {
            var text = group.Single(a => a.InputMode == PageInputContract.SgsText);
            var native = group.Single(a => a.InputMode == PageInputContract.NativePdf);
            var t = Response(text)?.ModelCall;
            var n = Response(native)?.ModelCall;
            bool comparable = text.Status == AttemptStatus.Scored && native.Status == AttemptStatus.Scored &&
                              t?.TransportComparable == true && n?.TransportComparable == true &&
                              t.Model == n.Model && string.Equals(t.Provider, n.Provider, StringComparison.OrdinalIgnoreCase);
            return (Text: text, Native: native, Comparable: comparable);
        }).ToArray();
        var paired = pairs.Where(p => p.Comparable).ToArray();
        return new
        {
            modes, pairedScoredAndLabeled = paired.Count(p => p.Text.ReferenceScore.HasValue && p.Native.ReferenceScore.HasValue),
            pairedSgsMaePp = Mae(paired.Select(p => p.Text)), pairedNativeMaePp = Mae(paired.Select(p => p.Native)),
            pairedLabeledCriteria = paired.Sum(p => p.Text.CriterionComparisons?.Count(c => c.Score.HasValue) ?? 0),
            pairedSgsTaskMaePp = TaskMae(paired.Select(p => p.Text)), pairedNativeTaskMaePp = TaskMae(paired.Select(p => p.Native)),
            pairs = pairs.Select(p => new { p.Text.CaseId, p.Text.Repetition, p.Text.ReferenceScore, p.Text.MaxScore,
                sgsScore = p.Text.Score, nativeScore = p.Native.Score, sgsStatus = p.Text.Status, nativeStatus = p.Native.Status, comparable = p.Comparable })
        };
    }

    private static async Task WriteReviewCsvAsync(string path, BenchmarkDataset dataset, IReadOnlyList<EvaluationAttempt> attempts, CancellationToken token)
    {
        var cases = dataset.Cases.ToDictionary(c => c.Id);
        await using var writer = ExperimentArtifactWriter.CreateCsv(path);
        await writer.WriteLineAsync("caseId,mode,repetition,criterionId,score,maxScore,referenceScore,referencePages,modelPages,observations,explanation,citationIssues,humanEvidenceCorrect,humanReviewNote".AsMemory(), token);
        foreach (var attempt in attempts.Where(a => a.Status == AttemptStatus.Scored))
        {
            var c = cases[attempt.CaseId];
            foreach (var row in Response(attempt)!.Criteria)
            {
                var criterion = c.Criteria.Single(x => x.Id == row.Id);
                var label = c.Reference.Criteria?.SingleOrDefault(x => x.CriterionId == row.Id);
                var evidence = row.Evidence.Single();
                string?[] fields = [attempt.CaseId, attempt.InputMode, attempt.Repetition.ToString(CultureInfo.InvariantCulture), row.Id,
                    (row.NormalizedScore * criterion.MaxScore).ToString("G", CultureInfo.InvariantCulture), criterion.MaxScore.ToString("G", CultureInfo.InvariantCulture),
                    label?.Score.ToString("G", CultureInfo.InvariantCulture), label is null ? "" : string.Join(";", label.Pages),
                    string.Join(";", evidence.PageObservations.Select(o => o.Page)),
                    string.Join(" | ", evidence.PageObservations.Select(o => $"p{o.Page}: {o.Observation}")), evidence.Explanation,
                    string.Join(";", evidence.CitationIssues), "", ""];
                await ExperimentArtifactWriter.WriteCsvRowAsync(writer, fields, token);
            }
        }
    }
}
