namespace SGS.DocumentProcessing.Models;

// PDF user-space coordinates (origin at bottom left, before page rotation).
// DOCX has no reliable physical coordinates without rendering.
public sealed record ImageBounds(float X, float Y, float Width, float Height);
