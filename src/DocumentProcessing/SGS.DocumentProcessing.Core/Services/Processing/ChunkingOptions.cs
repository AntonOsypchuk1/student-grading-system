namespace SGS.DocumentProcessing.Services.Processing;

public sealed record ChunkingOptions
{
    // These are estimated tokens, not tokens counted by a particular LLM tokenizer.
    public int MaxEstimatedTokens { get; init; } = 512;
    public int OverlapEstimatedTokens { get; init; } = 64;
    public bool SplitAtSectionBoundaries { get; init; } = true;
    public bool SplitAtPageBoundaries { get; init; } = true;
    public bool PreferBlockBoundaries { get; init; } = true;

    public void Validate()
    {
        if (MaxEstimatedTokens < 8)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxEstimatedTokens));
        }

        if (OverlapEstimatedTokens < 0 || OverlapEstimatedTokens >= MaxEstimatedTokens)
        {
            throw new ArgumentOutOfRangeException(nameof(OverlapEstimatedTokens));
        }
    }
}
