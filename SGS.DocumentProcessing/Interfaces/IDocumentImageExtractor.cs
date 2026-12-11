using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Interfaces;

public interface IDocumentImageExtractor
{
    ExtractedDocument ExtractImages(byte[] fileBytes, ExtractedDocument document,
        CancellationToken cancellationToken = default);
}
