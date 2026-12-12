using Microsoft.Extensions.Logging.Abstractions;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;
using SGS.DocumentProcessing.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Configuration;
using SGS.Experiments.Datasets;

namespace SGS.Experiments.Commands;

internal static class PrepareDatasetCommand
{
    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken cancellationToken)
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
                cancellationToken, settings.Chunking, ocrOptions.PageSegmentationMode,
                ocrOptions.ImageScaleFactor, ocrOptions.ConvertToGrayscale, ocrOptions.FallbackToSparseText,
                settings.EnableDiagramRecognition ? DiagramGraph.Profile : "disabled");

        await ExperimentArtifactWriter.WriteNewJsonAsync(settings.PreparedPath, result, cancellationToken);
        Console.WriteLine($"Prepared {result.Submissions.Count} cases; " +
                          $"{result.Submissions.Count(s => s.Status != SGS.DocumentProcessing.Models.ExtractionStatus.Complete)} partial/unreadable. No model calls.");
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
}
