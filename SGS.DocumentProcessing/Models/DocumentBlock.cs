namespace SGS.DocumentProcessing.Models;

public sealed record DocumentBlock(
    string BlockId,
    DocumentContentKind Kind,
    string Text,
    string? SectionPath,
    string SourceId,
    int StartOffset)
{
    public int Length => Text.Length;
}
