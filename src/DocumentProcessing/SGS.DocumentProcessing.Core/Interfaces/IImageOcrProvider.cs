using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Interfaces;

public interface IImageOcrProvider
{
    Task<OcrRecognition> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default);
    Task<OcrRecognition> RecognizeLabelAsync(DocumentImage image, CancellationToken cancellationToken = default)
        => RecognizeAsync(image, cancellationToken);
}
