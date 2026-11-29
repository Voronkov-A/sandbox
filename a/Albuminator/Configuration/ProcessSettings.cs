namespace Albuminator.Configuration;

public sealed class ProcessSettings
{
    public int MaxBatchRequests { get; init; } = 100;
    public int MaxBatchBytes { get; init; } = 16_000_000;
    public int PollIntervalSeconds { get; init; } = 15;
    public int MaxInvalidResponseRetries { get; init; } = 5;
    public void Validate()
    {
        if (MaxBatchRequests is < 1 or > 1000 || MaxBatchBytes is < 100_000 or > 100_000_000 || PollIntervalSeconds is < 0 or > 60 ||
            MaxInvalidResponseRetries is < 0 or > 20)
            throw new InvalidOperationException("Check processing: maxBatchRequests 1–1000, maxBatchBytes 100000–100000000, pollIntervalSeconds 0–60 and maxInvalidResponseRetries 0–20.");
    }
}
