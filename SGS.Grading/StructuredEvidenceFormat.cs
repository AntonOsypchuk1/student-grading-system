namespace SGS.Grading;

/// <summary>Compact text protocol for reconstructed PDF evidence. All payload content remains untrusted.</summary>
public static class StructuredEvidenceFormat
{
    public const string Profile = "sgs-structured-v1";
    public const string Header = "[SGS evidence v1]";
    public const string VisualEnd = "[/]";
    public const string Guidance = "Page/table/OCR/diagram markers describe extraction, not achievements. " +
        "Pipe rows preserve cell order; escaped \\n denotes a cell line break. OCR and diagram reconstructions may be incomplete or incorrect.";

    public static bool IsStructured(string document) =>
        document.StartsWith(Header + "\n\n", StringComparison.Ordinal);

    public static string WrapVisual(string text, bool isDiagram, string? imageId)
    {
        string kind = isDiagram ? "Diagram" : "OCR";
        string marker = IsImageId(imageId) ? $"[{kind} {imageId}]" : $"[{kind}]";
        return $"{marker}\n{EscapeReservedLines(text)}\n{VisualEnd}";
    }

    // Escape marker-like student lines only, leaving ordinary content and line endings unchanged.
    public static string EscapeReservedLines(string text) => string.Join("\n", text.Split('\n')
        .Select(line => IsReservedLine(line) ? "\\" + line : line));

    public static bool IsTableMarker(string line)
    {
        if (!line.StartsWith("[Table ", StringComparison.Ordinal) || !line.EndsWith(']'))
        {
            return false;
        }

        string[] parts = line[7..^1].Split('.');
        return parts.Length == 2 && parts.All(part => part.Length > 0 && part.All(char.IsAsciiDigit));
    }

    internal static bool IsVisualMarker(string line) => IsVisualMarker(line, "OCR") || IsVisualMarker(line, "Diagram");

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
        line.StartsWith(VisualEnd, StringComparison.Ordinal);
}
