namespace Albuminator.Configuration;

public sealed class GlobalRankingSettings
{
    public int BatchSize { get; init; } = 5;
    public int ImageMaxDimension { get; init; } = 512;
    public int MaxOutputTokens { get; init; } = 512;
    public int MaxRequestBytes { get; init; } = 8_000_000;
    public int MinRounds { get; init; } = 3;
    public int MaxRounds { get; init; } = 6;
    public int StableRounds { get; init; } = 2;
    public int TopK { get; init; } = 100;
    public double TopOverlapThreshold { get; init; } = 0.9;
    public double MaxMedianMovementFraction { get; init; } = 0.02;
    public int WindowBatches { get; init; } = 5;
    public int PairingAttempts { get; init; } = 8;
    public double MainSubjectPenalty { get; init; } = 0.35;
    public double SceneTypePenalty { get; init; } = 0.15;
    public double VisualCharacterPenalty { get; init; } = 0.10;
    public double ConditionsPenalty { get; init; } = 0.05;
    public double MaxPromotionFraction { get; init; } = 0.25;

    public void Validate()
    {
        var weights = new[] { MainSubjectPenalty, SceneTypePenalty, VisualCharacterPenalty, ConditionsPenalty };
        if (BatchSize is < 3 or > 40 || ImageMaxDimension is < 64 or > 1024 || MaxOutputTokens is < 128 or > 4096 ||
            MaxRequestBytes is < 100000 or > 20000000 || MinRounds < 1 || MaxRounds < MinRounds || MaxRounds > 20 ||
            StableRounds < 1 || StableRounds > MaxRounds || TopK < 1 || WindowBatches is < 2 or > 20 || PairingAttempts is < 1 or > 32 ||
            !double.IsFinite(TopOverlapThreshold) || TopOverlapThreshold is <= 0 or > 1 ||
            !double.IsFinite(MaxMedianMovementFraction) || MaxMedianMovementFraction is < 0 or > 1 ||
            !double.IsFinite(MaxPromotionFraction) || MaxPromotionFraction is < 0 or > 1 ||
            weights.Any(value => !double.IsFinite(value) || value < 0 || value > 1) || weights.Sum() > 1)
            throw new InvalidOperationException("Check globalRanking comparison, round/stability, pairing and diversity settings.");
    }
}
