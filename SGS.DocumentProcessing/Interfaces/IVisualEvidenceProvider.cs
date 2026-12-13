using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Interfaces;

public interface IVisualEvidenceProvider
{
    Task<VisualRecognitionResult> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default);
}
