using System.IO.Compression;
using iText.Kernel.Pdf;
using SGS.DocumentProcessing.Services.Extraction;

namespace SGS.ServicesTests.Documents;

public sealed class PdfSoftMaskNormalizerTests
{
    [Fact]
    public void Black_matte_is_composited_once_onto_white()
    {
        byte[] colors = [0, 0, 0, 64, 32, 0, 10, 20, 30];

        PdfSoftMaskNormalizer.CompositeOnWhite(colors, [0, 128, 255]);

        Assert.Equal(new byte[] { 255, 255, 255, 191, 159, 127, 10, 20, 30 }, colors);
    }

    [Fact]
    public void Supported_mask_produces_an_opaque_rgb_png_at_original_dimensions()
    {
        var image = CreateStream([0, 0, 0, 10, 20, 30], PdfName.DeviceRGB);
        var mask = CreateStream([0, 255], PdfName.DeviceGray);
        mask.Put(new PdfName("Matte"), new PdfArray(new float[] { 0, 0, 0 }));
        image.Put(PdfName.SMask, mask);

        byte[]? png = PdfSoftMaskNormalizer.TryNormalize(image, 2, 1);

        Assert.NotNull(png);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        Assert.Equal(new byte[] { 0, 0, 0, 2, 0, 0, 0, 1, 8, 2 }, png[16..26]);
    }

    [Fact]
    public void Unsupported_matte_and_malformed_mask_are_not_normalized()
    {
        var image = CreateStream([0, 0, 0, 10, 20, 30], PdfName.DeviceRGB);
        var mask = CreateStream([255], PdfName.DeviceGray);
        image.Put(PdfName.SMask, mask);
        Assert.Null(PdfSoftMaskNormalizer.TryNormalize(image, 2, 1));

        mask.Put(new PdfName("Matte"), new PdfArray(new float[] { 0, 0, 0 }));
        Assert.Null(PdfSoftMaskNormalizer.TryNormalize(image, 2, 1));
    }

    private static PdfStream CreateStream(byte[] samples, PdfName colorSpace)
    {
        using var output = new MemoryStream();
        using (var compressor = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            compressor.Write(samples);
        }

        var stream = new PdfStream(output.ToArray());
        stream.Put(PdfName.Width, new PdfNumber(2));
        stream.Put(PdfName.Height, new PdfNumber(1));
        stream.Put(PdfName.BitsPerComponent, new PdfNumber(8));
        stream.Put(PdfName.ColorSpace, colorSpace);
        stream.Put(PdfName.Filter, PdfName.FlateDecode);
        return stream;
    }
}
