using System.IO.Compression;
using iText.IO.Codec;
using iText.Kernel.Pdf;

namespace SGS.DocumentProcessing.Services.Extraction;

// Deliberately narrow: 8-bit RGB with a same-size grayscale soft mask and black matte.
// Do not guess at arbitrary PDF color spaces, decode arrays or page backgrounds.
internal static class PdfSoftMaskNormalizer
{
    private const int Components = 3;
    private const int BitsPerComponent = 8;
    private const int PngTrueColor = 2;
    private const int MaxPixels = 20_000_000;
    private static readonly PdfName Matte = new("Matte");

    public static byte[]? TryNormalize(PdfStream image, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels ||
            !IsSupportedStream(image, PdfName.DeviceRGB, width, height) ||
            image.ContainsKey(PdfName.Mask) || image.GetAsStream(PdfName.SMask) is not { } mask ||
            !IsSupportedStream(mask, PdfName.DeviceGray, width, height) ||
            !HasBlackMatte(mask) || mask.ContainsKey(PdfName.Mask) || mask.ContainsKey(PdfName.SMask))
        {
            return null;
        }

        int pixels = width * height;
        byte[]? colors = ReadSamples(image, pixels * Components);
        byte[]? alpha = ReadSamples(mask, pixels);
        if (colors is null || alpha is null)
        {
            return null;
        }

        CompositeOnWhite(colors, alpha);
        using var output = new MemoryStream();
        var writer = new PngWriter(output);
        writer.WriteHeader(width, height, BitsPerComponent, PngTrueColor);
        writer.WriteData(colors, width * Components);
        writer.WriteEnd();
        return output.Length <= ImageCollector.MaxImageBytes ? output.ToArray() : null;
    }

    private static bool IsSupportedStream(PdfStream stream, PdfName colorSpace, int width, int height) =>
        colorSpace.Equals(stream.GetAsName(PdfName.ColorSpace)) &&
        stream.GetAsNumber(PdfName.Width)?.IntValue() == width &&
        stream.GetAsNumber(PdfName.Height)?.IntValue() == height &&
        stream.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() == BitsPerComponent &&
        PdfName.FlateDecode.Equals(stream.GetAsName(PdfName.Filter)) &&
        !stream.ContainsKey(PdfName.DecodeParms) && !stream.ContainsKey(PdfName.Decode);

    private static bool HasBlackMatte(PdfStream mask)
    {
        var matte = mask.GetAsArray(Matte);
        return matte is not null && matte.Size() == Components &&
            Enumerable.Range(0, Components).All(index => matte.GetAsNumber(index)?.DoubleValue() == 0);
    }

    // Bound decoded samples by the declared pixel dimensions, not by the compressed stream size.
    private static byte[]? ReadSamples(PdfStream stream, int length)
    {
        using var input = new MemoryStream(stream.GetBytes(false), writable: false);
        using var inflater = new ZLibStream(input, CompressionMode.Decompress);
        byte[] samples = new byte[length];
        try
        {
            inflater.ReadExactly(samples);
            return inflater.ReadByte() == -1 ? samples : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // The black-matted RGB samples already include alpha. Composite once onto white.
    internal static void CompositeOnWhite(byte[] colors, byte[] alpha)
    {
        if ((long)alpha.Length * Components != colors.Length)
        {
            throw new ArgumentException("RGB and alpha sample counts differ.");
        }

        for (int pixel = 0; pixel < alpha.Length; pixel++)
        {
            int white = byte.MaxValue - alpha[pixel];
            for (int channel = 0; channel < Components; channel++)
            {
                int index = pixel * Components + channel;
                colors[index] = (byte)Math.Min(byte.MaxValue, colors[index] + white);
            }
        }
    }
}
