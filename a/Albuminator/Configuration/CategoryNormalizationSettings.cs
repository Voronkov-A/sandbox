namespace Albuminator.Configuration;

public sealed class CategoryNormalizationSettings
{
    public int BatchSize { get; init; } = 3000;
    public int ExtractionBatchSize { get; init; } = 100;
    public int MaxInputTokens { get; init; } = 128_000;
    public int MaxOutputTokens { get; init; } = 96_000;
    public int EstimatedOutputTokensPerItem { get; init; } = 24;
    public int MaxRequestBytes { get; init; } = 1_000_000;
    public int MinIterations { get; init; } = 3;
    public int MaxIterations { get; init; } = 10;
    public int LowProgressIterations { get; init; } = 2;
    public double ReductionThreshold { get; init; } = 0.8;
    public int ExamplesPerCategory { get; init; } = 3;

    public void Validate()
    {
        if (BatchSize is < 2 or > 10000 || ExtractionBatchSize is < 1 or > 500 || MaxInputTokens is < 2048 or > 800000 ||
            MaxOutputTokens is < 1024 or > 128000 || EstimatedOutputTokensPerItem is < 8 or > 512 || MaxRequestBytes is < 32000 or > 4000000 ||
            MinIterations < 1 || MaxIterations < MinIterations || MaxIterations > 20 || LowProgressIterations < 1 || LowProgressIterations > MaxIterations ||
            !double.IsFinite(ReductionThreshold) || ReductionThreshold is <= 0 or > 1 || ExamplesPerCategory is < 1 or > 10)
            throw new InvalidOperationException("Check categoryNormalization batch, token/byte, iteration, reduction and example limits.");
    }
}
