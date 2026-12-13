namespace SGS.Evidence;

/// <summary>Compact text protocol for reconstructed PDF evidence. All payload content remains untrusted.</summary>
public static class StructuredEvidenceFormat
{
    public const string Profile = "sgs-structured-v2";
    public const string Header = "[SGS evidence v2]";
    private const string LegacyHeader = "[SGS evidence v1]";
    public const string VisualEnd = "[/]";
    public const string VisualProvisional = "Visual extraction: provisional.";
    public const string VisualLimited = "Visual extraction: limited.";
    public const string VisualUncertain = "Visual extraction: uncertain.";
    public const string VisualUnavailable = "Visual extraction: unavailable.";
    public const string Guidance = "Page/table/OCR/diagram markers describe extraction, not achievements. " +
        "Table continuations share their original table context. Page markers are provenance, not evidence boundaries. " +
        "Pipe rows preserve cell order; escaped \\n denotes a cell line break. OCR and diagram reconstructions may be incomplete or incorrect. " +
        "Visual extraction status is metadata, not an achievement. OCR and vision of one image are not independent proof. " +
        "Limited means readable with reported caveats, not verified. Use only claims supported despite those caveats. " +
        "Do not infer an incorrect student result from an unavailable or uncertain interpretation.";

    public static bool IsStructured(string document) =>
        document.StartsWith(Header + "\n\n", StringComparison.Ordinal) ||
        document.StartsWith(LegacyHeader + "\n\n", StringComparison.Ordinal);

    public static string WrapVisual(string text, bool isDiagram, string? imageId)
    {
        return WrapVisual(text, isDiagram ? "Diagram" : "OCR", imageId);
    }

    public static string WrapRecognition(string text, string? imageId) => WrapVisual(text, "Visual", imageId);

    private static string WrapVisual(string text, string kind, string? imageId)
    {
        string marker = IsImageId(imageId) ? $"[{kind} {imageId}]" : $"[{kind}]";
        return $"{marker}\n{EscapeReservedLines(text)}\n{VisualEnd}";
    }

    // Escape marker-like student lines only, leaving ordinary content and line endings unchanged.
    public static string EscapeReservedLines(string text) => string.Join("\n", text.Split('\n')
        .Select(line => IsReservedLine(line) ? "\\" + line : line));

    public static bool IsTableMarker(string line) => TryGetTableId(line, out _);

    public static string MarkContinuation(string text, string rootText)
    {
        int end = text.IndexOf('\n');
        int rootEnd = rootText.IndexOf('\n');
        if (end < 0 || rootEnd < 0 || !TryGetTableId(text[..end], out string id) ||
            !TryGetTableId(rootText[..rootEnd], out string rootId))
        {
            return text;
        }

        return $"[Table {id} continues {rootId}]" + text[end..];
    }

    internal static bool TryGetTableId(string line, out string id)
    {
        id = "";
        if (!line.StartsWith("[Table ", StringComparison.Ordinal) || !line.EndsWith(']'))
        {
            return false;
        }

        string candidate = line[7..^1];
        if (!IsTableId(candidate))
        {
            return false;
        }

        id = candidate;
        return true;
    }

    internal static bool TryGetContinuation(string line, out string id, out string rootId)
    {
        id = "";
        rootId = "";
        if (!line.StartsWith("[Table ", StringComparison.Ordinal) || !line.EndsWith(']'))
        {
            return false;
        }

        string[] parts = line[7..^1].Split(" continues ", StringSplitOptions.None);
        if (parts.Length != 2 || !IsTableId(parts[0]) || !IsTableId(parts[1]) || parts[0] == parts[1])
        {
            return false;
        }

        id = parts[0];
        rootId = parts[1];
        return true;
    }

    private static bool IsTableId(string value)
    {
        string[] parts = value.Split('.');
        return parts.Length == 2 && parts.All(part => part.Length > 0 && part.All(char.IsAsciiDigit));
    }

    internal static bool IsVisualMarker(string line) => IsVisualMarker(line, "OCR") || IsVisualMarker(line, "Diagram") ||
        IsVisualMarker(line, "Visual");

    private static bool IsVisualMarker(string line, string kind)
    {
        string prefix = $"[{kind} ";
        return line == $"[{kind}]" || (line.StartsWith(prefix, StringComparison.Ordinal) &&
            line.EndsWith(']') && IsImageId(line[prefix.Length..^1]));
    }

    private static bool IsImageId(string? value) => value is not null && value.Length > 4 &&
        value.StartsWith("img-", StringComparison.Ordinal) && value[4..].All(char.IsAsciiDigit);

    private static bool IsReservedLine(string line) =>
        line.StartsWith("[PDF page ", StringComparison.Ordinal) ||
        line.StartsWith("[SGS evidence ", StringComparison.Ordinal) ||
        line.StartsWith("[Table ", StringComparison.Ordinal) ||
        line.StartsWith("[OCR", StringComparison.Ordinal) ||
        line.StartsWith("[Diagram", StringComparison.Ordinal) ||
        line.StartsWith("[Visual", StringComparison.Ordinal) ||
        line.StartsWith(VisualEnd, StringComparison.Ordinal);
}
