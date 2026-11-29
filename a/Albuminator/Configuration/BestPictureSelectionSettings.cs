namespace Albuminator.Configuration;

public sealed class BestPictureSelectionSettings
{
    public int BatchSize { get; init; } = 40;
    public int ImageMaxDimension { get; init; } = 512;
    public int MaxOutputTokens { get; init; } = 128;
    public int MaxRequestBytes { get; init; } = 8_000_000;

    public void Validate()
    {
        if (BatchSize is < 2 or > 100 || ImageMaxDimension is < 64 or > 1024 ||
            MaxOutputTokens is < 64 or > 1024 || MaxRequestBytes is < 100_000 or > 20_000_000)
            throw new InvalidOperationException("Check bestPictureSelection: batchSize 2–100, imageMaxDimension 64–1024, maxOutputTokens 64–1024 and maxRequestBytes 100000–20000000.");
    }
}
