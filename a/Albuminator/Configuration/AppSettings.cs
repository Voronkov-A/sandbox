using System.Text.Json;

namespace Albuminator.Configuration;

public sealed class AppSettings
{
    public OpenAiSettings OpenAi { get; init; } = new();
    public DuplicateDiscoverySettings DuplicateDiscovery { get; init; } = new();
    public DuplicateVerificationSettings DuplicateVerification { get; init; } = new();
    public BestPictureSelectionSettings BestPictureSelection { get; init; } = new();
    public CategoryNormalizationSettings CategoryNormalization { get; init; } = new();
    public GlobalRankingSettings GlobalRanking { get; init; } = new();
    public AiSpendingSettings AiSpending { get; init; } = new();
    public ProcessSettings Processing { get; init; } = new();

    public static AppSettings Load()
    {
        // Desktop can edit the deployed file; mobile hosts use the bundled resource.
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        using var source = File.Exists(path) ? File.OpenRead(path) :
            typeof(AppSettings).Assembly.GetManifestResourceStream("Albuminator.appsettings.json")
            ?? throw new InvalidOperationException("Application settings could not be loaded.");
        return Read(source);
    }

    public static AppSettings Read(Stream source)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(source, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Application settings are empty.");
            if (settings.OpenAi is null) throw new InvalidDataException("Application settings must contain an openAi section.");
            if (settings.DuplicateDiscovery is null) throw new InvalidDataException("Application settings must contain valid duplicateDiscovery settings.");
            if (settings.DuplicateVerification is null)
                throw new InvalidDataException("Application settings must contain valid duplicateVerification settings.");
            if (settings.BestPictureSelection is null)
                throw new InvalidDataException("Application settings must contain valid bestPictureSelection settings.");
            if (settings.CategoryNormalization is null || settings.GlobalRanking is null)
                throw new InvalidDataException("Application settings must contain valid categoryNormalization and globalRanking settings.");
            if (settings.AiSpending is null || settings.Processing is null)
                throw new InvalidDataException("Application settings must contain valid aiSpending and processing settings.");
            return settings;
        }
        catch (JsonException) { throw new InvalidDataException("Application settings contain invalid JSON."); }
    }
}

public sealed class DuplicateDiscoverySettings
{
    public int BatchSize { get; init; } = 200;
    public double ReductionThreshold { get; init; } = 0.8;
    public int MinIterations { get; init; } = 3;
    public int MaxIterations { get; init; } = 10;
    public int LowProgressIterations { get; init; } = 2;
    public int MaxRequestBytes { get; init; } = 256_000;
    public int MaxOutputTokens { get; init; } = 16_384;

    public void Validate()
    {
        if (BatchSize is < 2 or > 1000)
            throw new InvalidOperationException("Set duplicateDiscovery.batchSize between 2 and 1000.");
        if (!double.IsFinite(ReductionThreshold) || ReductionThreshold is <= 0 or > 1)
            throw new InvalidOperationException("Set duplicateDiscovery.reductionThreshold greater than 0 and at most 1.");
        if (MinIterations < 1 || MaxIterations < MinIterations || MaxIterations > 100)
            throw new InvalidOperationException("Set duplicateDiscovery iterations so 1 <= minIterations <= maxIterations <= 100.");
        if (LowProgressIterations < 1 || LowProgressIterations > MaxIterations)
            throw new InvalidOperationException("Set duplicateDiscovery.lowProgressIterations between 1 and maxIterations.");
        if (MaxRequestBytes is < 32_000 or > 512_000)
            throw new InvalidOperationException("Set duplicateDiscovery.maxRequestBytes between 32000 and 512000.");
        if (MaxOutputTokens is < 1024 or > 128_000)
            throw new InvalidOperationException("Set duplicateDiscovery.maxOutputTokens between 1024 and 128000.");
    }
}

public sealed class OpenAiSettings
{
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "gpt-6-luna";
    public int ImageMaxDimension { get; init; } = 768;
    public int MaxOutputTokens { get; init; } = 1536;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ApiKey) || ApiKey.Trim() == "<SECRET>")
            throw new InvalidOperationException("Set openAi.apiKey in appsettings.json before analyzing pictures.");
        if (string.IsNullOrWhiteSpace(Model))
            throw new InvalidOperationException("Set openAi.model in appsettings.json.");
        if (ImageMaxDimension is < 64 or > 4096)
            throw new InvalidOperationException("openAi.imageMaxDimension must be between 64 and 4096 pixels.");
        if (MaxOutputTokens is < 512 or > 16_384)
            throw new InvalidOperationException("openAi.maxOutputTokens must be between 512 and 16384.");
    }
}
