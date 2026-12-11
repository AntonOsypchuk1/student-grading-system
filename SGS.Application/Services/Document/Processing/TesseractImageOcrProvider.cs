using System.Runtime.InteropServices;
using SGS.Application.Common.Options;
using SGS.Application.Interfaces;
using SGS.Application.Models.DocumentProcessing;
using SGS.Application.Services.Document.Extraction;
using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.InteropDotNet;
using OcrImage = TesseractOCR.Pix.Image;

namespace SGS.Application.Services.Document.Processing;

/// <summary>In-process native Tesseract OCR; the engine is reused and serialized.</summary>
public sealed class TesseractImageOcrProvider(TesseractOcrOptions options) : IImageOcrProvider, IDisposable
{
    private static readonly object NativeConfigurationLock = new();
    private static bool LinuxConfigured;
    private static string? NativeDirectory;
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

        if (options.PageSegmentationMode is < 0 or > 13
            || options.ImageScaleFactor is < 1 or > 3
            || string.IsNullOrWhiteSpace(options.Languages)
            || string.IsNullOrWhiteSpace(options.TessDataPath))
        {
            throw new InvalidOperationException("Invalid DocumentOcr configuration.");
        }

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
                ConfigureNativeLibraries();
                _engine ??= new Engine(dataPath, options.Languages, EngineMode.LstmOnly);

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

    private OcrRecognition ReadPage(OcrImage image, int mode)
    {
        using var page = _engine!.Process(image, (PageSegMode)mode);
        string text = ExtractionTextUtilities.Normalize(page.Text).Trim();
        return string.IsNullOrWhiteSpace(text)
            ? new(OcrStatus.NoText)
            : new(OcrStatus.Recognized, text) { MeanConfidence = page.MeanConfidence };
    }

    private void ConfigureNativeLibraries()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        lock (NativeConfigurationLock)
        {
            string directory = string.IsNullOrWhiteSpace(options.NativeLibraryDirectory)
                ? AppContext.BaseDirectory
                : Path.GetFullPath(options.NativeLibraryDirectory, AppContext.BaseDirectory);
            if (LinuxConfigured)
            {
                if (NativeDirectory != directory)
                {
                    throw new InvalidOperationException("The native library path is process-wide.");
                }

                return;
            }
            // The wrapper expects versioned aliases under the architecture directory.
            LibraryLoader.Instance.CustomSearchPath = directory;
            NativeLibrary.SetDllImportResolver(typeof(Engine).Assembly, (name, assembly, searchPath) =>
                name == "libdl" && NativeLibrary.TryLoad("libdl.so.2", assembly, searchPath, out IntPtr handle)
                    ? handle : IntPtr.Zero);
            NativeDirectory = directory;
            LinuxConfigured = true;
        }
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
