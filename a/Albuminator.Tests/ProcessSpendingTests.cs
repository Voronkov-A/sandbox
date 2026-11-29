using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Services.Processes;

namespace Albuminator.Tests;

public sealed class ProcessSpendingTests
{
    [Fact]
    public async Task SpendingWarningsAtThreeFourAndFiveAllowContinuingWithoutAHardCap()
    {
        using var directory = new TestDirectory();
        var interaction = new RecordingInteraction();
        await using var context = await ProcessTestSupport.ContextAsync(directory, interaction);
        var tracker = new ProjectSpending(context, Rates());
        await tracker.RestoreAsync(default);
        using var body = JsonDocument.Parse("{\"model\":\"mock-model\",\"input\":\"mock\",\"max_output_tokens\":10}");
        await tracker.PrepareAsync("request", body.RootElement, default);
        await tracker.RecordAsync(Result("request", 5000, 0), default);
        Assert.Equal(5m, tracker.Summary.EstimatedSpentUsd);
        Assert.Equal(3, interaction.Prompts.Count);
        Assert.All(interaction.Prompts, prompt => Assert.Equal(ProcessPromptKind.Spending, prompt.Kind));
        Assert.Contains("$3.00", interaction.Prompts[0].Title);
        Assert.Contains("$4.00", interaction.Prompts[1].Title);
        Assert.Contains("$5.00", interaction.Prompts[2].Title);
        Assert.Equal(5m, context.Project.ApprovedThroughUsd);
        Assert.Equal(ProcessStopIntent.None, context.Control.Intent);
    }

    [Fact]
    public async Task ReplayingReceiptsOrRestartingCannotDoubleCountProjectSpendingOrWarnings()
    {
        using var directory = new TestDirectory();
        var interaction = new RecordingInteraction();
        string album;
        await using (var context = await ProcessTestSupport.ContextAsync(directory, interaction, baseline: 2m))
        {
            album = context.AlbumDirectory;
            var tracker = new ProjectSpending(context, Rates());
            await tracker.RestoreAsync(default);
            using var body = JsonDocument.Parse("{\"model\":\"mock-model\",\"input\":\"mock\",\"max_output_tokens\":10}");
            await tracker.PrepareAsync("request", body.RootElement, default);
            await tracker.RecordAsync(Result("request", 1000, 0), default);
            await tracker.RecordAsync(Result("request", 1000, 0), default);
            Assert.Equal(3m, tracker.Summary.ProjectTotalUsd);
        }
        var before = interaction.Prompts.Count;
        await using var resumed = await AlbumProcessContext.OpenAsync(album, new ProcessExecution { Interaction = interaction }, null, default);
        var restored = new ProjectSpending(resumed, Rates());
        await restored.RestoreAsync(default);
        Assert.Equal(1m, restored.Summary.EstimatedSpentUsd);
        Assert.Equal(3m, restored.Summary.ProjectTotalUsd);
        Assert.Equal(before, interaction.Prompts.Count);
    }

    [Fact]
    public async Task SeparatePaidAttemptsAreCountedAndUnknownUsageStaysExplicitlyPending()
    {
        using var directory = new TestDirectory();
        await using var context = await ProcessTestSupport.ContextAsync(directory);
        var tracker = new ProjectSpending(context, Rates());
        await tracker.RestoreAsync(default);
        using var body = JsonDocument.Parse("{\"model\":\"mock-model\",\"input\":\"mock\",\"max_output_tokens\":10}");
        await tracker.PrepareAsync("request", body.RootElement, default, "first");
        await tracker.RecordAsync(Result("request", 100, 0), default, "first");
        await tracker.PrepareAsync("request", body.RootElement, default, "retry");
        await tracker.RecordAsync(Result("request", 200, 0), default, "retry");
        await tracker.PrepareAsync("unknown", body.RootElement, default);
        await tracker.RecordAsync("{\"custom_id\":\"unknown\",\"response\":{\"body\":{}}}", default);
        Assert.Equal(0.3m, tracker.Summary.EstimatedSpentUsd);
        Assert.True(tracker.Summary.PendingEstimateUsd > 0);
    }

    [Fact]
    public async Task DecliningTheWarningPausesAndPreservesItsReceipt()
    {
        using var directory = new TestDirectory();
        var interaction = new RecordingInteraction(ProcessDecision.Pause);
        await using var context = await ProcessTestSupport.ContextAsync(directory, interaction);
        var tracker = new ProjectSpending(context, Rates());
        using var body = JsonDocument.Parse("{\"model\":\"mock-model\",\"input\":\"mock\",\"max_output_tokens\":4000}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tracker.PrepareAsync("request", body.RootElement, default));
        Assert.Equal(ProcessStopIntent.Pause, context.Control.Intent);
        Assert.Single(Directory.GetFiles(context.Store.PathFor("spending"), "*.json"));
        Assert.Equal(0, tracker.Summary.EstimatedSpentUsd);
    }

    [Fact]
    public async Task CheckpointReplacementAndFallbackKeepTheLastValidStateAndRejectPathTraversal()
    {
        using var directory = new TestDirectory();
        var store = new CheckpointStore(directory.Path);
        await store.WriteAsync("state.json", new { value = 1 });
        await store.WriteAsync("state.json", new { value = 2 });
        await File.WriteAllTextAsync(store.PathFor("state.json"), "{");
        var recovered = await store.ReadAsync<JsonElement>("state.json");
        Assert.Equal(1, recovered.GetProperty("value").GetInt32());
        File.Delete(store.PathFor("state.json"));
        Assert.Equal(1, (await store.ReadAsync<JsonElement>("state.json")).GetProperty("value").GetInt32());
        Assert.Throws<InvalidDataException>(() => store.PathFor("../outside.json"));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    private static AiSpendingSettings Rates() => new()
    { PricingModel = "mock-model", InputUsdPerMillionTokens = 1000, OutputUsdPerMillionTokens = 1000 };
    private static string Result(string id, int input, int output) => JsonSerializer.Serialize(new
    { custom_id = id, response = new { body = new { usage = new { input_tokens = input, output_tokens = output } } } });
}
