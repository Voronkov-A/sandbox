using System.Text;
using Albuminator.Configuration;

namespace Albuminator.Tests;

public sealed class DuplicateDiscoverySettingsTests
{
    [Fact]
    public void ReadsEveryDiscoverySettingFromSyntheticConfiguration()
    {
        using var input = new MemoryStream("""
            {
              "openAi": { "apiKey": "mock-key", "model": "mock-model" },
              "duplicateDiscovery": {
                "batchSize": 75, "reductionThreshold": 0.65, "minIterations": 2,
                "maxIterations": 6, "lowProgressIterations": 3, "maxRequestBytes": 64000
              }
            }
            """u8.ToArray());
        var settings = AppSettings.Read(input).DuplicateDiscovery;
        settings.Validate();
        Assert.Equal(75, settings.BatchSize);
        Assert.Equal(0.65, settings.ReductionThreshold);
        Assert.Equal(2, settings.MinIterations);
        Assert.Equal(6, settings.MaxIterations);
        Assert.Equal(3, settings.LowProgressIterations);
        Assert.Equal(64000, settings.MaxRequestBytes);
    }

    [Fact]
    public void MissingSectionUsesTheAgreedDefaults()
    {
        using var input = new MemoryStream("{}"u8.ToArray());
        var settings = AppSettings.Read(input).DuplicateDiscovery;
        settings.Validate();
        Assert.Equal(200, settings.BatchSize);
        Assert.Equal(0.8, settings.ReductionThreshold);
        Assert.Equal(3, settings.MinIterations);
        Assert.Equal(10, settings.MaxIterations);
        Assert.Equal(2, settings.LowProgressIterations);
    }

    [Theory]
    [InlineData("{\"batchSize\":1}")]
    [InlineData("{\"batchSize\":1001}")]
    [InlineData("{\"reductionThreshold\":0}")]
    [InlineData("{\"reductionThreshold\":1.1}")]
    [InlineData("{\"minIterations\":0}")]
    [InlineData("{\"minIterations\":5,\"maxIterations\":4}")]
    [InlineData("{\"maxIterations\":101}")]
    [InlineData("{\"lowProgressIterations\":0}")]
    [InlineData("{\"lowProgressIterations\":11}")]
    [InlineData("{\"maxRequestBytes\":1000}")]
    [InlineData("{\"maxRequestBytes\":1000000}")]
    public void InvalidSettingsFailWithoutExposingCredentials(string discoveryJson)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"openAi\":{\"apiKey\":\"mock-key-never-expose\"},\"duplicateDiscovery\":" + discoveryJson + "}"));
        var settings = AppSettings.Read(input).DuplicateDiscovery;
        var error = Assert.Throws<InvalidOperationException>(settings.Validate);
        Assert.Contains("duplicateDiscovery", error.Message);
        Assert.DoesNotContain("mock-key-never-expose", error.ToString());
    }

    [Fact]
    public void NullSettingsAndNonFiniteThresholdAreRejected()
    {
        using var input = new MemoryStream("{\"duplicateDiscovery\":null}"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => AppSettings.Read(input));
        Assert.Throws<InvalidOperationException>(() => new DuplicateDiscoverySettings { ReductionThreshold = double.NaN }.Validate());
    }
}
