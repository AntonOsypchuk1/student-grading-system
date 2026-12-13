namespace SGS.DocumentProcessing.Services.Extraction.Tables;

internal static class TableTextSerializer
{
    public static string Serialize(string id, CellResult[][] rows)
    {
        string body = string.Join("\n", rows.Select(SerializeRow));
        return $"[Table {id}]\n{body}";
    }

    private static string SerializeRow(CellResult[] row) =>
        "|" + string.Join("|", row.Select(cell => EscapeCell(cell.Text))) + "|";

    private static string EscapeCell(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }
}
