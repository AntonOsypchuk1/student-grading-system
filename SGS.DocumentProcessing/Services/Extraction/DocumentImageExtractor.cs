using DocumentFormat.OpenXml.Drawing;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using ProcessingFormat = SGS.DocumentProcessing.Models.DocumentFormat;
using VmlImageData = DocumentFormat.OpenXml.Vml.ImageData;
using WParagraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;

namespace SGS.DocumentProcessing.Services.Extraction;

/// <summary>Extracts rendered PDF raster images and embedded DOCX body pictures locally.</summary>
public sealed class DocumentImageExtractor(bool normalizeSoftMasks = false) : IDocumentImageExtractor
{
    public ExtractedDocument ExtractImages(byte[] fileBytes, ExtractedDocument document,
        CancellationToken cancellationToken = default) =>
        ExtractImagesCore(fileBytes, document, normalizeSoftMasks, cancellationToken);

    public ExtractedDocument ExtractImagesWithNormalizedSoftMasks(byte[] fileBytes, ExtractedDocument document,
        CancellationToken cancellationToken = default) =>
        ExtractImagesCore(fileBytes, document, true, cancellationToken);

    private static ExtractedDocument ExtractImagesCore(byte[] fileBytes, ExtractedDocument document,
        bool normalizeSoftMasks, CancellationToken cancellationToken)
    {
        var collector = new ImageCollector(document.Warnings);
        using var stream = new MemoryStream(fileBytes, writable: false);
        switch (document.Format)
        {
            case ProcessingFormat.Pdf:
                ExtractPdf(stream, document, collector, cancellationToken, normalizeSoftMasks);
                break;
            case ProcessingFormat.Docx:
                using (var word = WordprocessingDocument.Open(stream, false))
                {
                    ExtractDocx(word, document, collector, cancellationToken);
                }
                break;
            default:
                throw new NotSupportedException($"Image extraction is unavailable for {document.Format}.");
        }

        var sources = document.Sources.Select(s => collector.ObservedSourceIds.Contains(s.SourceId)
            ? s with { HasNonTextContent = true } : s).ToArray();
        return document with
        {
            Images = collector.Images.ToArray(),
            Sources = sources,
            Warnings = collector.Warnings.ToArray(),
            Status = document.Status == ExtractionStatus.Complete &&
                     (collector.ObservedSourceIds.Count > 0 || collector.Incomplete)
                ? ExtractionStatus.Partial : document.Status
        };
    }

    private static void ExtractPdf(Stream stream, ExtractedDocument document,
        ImageCollector collector, CancellationToken cancellationToken, bool normalizeSoftMasks)
    {
        using var pdf = new PdfDocument(new PdfReader(stream));
        string? section = null;
        for (int page = 1; page <= pdf.GetNumberOfPages(); page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = document.Sources.Single(s => s.PageNumber == page && s.TableRegion is null && s.ImageId is null);
            // Page-level association, including continuation/image-only pages.
            // Exact nearest-heading assignment needs text bounding boxes.
            section = document.Blocks.LastOrDefault(b => b.SourceId == source.SourceId
                && b.SectionPath is not null)?.SectionPath ?? section;
            var listener = new PdfImageListener(collector, source, section, cancellationToken, normalizeSoftMasks);
            try
            {
                new PdfCanvasProcessor(listener).ProcessPageContent(pdf.GetPage(page));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                collector.Warn($"PDF page {page}: image detection was incomplete ({ex.GetType().Name}).");
            }
        }
    }

    private static void ExtractDocx(WordprocessingDocument word, ExtractedDocument document,
        ImageCollector collector, CancellationToken cancellationToken)
    {
        var main = word.MainDocumentPart;
        var body = main?.Document?.Body;
        if (main is null || body is null)
        {
            return;
        }

        string? section = null;
        var headings = document.Blocks.Where(b => b.Kind == DocumentContentKind.Heading)
            .Select(b => b.Text).ToHashSet(StringComparer.Ordinal);
        foreach (var element in body.Elements())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (element is WParagraph paragraph)
            {
                string text = ExtractionTextUtilities.Normalize(paragraph.InnerText).Trim();
                if (headings.Contains(text))
                {
                    section = text;
                }
            }

            foreach (var child in element.Descendants())
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? relationship = child switch
                {
                    Blip blip => blip.Embed?.Value,
                    VmlImageData vml => vml.RelationshipId?.Value,
                    _ => null
                };
                if (string.IsNullOrEmpty(relationship))
                {
                    continue; // never fetch external images
                }

                collector.ObservedSourceIds.Add("docx-body");
                if (!main.TryGetPartById(relationship, out var part) || part is not ImagePart image)
                {
                    collector.Warn("DOCX contains an unresolved embedded image relationship.");
                    continue;
                }
                if (!collector.CanAdd())
                {
                    continue;
                }

                byte[]? bytes = ReadEmbeddedImage(image, collector, cancellationToken);
                if (bytes is null)
                {
                    continue;
                }

                collector.Add("docx-body", null, section, image.ContentType,
                    null, null, null, bytes, false);
            }
        }
    }

    private static byte[]? ReadEmbeddedImage(ImagePart image, ImageCollector collector,
        CancellationToken cancellationToken)
    {
        using var input = image.GetStream(FileMode.Open, FileAccess.Read);
        using var output = new MemoryStream();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (output.Length + read > ImageCollector.MaxImageBytes)
            {
                break;
            }

            output.Write(buffer, 0, read);
        }
        if (read != 0)
        {
            collector.Warn("An embedded DOCX image exceeded the image size limit.");
            return null;
        }

        return output.ToArray();
    }
}
