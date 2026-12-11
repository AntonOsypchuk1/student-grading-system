using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Extraction;
using TesseractOCR;
using TesseractOCR.Enums;
using OcrImage = TesseractOCR.Pix.Image;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>In-process native Tesseract OCR; the engine is reused and serialized.</summary>
public sealed class TesseractImageOcrProvider(TesseractOcrOptions options) : IImageOcrProvider, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private Engine? _engine;
    private bool _disposed;

    public Task<OcrRecognition> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
        => RecognizeCoreAsync(image, false, cancellationToken);

    public Task<OcrRecognition> RecognizeLabelAsync(DocumentImage image, CancellationToken cancellationToken = default)
        => RecognizeCoreAsync(image, true, cancellationToken);

    private async Task<OcrRecognition> RecognizeCoreAsync(DocumentImage image, bool label,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (image.ContentType is not ("image/png" or "image/jpeg" or "image/tiff" or "image/bmp" or "image/gif" or "image/webp"))
        {
            return new(OcrStatus.Skipped, Reason: $"Unsupported OCR image format: {image.ContentType}.");
        }

        options.Validate();

        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            string dataPath = Path.GetFullPath(options.TessDataPath, AppContext.BaseDirectory);
            if (!Directory.Exists(dataPath))
            {
                return new(OcrStatus.Failed, Reason: "Tesseract language data directory is missing. Check DocumentOcr:TessDataPath.");
            }

            bool fallbackAttempted = false;
            try
            {
                TesseractNativeLibraries.Configure(options.NativeLibraryDirectory);
                _engine ??= new Engine(dataPath, options.Languages, EngineMode.LstmOnly);

                return RecognizeImage(image, label, ref fallbackAttempted, cancellationToken);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Do not include student data or native diagnostic text in warnings.
                return new(OcrStatus.Failed, Reason: $"Native Tesseract OCR failed ({ex.GetType().Name}). Check native libraries, language data and image format.")
                    { FallbackUsed = fallbackAttempted };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private OcrRecognition RecognizeImage(DocumentImage image, bool label, ref bool fallbackAttempted,
        CancellationToken cancellationToken)
    {
        using var pix = OcrImage.LoadFromMemory(image.Bytes);
        if ((long)pix.Width * pix.Height > TesseractOcrOptions.MaxImagePixels)
        {
            return new(OcrStatus.Skipped, Reason: "Image exceeds OCR pixel limit.");
        }

        // Preprocess only a temporary native image; never mutate the source bytes.
        int scale = label ? 1 : options.GetEffectiveScaleFactor(pix.Width, pix.Height);

        using var gray = options.ConvertToGrayscale && pix.Depth == 32
            ? pix.ConvertRGBToGray()
            : null;

        var input = gray ?? pix;
        using var scaled = scale > 1 ? input.Scale(scale, scale) : null;
        cancellationToken.ThrowIfCancellationRequested();

        // Dispose the first page before starting a second recognition on this engine.
        var result = ReadPage(scaled ?? input, label ? 7 : options.PageSegmentationMode);
        cancellationToken.ThrowIfCancellationRequested();
        if (!label && result.Status == OcrStatus.NoText && options.FallbackToSparseText &&
            (options.PageSegmentationMode != 11 || scale != 1 || gray is not null))
        {
            fallbackAttempted = true;
            result = ReadPage(pix, 11) with { FallbackUsed = true };
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private OcrRecognition ReadPage(OcrImage image, int mode)
    {
        using var page = _engine!.Process(image, (PageSegMode)mode);
        string text = ExtractionTextUtilities.Normalize(page.Text).Trim();
        return string.IsNullOrWhiteSpace(text)
            ? new(OcrStatus.NoText)
            : new(OcrStatus.Recognized, text) { MeanConfidence = page.MeanConfidence };
    }

    public void Dispose()
    {
        _gate.Wait();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _engine?.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }
}
