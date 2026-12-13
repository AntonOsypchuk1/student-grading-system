namespace SGS.DocumentProcessing.Models;

/// <summary>Provenance of a reconstructed table in its unchanged native PDF page source.</summary>
public sealed record PdfTableRegion(
    string ParentSourceId, int NativeStartOffset, int NativeLength,
    double Left, double Bottom, double Right, double Top,
    int RowCount, int ColumnCount)
{
    public bool ContainsOffset(int offset) => offset >= NativeStartOffset &&
        offset - NativeStartOffset < NativeLength;
}
