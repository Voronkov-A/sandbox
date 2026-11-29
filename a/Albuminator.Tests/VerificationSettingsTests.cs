using System.Text;
using Albuminator.Configuration;

namespace Albuminator.Tests;

public sealed class VerificationSettingsTests
{
    [Fact]
    public void DefaultsBoundImagesAndWarnAboutSpending()
    {
        var verification = new DuplicateVerificationSettings();
        verification.Validate();
        Assert.Equal(40, verification.BatchSize);
        Assert.Equal(512, verification.ImageMaxDimension);
        Assert.Equal(200, verification.MaxRequests);
        Assert.Equal(8000, verification.MaxImageInputs);
        Assert.Equal(0.8, verification.ReductionThreshold);
        var spending = new AiSpendingSettings();
        spending.Validate("gpt-6-luna");
        Assert.Equal(3m, spending.FirstWarningUsd);
        Assert.Equal(1m, spending.WarningStepUsd);
        Assert.Equal(5, new ProcessSettings().MaxInvalidResponseRetries);
    }

    [Fact]
    public void AllLimitsAndOutputCapsCanBeReadFromSyntheticSettings()
    {
        using var input = new MemoryStream("""
            {"openAi":{"model":"mock-model","maxOutputTokens":1024},
             "duplicateDiscovery":{"maxOutputTokens":12000},
             "duplicateVerification":{"batchSize":20,"imageMaxDimension":256,"minMergeIterations":1,
               "maxMergeIterations":3,"maxRepairIterations":1,"reductionThreshold":0.7,"maxRequests":50,
               "maxImageInputs":1500,"maxOutputTokens":4096,"maxRequestBytes":2000000},
             "aiSpending":{"firstWarningUsd":0.75,"warningStepUsd":0.5,"pricingModel":"mock-model","inputUsdPerMillionTokens":1,
               "outputUsdPerMillionTokens":2},"processing":{"maxBatchRequests":75,"maxInvalidResponseRetries":3}}
            """u8.ToArray());
        var settings = AppSettings.Read(input);
        settings.DuplicateVerification.Validate();
        settings.AiSpending.Validate(settings.OpenAi.Model);
        var options = settings.DuplicateVerification;
        Assert.Equal(20, options.BatchSize);
        Assert.Equal(256, options.ImageMaxDimension);
        Assert.Equal(1, options.MinMergeIterations);
        Assert.Equal(3, options.MaxMergeIterations);
        Assert.Equal(1, options.MaxRepairIterations);
        Assert.Equal(0.7, options.ReductionThreshold);
        Assert.Equal(50, options.MaxRequests);
        Assert.Equal(1500, options.MaxImageInputs);
        Assert.Equal(4096, options.MaxOutputTokens);
        Assert.Equal(2000000, options.MaxRequestBytes);
        Assert.Equal(1024, settings.OpenAi.MaxOutputTokens);
        Assert.Equal(12000, settings.DuplicateDiscovery.MaxOutputTokens);
        Assert.Equal(0.75m, settings.AiSpending.FirstWarningUsd);
        Assert.Equal(0.5m, settings.AiSpending.WarningStepUsd);
        Assert.Equal(2m, settings.AiSpending.OutputUsdPerMillionTokens);
        Assert.Equal(75, settings.Processing.MaxBatchRequests);
        Assert.Equal(3, settings.Processing.MaxInvalidResponseRetries);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(21)]
    public void InvalidRetryAllowanceIsRejected(int retries) =>
        Assert.Throws<InvalidOperationException>(() => new ProcessSettings { MaxInvalidResponseRetries = retries }.Validate());

    [Theory]
    [InlineData("{\"batchSize\":1}")]
    [InlineData("{\"imageMaxDimension\":4096}")]
    [InlineData("{\"minMergeIterations\":4,\"maxMergeIterations\":3}")]
    [InlineData("{\"maxRepairIterations\":0}")]
    [InlineData("{\"reductionThreshold\":1.1}")]
    [InlineData("{\"maxRequests\":0}")]
    [InlineData("{\"maxImageInputs\":0}")]
    [InlineData("{\"maxOutputTokens\":0}")]
    [InlineData("{\"maxRequestBytes\":0}")]
    public void InvalidVerificationSettingsCannotReachAi(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("{\"duplicateVerification\":" + json + "}"));
        var settings = AppSettings.Read(input).DuplicateVerification;
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }

    [Theory]
    [InlineData("{\"firstWarningUsd\":0}")]
    [InlineData("{\"inputUsdPerMillionTokens\":0}")]
    [InlineData("{\"outputUsdPerMillionTokens\":-1}")]
    [InlineData("{\"pricingModel\":\"other-model\"}")]
    [InlineData("{\"warningStepUsd\":0}")]
    public void InvalidPricingOrBudgetCannotReachAi(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("{\"aiSpending\":" + json + "}"));
        var settings = AppSettings.Read(input).AiSpending;
        Assert.Throws<InvalidOperationException>(() => settings.Validate("gpt-6-luna"));
    }
}
