using OpenCvSharp;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

/// <summary>Conservative, experimental recognizer for GNS3 raster canvases with green interface badges.
/// Detects visible straight, undirected links; does not infer network state or configuration.</summary>
public sealed class OpenCvDiagramRecognizer(IImageOcrProvider ocrProvider) : IDiagramRecognizer
{
    private const int MaxSide = 1600;
    private const int MaxNodes = 24;
    private const double MinLineCoverage = .85;

    public async Task<DiagramGraph?> RecognizeAsync(DocumentImage image, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (image.IsLikelyDecorative || image.ContentType is not ("image/png" or "image/jpeg") ||
            image.PixelWidth is < 160 or > MaxSide || image.PixelHeight is < 90 or > MaxSide)
        {
            return null;
        }

        using var raster = Cv2.ImDecode(image.Bytes, ImreadModes.Color);
        if (raster.Empty() || raster.Width is < 160 or > MaxSide || raster.Height is < 90 or > MaxSide)
        {
            return null;
        }

        var background = EstimateBackground(raster);
        if (Math.Min(background.Val0, Math.Min(background.Val1, background.Val2)) < 175 ||
            Math.Max(background.Val0, Math.Max(background.Val1, background.Val2)) -
            Math.Min(background.Val0, Math.Min(background.Val1, background.Val2)) > 35)
        {
            return null;
        }

        using var canvas = new Mat();
        Cv2.InRange(raster, Offset(background, -8), Offset(background, 8), canvas);
        if (Cv2.CountNonZero(canvas) < .62 * raster.Width * raster.Height)
        {
            return null;
        }

        var badges = FindInterfaceBadges(raster);
        if (badges.Length < 2 || badges.Length > 2 * MaxNodes)
        {
            return null;
        }

        var shapes = FindNodes(raster, background, badges);
        if (shapes.Length is < 2 or > MaxNodes)
        {
            return null;
        }

        using var gray = new Mat();
        Cv2.CvtColor(raster, gray, ColorConversionCodes.BGR2GRAY);
        using var dark = new Mat();
        Cv2.Threshold(gray, dark, 105, 255, ThresholdTypes.BinaryInv);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(9, 9));
        Cv2.Dilate(dark, dark, kernel);
        var edges = FindEdges(dark, shapes, badges, cancellationToken);

        // Reject unrelated UI shapes and disconnected/ambiguous candidates rather than inventing edges.
        if (!IsConnected(shapes.Length, edges))
        {
            return null;
        }

        foreach (var badge in badges)
        {
            Cv2.Rectangle(gray, badge, Scalar.All(236), -1);
        }

        var nodes = await ReadNodesAsync(image, gray, shapes, cancellationToken);

        // A geometry candidate with no readable device names is not useful as grading evidence.
        return nodes.Count(n => n.Label is not null) >= 2 ? new(nodes, edges) : null;
    }

    private static List<DiagramEdge> FindEdges(Mat dark, Rect[] shapes, Rect[] badges,
        CancellationToken cancellationToken)
    {
        var edges = new List<DiagramEdge>();
        for (int i = 0; i < shapes.Length; i++)
        {
            for (int j = i + 1; j < shapes.Length; j++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                double coverage = MeasureLine(dark, shapes, badges, i, j);
                if (coverage >= MinLineCoverage)
                {
                    edges.Add(new(NodeId(i), NodeId(j), Math.Round(coverage, 3)));
                }
            }
        }

        return edges;
    }

    private async Task<List<DiagramNode>> ReadNodesAsync(DocumentImage image, Mat gray, Rect[] shapes,
        CancellationToken cancellationToken)
    {
        var nodes = new List<DiagramNode>(shapes.Length);
        for (int i = 0; i < shapes.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var shape = shapes[i];
            // Device names in this GNS3 rendering sit immediately above the icon.
            var label = await ReadLabelAsync(image, gray, shape, cancellationToken);
            nodes.Add(new(NodeId(i), label.Text, label.Confidence,
                new(shape.X, shape.Y, shape.Width, shape.Height), ClassifyIcon(shape)));
        }

        return nodes;
    }

    private static Scalar EstimateBackground(Mat raster)
    {
        // Bounded sampling, robust to the minority of pixels occupied by icons, lines and text.
        var channels = new[] { new List<byte>(), new List<byte>(), new List<byte>() };
        int height = raster.Height;
        int width = raster.Width;
        for (int y = 0; y < height; y += 8)
        {
            for (int x = 0; x < width; x += 8)
            {
                var bgr = raster.At<Vec3b>(y, x);
                channels[0].Add(bgr.Item0);
                channels[1].Add(bgr.Item1);
                channels[2].Add(bgr.Item2);
            }
        }
        foreach (var channel in channels)
        {
            channel.Sort();
        }

        return new(channels[0][channels[0].Count / 2], channels[1][channels[1].Count / 2],
            channels[2][channels[2].Count / 2]);
    }

    private static Scalar Offset(Scalar color, int delta) => new(
        Math.Clamp(color.Val0 + delta, 0, 255), Math.Clamp(color.Val1 + delta, 0, 255),
        Math.Clamp(color.Val2 + delta, 0, 255));

    private static Rect[] FindInterfaceBadges(Mat raster)
    {
        using var hsv = new Mat();
        using var green = new Mat();
        Cv2.CvtColor(raster, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(60, 100, 70), new Scalar(85, 255, 255), green);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.MorphologyEx(green, green, MorphTypes.Close, kernel);
        return Contours(green, (r, area) => r.Width is >= 13 and <= 65 && r.Height is >= 8 and <= 35 &&
            r.Width / (double)r.Height is > .9 and < 4 && area > 50);
    }

    private static Rect[] FindNodes(Mat raster, Scalar background, Rect[] badges)
    {
        using var foreground = new Mat();
        Cv2.InRange(raster, Offset(background, -20), Offset(background, 20), foreground);
        Cv2.BitwiseNot(foreground, foreground);
        foreach (var badge in badges)
        {
            Cv2.Rectangle(foreground, new Rect(badge.X - 1, badge.Y - 1, badge.Width + 2, badge.Height + 2), Scalar.Black, -1);
        }

        // Opening removes thin connection strokes and text; closing reconnects icon interiors.
        using var open = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(5, 5));
        using var close = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(7, 7));
        Cv2.MorphologyEx(foreground, foreground, MorphTypes.Open, open);
        Cv2.MorphologyEx(foreground, foreground, MorphTypes.Close, close);
        return Contours(foreground, (r, area) => r.Width is >= 18 and <= 180 && r.Height is >= 14 and <= 110 &&
            r.Width / (double)r.Height is > .45 and < 5 && area > 180)
            .OrderBy(r => r.Y).ThenBy(r => r.X).ToArray();
    }

    private static Rect[] Contours(Mat mask, Func<Rect, double, bool> predicate)
    {
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return contours.Select(contour => (Bounds: Cv2.BoundingRect(contour), Area: Cv2.ContourArea(contour)))
            .Where(item => predicate(item.Bounds, item.Area)).Select(item => item.Bounds).ToArray();
    }

    private static double MeasureLine(Mat dark, Rect[] nodes, Rect[] badges, int from, int to)
    {
        var a = Center(nodes[from]);
        var b = Center(nodes[to]);
        double length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
        int steps = (int)Math.Ceiling(length);
        int samples = 0;
        int hits = 0;
        for (int step = 0; step <= steps; step++)
        {
            double t = step / (double)Math.Max(steps, 1);
            var p = new Point((int)Math.Round(a.X + (b.X - a.X) * t), (int)Math.Round(a.Y + (b.Y - a.Y) * t));
            if (Contains(nodes[from], p, 2) || Contains(nodes[to], p, 2))
            {
                continue;
            }

            // A straight line through a third icon is not an edge between its end nodes.
            for (int i = 0; i < nodes.Length; i++)
            {
                if (i != from && i != to && Contains(nodes[i], p, 2))
                {
                    return 0;
                }
            }

            bool obscured = false;
            foreach (var badge in badges)
            {
                if (Contains(badge, p, 3))
                {
                    obscured = true;
                    break;
                }
            }

            if (obscured)
            {
                continue;
            }

            samples++;
            if (dark.At<byte>(p.Y, p.X) != 0)
            {
                hits++;
            }
        }
        return samples >= 15 ? hits / (double)samples : 0;
    }

    private static Point2d Center(Rect r) => new(r.X + r.Width / 2.0, r.Y + r.Height / 2.0);
    private static bool Contains(Rect r, Point p, int padding) => p.X >= r.X - padding && p.Y >= r.Y - padding &&
        p.X <= r.Right + padding && p.Y <= r.Bottom + padding;
    private static string NodeId(int index) => $"n{index + 1}";

    // Aspect/size signatures of the supported GNS3 icon family, not semantic classification.
    private static string? ClassifyIcon(Rect r) => r switch
    {
        { Width: >= 90, Height: >= 45 } => "cloud-like icon",
        { Width: >= 45 and <= 75, Height: >= 49 and <= 75 } when r.Width / (double)r.Height is >= .8 and <= 1.3 => "router-like icon",
        { Width: >= 58 and <= 85, Height: >= 20 and <= 40 } => "switch-like icon",
        { Width: >= 35 and <= 58, Height: >= 32 and <= 48 } => "computer-like icon",
        _ => null
    };

    private static bool IsConnected(int count, IReadOnlyList<DiagramEdge> edges)
    {
        var visited = new HashSet<string> { NodeId(0) };
        bool changed;
        do
        {
            changed = false;
            foreach (var edge in edges)
            {
                if (visited.Contains(edge.From))
                {
                    changed |= visited.Add(edge.To);
                }

                if (visited.Contains(edge.To))
                {
                    changed |= visited.Add(edge.From);
                }
            }
        } while (changed);
        return visited.Count == count;
    }

    private async Task<(string? Text, float? Confidence)> ReadLabelAsync(DocumentImage original, Mat gray,
        Rect shape, CancellationToken cancellationToken)
    {
        int width = Math.Max(shape.Width + 12, shape.Height >= 49 && shape.Width / (double)shape.Height < 1.3 ? 155 : 72);
        int x = Math.Max(0, shape.X + shape.Width / 2 - width / 2);
        int right = Math.Min(gray.Width, shape.X + shape.Width / 2 + width / 2);
        int y = Math.Max(0, shape.Y - 24);
        int bottom = shape.Y - 1;
        if (right <= x || bottom <= y)
        {
            return (null, null);
        }

        using var crop = new Mat(gray, new Rect(x, y, right - x, bottom - y));
        // Find aligned text-sized components to crop tightly around the label, excluding
        // nearby connection strokes. Keep the original grayscale pixels and punctuation.
        var tightBounds = FindLabelBounds(crop);
        using var tight = tightBounds is not null ? new Mat(crop, tightBounds.Value) : null;
        var preferred = await ReadCropAsync(original, tight ?? crop, tight is null ? 3 : 4, cancellationToken);
        if (tight is null || preferred.Confidence is >= .75f)
        {
            return preferred;
        }

        // A crop can omit an occluded character; try the less constrained region once.
        var alternate = await ReadCropAsync(original, crop, 3, cancellationToken);
        return (alternate.Confidence ?? 0) > (preferred.Confidence ?? 0) ? alternate : preferred;
    }

    private static Rect? FindLabelBounds(Mat crop)
    {
        using var mask = new Mat();
        Cv2.Threshold(crop, mask, 149, 255, ThresholdTypes.BinaryInv);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        int count = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids);
        var letters = new List<(Rect Bounds, double CenterY)>();
        for (int i = 1; i < count; i++)
        {
            var r = new Rect(stats.At<int>(i, 0), stats.At<int>(i, 1), stats.At<int>(i, 2), stats.At<int>(i, 3));
            if (r.Width is >= 2 and <= 22 && r.Height is >= 4 and <= 18 && stats.At<int>(i, 4) >= 6 &&
                r.Y > 0 && r.Bottom < crop.Height)
            {
                letters.Add((r, centroids.At<double>(i, 1)));
            }
        }
        if (letters.Count < 2)
        {
            return null;
        }

        var anchor = letters.MaxBy(a => letters.Count(b => Math.Abs(b.CenterY - a.CenterY) <= 4));
        var line = letters.Where(b => Math.Abs(b.CenterY - anchor.CenterY) <= 4).Select(b => b.Bounds).ToArray();
        if (line.Length < 2)
        {
            return null;
        }

        int x = Math.Max(0, line.Min(r => r.X) - 1);
        int y = Math.Max(0, line.Min(r => r.Y) - 1);
        int right = Math.Min(crop.Width, line.Max(r => r.Right) + 1);
        int bottom = Math.Min(crop.Height, line.Max(r => r.Bottom) + 1);
        return new Rect(x, y, right - x, bottom - y);
    }

    private async Task<(string? Text, float? Confidence)> ReadCropAsync(DocumentImage original, Mat crop,
        int factor, CancellationToken cancellationToken)
    {
        using var padded = new Mat();
        using var enlarged = new Mat();
        Cv2.CopyMakeBorder(crop, padded, 8, 8, 8, 8, BorderTypes.Constant, Scalar.All(236));
        Cv2.Resize(padded, enlarged, new Size(0, 0), factor, factor, InterpolationFlags.Cubic);
        Cv2.ImEncode(".png", enlarged, out byte[] bytes);
        var result = await ocrProvider.RecognizeLabelAsync(original with
        {
            ContentType = "image/png", Bytes = bytes, PixelWidth = enlarged.Width, PixelHeight = enlarged.Height,
            IsLikelyDecorative = false
        }, cancellationToken);
        string text = result.Text.Trim();
        return result.Status == OcrStatus.Recognized && result.MeanConfidence is >= .3f &&
            text.Length is >= 1 and <= 80 && text.Any(char.IsLetterOrDigit) && !text.Contains('\n')
            ? (text, result.MeanConfidence) : (null, null);
    }
}
