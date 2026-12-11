using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Interfaces;

public interface IDiagramRecognizer
{
    Task<DiagramGraph?> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default);
}
