using System.Security;
using System.Text;

internal static class TableNormalizer
{
    // Coordinates are PDF points. Only remove a column when every cell is empty
    // and its physical width is consistently tiny. Ordinary empty cells stay.
    private const double MaxArtifactColumnWidth = 2.0;

    public static CellResult[][] Normalize(CellResult[][] rows)
    {
        int width = rows.Max(r => r.Length);
        if (rows.Any(r => r.Length != width))
            throw new InvalidDataException("Nonrectangular candidate grid.");

        var columns = Enumerable.Range(0, width).ToList();
        // Remove only trailing synthetic padding, never an internal empty slot.
        while (columns.Count > 2 && rows.All(r => IsPadding(r[columns[^1]])))
            columns.RemoveAt(columns.Count - 1);

        foreach (int col in columns.Skip(1).Take(columns.Count - 2).ToArray())
        {
            if (rows.All(r => IsNarrowEmpty(r[col]) && HasBounds(r[col - 1].Bounds) &&
                HasBounds(r[col + 1].Bounds) &&
                Math.Abs(r[col - 1].Bounds.Right - r[col].Bounds.Left) <= 0.5 &&
                Math.Abs(r[col].Bounds.Right - r[col + 1].Bounds.Left) <= 0.5))
                columns.Remove(col);
        }

        return rows.Select(r => columns.Select(i => r[i] with
        {
            Text = string.Join("\n", r[i].Text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n').Select(line => line.Trim())).Trim()
        }).ToArray()).ToArray();
    }

    internal static bool HasBounds(Bounds b) => double.IsFinite(b.Left) && double.IsFinite(b.Right) &&
        double.IsFinite(b.Bottom) && double.IsFinite(b.Top) && b.Right > b.Left && b.Top > b.Bottom;
    internal static bool IsPadding(CellResult c) => c.Bounds == new Bounds(0, 0, 0, 0) &&
        string.IsNullOrWhiteSpace(c.Text) && !c.IsSpanning && !c.IsPlaceholder;
    private static bool IsNarrowEmpty(CellResult c) => HasBounds(c.Bounds) &&
        c.Bounds.Right - c.Bounds.Left <= MaxArtifactColumnWidth && string.IsNullOrWhiteSpace(c.Text) &&
        !c.IsSpanning && !c.IsPlaceholder;

    public static TableResult Render(string id, int page, Bounds bounds, CellResult[][] rows, string[] candidateIds)
    {
        string body = string.Join("\n", rows.Select(row => "|" + string.Join("|", row.Select(cell => EscapeCell(cell.Text))) + "|"));
        string compact = $"[Table {id}]\n{body}";
        string xml = $"<block id=\"{id}\" type=\"table\" page=\"{page}\">\n{SecurityElement.Escape(body)}\n</block>";
        return new TableResult(id, page, bounds, rows.Length, rows[0].Length, rows, compact, xml,
            Encoding.UTF8.GetByteCount(compact), Encoding.UTF8.GetByteCount(xml), candidateIds);
    }

    private static string EscapeCell(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
