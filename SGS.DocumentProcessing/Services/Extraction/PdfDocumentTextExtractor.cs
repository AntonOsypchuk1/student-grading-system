using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using Microsoft.Extensions.Logging;
using ProcessingFormat = SGS.DocumentProcessing.Models.DocumentFormat;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction.Tables;

namespace SGS.DocumentProcessing.Services.Extraction;

/// <summary>
/// Uses the existing iText dependency for both legacy text and page-aware extraction.
/// </summary>
public class PdfDocumentTextExtractor(ILogger<PdfDocumentTextExtractor> logger)
    : IStructuredDocumentTextExtractor
{
    public bool CanExtract(string filePath) =>
        Path.GetExtension(filePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    // Preserve the old contract for the existing DocumentService and its consumers.
    public async Task<string> ExtractTextAsync(byte[] fileBytes, CancellationToken cancellationToken = default)
    {
        var document = await ExtractCoreAsync(fileBytes, false, cancellationToken);
        return string.Join(Environment.NewLine, document.Sources.Select(s => s.Text)) + Environment.NewLine;
    }

    public Task<ExtractedDocument> ExtractStructuredAsync(
        byte[] fileBytes, CancellationToken cancellationToken = default) =>
        ExtractCoreAsync(fileBytes, true, cancellationToken);

    private Task<ExtractedDocument> ExtractCoreAsync(byte[] fileBytes, bool recognizeTables,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileBytes);
        var sources = new List<DocumentSource>();
        var warnings = new List<string>();
        IReadOnlyList<DocumentSource> tables = [];
        bool incompleteTables = false;
        try
        {
            using var stream = new MemoryStream(fileBytes, writable: false);
            using var reader = new PdfReader(stream);
            using var pdf = new PdfDocument(reader);
            logger.LogInformation("Extracting text from {PageCount} PDF pages", pdf.GetNumberOfPages());

            for (int pageNumber = 1; pageNumber <= pdf.GetNumberOfPages(); pageNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sources.Add(ExtractPage(pdf.GetPage(pageNumber), pageNumber, warnings));
            }

            if (recognizeTables)
            {
                (tables, incompleteTables) = PdfTableExtractor.Extract(fileBytes, pdf, sources, warnings, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to extract structured PDF text");
            throw;
        }

        var (cleanedSources, cleanedBlocks) = PdfBoilerplateCleaner.Clean(sources, warnings, tables);
        var document = ExtractionTextUtilities.Build(
            ExtractionTextUtilities.DocumentId(fileBytes),
            ProcessingFormat.Pdf,
            cleanedSources,
            cleanedBlocks,
            warnings);
        if (incompleteTables && document.Status == ExtractionStatus.Complete)
        {
            document = document with { Status = ExtractionStatus.Partial };
        }

        return Task.FromResult(document);
    }

    private static DocumentSource ExtractPage(PdfPage page, int pageNumber, List<string> warnings)
    {
        string text = ExtractionTextUtilities.Normalize(
            PdfTextExtractor.GetTextFromPage(page, new LocationTextExtractionStrategy()));
        bool hasImages = ContainsImages(page.GetResources().GetPdfObject());
        bool empty = string.IsNullOrWhiteSpace(text);

        if (empty)
        {
            warnings.Add($"PDF page {pageNumber} contains no extractable text; OCR or manual review may be needed.");
        }

        if (hasImages)
        {
            warnings.Add($"PDF page {pageNumber} contains images that were not interpreted.");
        }

        return new DocumentSource($"pdf-page-{pageNumber:D4}", pageNumber, text,
            empty ? SourceExtractionStatus.EmptyOrUnreadable : SourceExtractionStatus.Extracted, hasImages);
    }

    // Inspect XObjects (including nested Form resources) rather than logging raw PDF streams.
    private static bool ContainsImages(PdfDictionary? resources, int depth = 0)
    {
        if (resources is null || depth > 8)
        {
            return false;
        }

        var objects = resources.GetAsDictionary(PdfName.XObject);
        if (objects is null)
        {
            return false;
        }

        foreach (var key in objects.KeySet())
        {
            var stream = objects.GetAsStream(key);
            if (stream is null)
            {
                continue;
            }

            var subtype = stream.GetAsName(PdfName.Subtype);
            if (PdfName.Image.Equals(subtype))
            {
                return true;
            }

            if (PdfName.Form.Equals(subtype) &&
                ContainsImages(stream.GetAsDictionary(PdfName.Resources), depth + 1))
            {
                return true;
            }
        }
        return false;
    }
}
