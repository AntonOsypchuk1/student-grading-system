namespace SGS.DocumentProcessing.Models;

public sealed record ImageOcrResult(string ImageId, OcrStatus Status, string Text, string? Reason)
{
    public float? MeanConfidence { get; init; }
    public bool FallbackUsed { get; init; }
}
