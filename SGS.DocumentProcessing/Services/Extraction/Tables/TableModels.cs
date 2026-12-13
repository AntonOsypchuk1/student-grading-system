namespace SGS.DocumentProcessing.Services.Extraction.Tables;

internal sealed record Bounds(double Left, double Bottom, double Right, double Top)
{
    public bool HasGeometry => double.IsFinite(Left) && double.IsFinite(Right) &&
        double.IsFinite(Bottom) && double.IsFinite(Top) && Right > Left && Top > Bottom;
}

internal sealed record CellResult(string Text, bool IsSpanning, bool IsPlaceholder, Bounds Bounds)
{
    public bool IsPadding => Bounds == new Bounds(0, 0, 0, 0) &&
        string.IsNullOrWhiteSpace(Text) && !IsSpanning && !IsPlaceholder;
}

internal sealed record TableResult(
    string Id,
    int Page,
    Bounds Bounds,
    int RowCount,
    int ColumnCount,
    CellResult[][] Rows,
    string[]? CandidateIds = null);

internal sealed record FilterEvent(string CandidateId, string Reason);

internal sealed record FilterResult(IReadOnlyList<TableResult> Tables, IReadOnlyList<FilterEvent> Events);
