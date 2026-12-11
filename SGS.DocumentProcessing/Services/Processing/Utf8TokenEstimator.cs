using System.Text;

namespace SGS.DocumentProcessing.Services.Processing;

public sealed class Utf8TokenEstimator : ITextTokenEstimator
{
    // Cheap cross-language approximation for experimenting. It is NOT a model
    // tokenizer; a production LLM budget must be checked with its real tokenizer.
    public int Estimate(string text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (Encoding.UTF8.GetByteCount(text) + 2) / 3);
}
