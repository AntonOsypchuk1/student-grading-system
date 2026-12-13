namespace SGS.DocumentProcessing.Contracts;

public static class DocumentTransferLimits
{
    public const int MaxDocumentBytes = 32 * 1024 * 1024;
    public const int MaxChunkBytes = 64 * 1024;
    public const int MaxFrameMessageBytes = 128 * 1024;
    public const int MaxSnapshotMessageBytes = 16 * 1024 * 1024;
}
