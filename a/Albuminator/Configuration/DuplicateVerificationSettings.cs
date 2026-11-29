namespace Albuminator.Configuration;

public sealed class DuplicateVerificationSettings
{
    public int BatchSize { get; init; } = 40;
    public int ImageMaxDimension { get; init; } = 512;
    public int MinMergeIterations { get; init; } = 1;
    public int MaxMergeIterations { get; init; } = 2;
    public int MaxRepairIterations { get; init; } = 2;
    public double ReductionThreshold { get; init; } = 0.8;
    public int MaxRequests { get; init; } = 200;
    public int MaxImageInputs { get; init; } = 8000;
    public int MaxOutputTokens { get; init; } = 4096;
    public int MaxRequestBytes { get; init; } = 8_000_000;

    public void Validate()
    {
        if (BatchSize is < 2 or > 100 || ImageMaxDimension is < 64 or > 1024 ||
            MinMergeIterations < 1 || MaxMergeIterations < MinMergeIterations || MaxMergeIterations > 10 ||
            MaxRepairIterations is < 1 or > 10 || !double.IsFinite(ReductionThreshold) || ReductionThreshold is <= 0 or > 1 ||
            MaxRequests is < 1 or > 10_000 || MaxImageInputs < 2 || MaxOutputTokens is < 1024 or > 32_768 ||
            MaxRequestBytes is < 100_000 or > 20_000_000)
            throw new InvalidOperationException("Check duplicateVerification settings: batchSize 2–100, imageMaxDimension 64–1024, merge/repair iterations 1–10, threshold (0,1], positive request/image limits, output tokens 1024–32768 and request bytes 100000–20000000.");
    }
}

