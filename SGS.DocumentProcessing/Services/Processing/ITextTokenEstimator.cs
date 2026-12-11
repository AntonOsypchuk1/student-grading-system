namespace SGS.DocumentProcessing.Services.Processing;

public interface ITextTokenEstimator
{
    int Estimate(string text);
}
