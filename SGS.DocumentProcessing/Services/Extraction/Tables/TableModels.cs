namespace SGS.DocumentProcessing.Services.Extraction.Tables;

internal sealed record Bounds(double Left, double Bottom, double Right, double Top);
internal sealed record CellResult(string Text, bool IsSpanning, bool IsPlaceholder, Bounds Bounds);
internal sealed record TableResult(string Id, int Page, Bounds Bounds, int RowCount, int ColumnCount,
    CellResult[][] Rows, string Compact, string[]? CandidateIds = null);
