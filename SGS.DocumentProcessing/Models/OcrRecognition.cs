namespace SGS.DocumentProcessing.Models;

public sealed record OcrRecognition(OcrStatus Status, string Text = "", string? Reason = null)
{
    public float? MeanConfidence { get; init; }
    public bool FallbackUsed { get; init; }
}
