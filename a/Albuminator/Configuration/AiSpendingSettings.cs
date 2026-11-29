namespace Albuminator.Configuration;

public sealed class AiSpendingSettings
{
    public string PricingModel { get; init; } = "gpt-6-luna";
    public decimal InputUsdPerMillionTokens { get; init; } = 0.05m;
    public decimal CachedInputUsdPerMillionTokens { get; init; } = 0.005m;
    public decimal CacheWriteUsdPerMillionTokens { get; init; } = 0.0625m;
    public decimal OutputUsdPerMillionTokens { get; init; } = 0.25m;
    public decimal FirstWarningUsd { get; init; } = 3m;
    public decimal WarningStepUsd { get; init; } = 1m;
    public int LongContextThresholdTokens { get; init; } = 272_000;
    public decimal LongContextInputMultiplier { get; init; } = 2m;
    public decimal LongContextOutputMultiplier { get; init; } = 1.5m;
    public decimal BillingMultiplier { get; init; } = 1m;

    public void Validate(string model)
    {
        if (PricingModel != model || InputUsdPerMillionTokens <= 0 || CachedInputUsdPerMillionTokens < 0 ||
            CacheWriteUsdPerMillionTokens <= 0 || OutputUsdPerMillionTokens <= 0 || FirstWarningUsd <= 0 ||
            WarningStepUsd <= 0 || LongContextThresholdTokens < 1 || LongContextInputMultiplier < 1 ||
            LongContextOutputMultiplier < 1 || BillingMultiplier <= 0)
            throw new InvalidOperationException("Check aiSpending: prices must match openAi.model, warning thresholds must be positive, and billing multipliers must be valid.");
    }
}
