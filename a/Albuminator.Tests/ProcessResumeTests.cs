using System.Text.Json;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;

namespace Albuminator.Tests;

public sealed class ProcessResumeTests
{
    [Fact]
    public async Task RestartDuringImageVerificationReplaysTheSameRepresentativeRequests()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var settings = new Albuminator.Configuration.AppSettings
        {
            OpenAi = OpenAiPhotoAnalyzerTests.Settings(256),
            AiSpending = new Albuminator.Configuration.AiSpendingSettings { PricingModel = "mock-model", FirstWarningUsd = 100 },
            Processing = new Albuminator.Configuration.ProcessSettings { MaxBatchRequests = 100, MaxBatchBytes = 2_000_000, PollIntervalSeconds = 0 }
        };
        var reachedMerge = false;
        var paused = false;
        using var control = new ProcessControl();
        var provider = new FakeBatchClient
        {
            RawResult = request =>
            {
                var format = request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
                string text;
                if (format == "duplicate_candidates")
                {
                    using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
                    var ids = input.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).ToArray();
                    text = JsonSerializer.Serialize(new { groups = new[] { new { itemIds = ids, representativeId = ids[0], description = "Shared scene." } } });
                }
                else
                {
                    text = ProcessTestSupport.ResponseText(request);
                    if (format == "image_partition")
                    {
                        using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
                        reachedMerge |= input.RootElement.GetProperty("candidateIds").GetArrayLength() is > 2 and < 40;
                    }
                }
                return FakeBatchClient.Result(request.GetProperty("custom_id").GetString()!, outputText: text, inputTokens: 1000, outputTokens: 100);
            }
        };
        var creator = new AlbumCreator(settings, provider);
        var stopped = await Record.ExceptionAsync(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            Enumerable.Range(0, 82).Select(_ => new Picture(source)).ToArray(), null, default,
            new ProcessExecution { Control = control, Interaction = new RecordingInteraction(), Progress = new InlineProgress<OperationProgress>(_ =>
                { if (reachedMerge && !paused) { paused = true; control.Pause(); } }) }));
        Assert.True(stopped is ProcessPausedException, "Expected pause. Image request sizes: " + string.Join(",", provider.Uploads.SelectMany(upload => upload)
            .Where(request => request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString() == "image_partition")
            .Select(request => ImageInputCount(request))));
        var album = Path.Combine(directory.Path, "Trip");
        await new AlbumCreator(settings, provider).ResumeAsync(album, null, default, new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(album);
        var requests = provider.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(82, requests.Count(IsPhoto));
        Assert.Equal(93, requests.Length); // 82 analyses + one text group + seven verification requests + three selection comparisons.
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "manifest.json")));
        var verification = manifest.RootElement.GetProperty("duplicateVerification");
        Assert.Equal("complete", verification.GetProperty("status").GetString());
        Assert.Equal(1, verification.GetProperty("groups").GetArrayLength());
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "project.json")));
        Assert.Equal(0.006975m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
    }

    [Fact]
    public async Task PauseAndRestartReusePendingJobsAndSavedResponsesWithoutResubmittingPaidWork()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var provider = Provider();
        var control = new ProcessControl();
        var paused = false;
        var execution = new ProcessExecution
        {
            Control = control, Interaction = new RecordingInteraction(),
            Progress = new InlineProgress<OperationProgress>(progress =>
            {
                if (!paused && progress.Message.StartsWith("Photo analysis: 1", StringComparison.Ordinal))
                { paused = true; control.Pause(); }
            })
        };
        var creator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        var error = await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source)], null, default, execution));
        var album = error.AlbumDirectory;
        Assert.Single(Directory.GetFiles(Path.Combine(album, "process", "analyses"), "picture-*.json"));
        Assert.Empty(provider.Canceled);
        Assert.Empty(provider.Deleted);
        var saved = await creator.InspectAsync(album);
        Assert.Equal("paused", saved.Status);
        Assert.DoesNotContain("mock-api-key", await File.ReadAllTextAsync(Path.Combine(album, "process", "operation.json")));

        var restartedCreator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        await restartedCreator.ResumeAsync(album, null, default, new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(album);
        Assert.Equal(2, provider.Uploads.SelectMany(upload => upload).Count(IsPhoto));
        Assert.Equal(0, provider.TokenCountCalls); // Normal runs use response usage, not another image upload for counting.
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "project.json")));
        Assert.Equal(0.00045m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
        Assert.Equal(0m, project.RootElement.GetProperty("pendingCostUsd").GetDecimal());
        Assert.Empty(provider.Canceled);
    }

    [Fact]
    public async Task InterruptedSubmissionIsFoundByItsInputFileRatherThanCreatingAnotherBatch()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var interrupted = false;
        var provider = new FakeBatchClient
        {
            OutputText = ProcessTestSupport.ResponseText, ReportedInputTokens = 1000, ReportedOutputTokens = 100,
            AfterCreate = _ => { if (!interrupted) { interrupted = true; throw new HttpRequestException("Mock lost submission response."); } }
        };
        var creator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        await Assert.ThrowsAsync<HttpRequestException>(() => creator.CreateAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source)], null, default));
        var album = Path.Combine(directory.Path, "Trip");
        AlbumAssertions.Interrupted(album);
        Assert.Empty(provider.Canceled);
        await new AlbumCreator(ProcessTestSupport.Settings(), provider).ResumeAsync(album, null, default,
            new ProcessExecution { Interaction = new RecordingInteraction() });
        Assert.Equal(2, provider.Uploads.SelectMany(upload => upload).Count(IsPhoto));
        Assert.Equal(5, provider.Events.Count(value => value == "create")); // One photo job, three discovery jobs and one ranking job.
        AlbumAssertions.Completed(album);
    }

    [Fact]
    public async Task CreditExhaustionCanPauseThenRetryOnlyTheFailedRequestsAfterTopUp()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var quota = true;
        string? rejectedId = null;
        var provider = new FakeBatchClient
        {
            RawResult = request => quota && (request.GetProperty("custom_id").GetString() == (rejectedId ??= request.GetProperty("custom_id").GetString()))
                ? QuotaResult(rejectedId!) : FakeBatchClient.Result(request.GetProperty("custom_id").GetString()!,
                    outputText: ProcessTestSupport.ResponseText(request), inputTokens: 1000, outputTokens: 100)
        };
        var firstInteraction = new RecordingInteraction(ProcessDecision.Pause);
        var creator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source)], null, default, new ProcessExecution { Interaction = firstInteraction }));
        Assert.Equal(ProcessPromptKind.Credits, Assert.Single(firstInteraction.Prompts).Kind);
        var album = Path.Combine(directory.Path, "Trip");
        Assert.Single(Directory.GetFiles(Path.Combine(album, "process", "analyses"), "picture-*.json"));
        quota = false;
        var secondInteraction = new RecordingInteraction();
        await new AlbumCreator(ProcessTestSupport.Settings(), provider).ResumeAsync(album, null, default,
            new ProcessExecution { Interaction = secondInteraction });
        Assert.Contains(secondInteraction.Prompts, prompt => prompt.Kind == ProcessPromptKind.Credits);
        Assert.Equal(3, provider.Uploads.SelectMany(upload => upload).Count(IsPhoto)); // Two originals, only one retried.
        Assert.Equal(rejectedId, Assert.Single(provider.Uploads[1]).GetProperty("custom_id").GetString());
        AlbumAssertions.Completed(album);
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "project.json")));
        Assert.Equal(0.00045m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
    }

    [Fact]
    public async Task CreditErrorAtSubmissionRetriesAfterTheUserContinues()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var first = true;
        var provider = new FakeBatchClient
        {
            OutputText = ProcessTestSupport.ResponseText,
            CreateError = _ => { if (!first) return null; first = false; return new AiCreditsException(); }
        };
        var interaction = new RecordingInteraction();
        var result = await new AlbumCreator(ProcessTestSupport.Settings(), provider).CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source)], null, default, new ProcessExecution { Interaction = interaction });
        Assert.Equal(ProcessPromptKind.Credits, Assert.Single(interaction.Prompts).Kind);
        Assert.Single(provider.Uploads);
        AlbumAssertions.Completed(result.Path);
    }

    [Fact]
    public async Task InvalidModelOutputStopsAfterFiveRetriesAndRestartResetsTheInMemoryAllowance()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var failuresRemaining = int.MaxValue;
        string? rejectedId = null;
        var provider = new FakeBatchClient
        {
            RawResult = request => FakeBatchClient.Result(request.GetProperty("custom_id").GetString()!,
                outputText: request.GetProperty("custom_id").GetString() == (rejectedId ??= request.GetProperty("custom_id").GetString()) && failuresRemaining-- > 0
                    ? "{\"title\":\" \",\"description\":\"Scene\",\"interestingDetails\":\"\",\"photographyAnalysis\":\"Quality\",\"relativeRotation\":0}"
                    : ProcessTestSupport.ResponseText(request), inputTokens: 1000, outputTokens: 100)
        };
        var creator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() => creator.CreateAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source)], null, default));
        Assert.Contains("after 5 retries", error.Message);
        Assert.Equal(7, provider.Uploads.SelectMany(upload => upload).Count(IsPhoto)); // Six invalid + one valid.
        var album = Path.Combine(directory.Path, "Trip");
        AlbumAssertions.Interrupted(album);
        failuresRemaining = 5; // A fresh run can use all five retries again, then succeed.
        await new AlbumCreator(ProcessTestSupport.Settings(), provider).ResumeAsync(album, null, default,
            new ProcessExecution { Interaction = new RecordingInteraction() });
        Assert.Equal(13, provider.Uploads.SelectMany(upload => upload).Count(IsPhoto));
        AlbumAssertions.Completed(album);
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "project.json")));
        Assert.Equal(0.001275m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
    }

    [Theory]
    [InlineData("photo_analysis", "schema")]
    [InlineData("photo_analysis", "envelope")]
    [InlineData("photo_analysis", "incomplete")]
    [InlineData("duplicate_candidates", "schema")]
    [InlineData("image_partition", "schema")]
    [InlineData("member_validation", "schema")]
    public async Task InvalidResponsesRetrySilentlyAndOnlyRepeatTheRejectedRequest(string targetFormat, string invalidKind)
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var rejectedId = "";
        var remainingFailures = 2;
        var provider = new FakeBatchClient
        {
            RawResult = request =>
            {
                var id = request.GetProperty("custom_id").GetString()!;
                var format = request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
                if (format == targetFormat && (rejectedId.Length == 0 || rejectedId == id) && remainingFailures-- > 0)
                {
                    rejectedId = id;
                    return invalidKind switch
                    {
                        "envelope" => "{invalid private JSON",
                        "incomplete" => FakeBatchClient.Result(id, mode: "incomplete", inputTokens: 1000, outputTokens: 100),
                        _ => FakeBatchClient.Result(id, outputText: "{}", inputTokens: 1000, outputTokens: 100)
                    };
                }
                string text;
                if (format == "duplicate_candidates")
                {
                    using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
                    var ids = input.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).ToArray();
                    text = JsonSerializer.Serialize(new { groups = new[] { new { itemIds = ids, representativeId = ids[0], description = "Shared scene." } } });
                }
                else text = ProcessTestSupport.ResponseText(request);
                return FakeBatchClient.Result(id, outputText: text, inputTokens: 1000, outputTokens: 100);
            }
        };
        var interaction = new RecordingInteraction();
        var result = await new AlbumCreator(ProcessTestSupport.Settings(), provider).CreateWithResultAsync(directory.Path, "Trip",
            Enumerable.Range(0, 42).Select(_ => new Picture(source)).ToArray(), null, default,
            new ProcessExecution { Interaction = interaction });
        AlbumAssertions.Completed(result.Path);
        Assert.Empty(interaction.Prompts);
        var counts = provider.Uploads.SelectMany(upload => upload).GroupBy(request => request.GetProperty("custom_id").GetString()!).ToArray();
        Assert.NotEmpty(rejectedId);
        Assert.Equal(3, counts.Single(group => group.Key == rejectedId).Count());
        Assert.All(counts.Where(group => group.Key != rejectedId), group => Assert.Single(group));
    }

    [Fact]
    public async Task CancelingASavedProviderJobAttemptsRemoteCancellationBeforeRemovingOnlyTheAlbum()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        using var control = new ProcessControl();
        var provider = new FakeBatchClient { OutputText = ProcessTestSupport.ResponseText, OnPoll = control.Pause };
        var creator = new AlbumCreator(ProcessTestSupport.Settings(), provider);
        await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source)], null, default, new ProcessExecution { Control = control, Interaction = new RecordingInteraction() }));
        Assert.Empty(provider.Canceled);
        await creator.CancelSavedAsync(Path.Combine(directory.Path, "Trip"));
        Assert.Equal(["batch-0"], provider.Canceled);
        Assert.Contains("input-0", provider.Deleted);
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "Trip")));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task ResumeSkipsFinishedAnalysisIgnoresOriginalsAndRejectsChangedAlbumCopies()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage();
        var analyzer = new FakePhotoAnalyzer();
        var finder = new FakeDuplicateCandidateFinder(beforeYield: (_, _, _) => throw new IOException("Mock interruption."));
        var creator = new AlbumCreator(analyzer, finder, new FakeDuplicateGroupVerifier());
        await Assert.ThrowsAsync<IOException>(() => creator.CreateAsync(directory.Path, "Trip", [new Picture(source), new Picture(source)], null, default));
        var album = Path.Combine(directory.Path, "Trip");
        var checkpoint = await creator.InspectAsync(album);
        Assert.True(checkpoint.ImagesCopied);
        var copy = checkpoint.Sources[0].Path;
        var original = File.ReadAllBytes(copy);
        await File.WriteAllTextAsync(source, "changed");
        await File.WriteAllTextAsync(copy, "changed copy");
        await Assert.ThrowsAsync<IOException>(() => creator.ResumeAsync(album, null, default));
        Assert.True(Directory.Exists(Path.Combine(album, "process")));
        File.Delete(source);
        await File.WriteAllBytesAsync(copy, original);
        File.SetLastWriteTimeUtc(copy, checkpoint.Sources[0].LastWriteUtc!.Value);
        var neverAnalyze = new FakePhotoAnalyzer((_, _, _) => throw new InvalidOperationException("Completed analysis must not rerun."));
        await new AlbumCreator(neverAnalyze, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).ResumeAsync(album, null, default);
        AlbumAssertions.Completed(album);
    }

    [Fact]
    public async Task SavedCancellationDeletesOnlyTheOwnedProjectAndKeepsSourcesAndUnrelatedFolders()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage();
        var unrelated = Path.Combine(directory.Path, "Unrelated");
        Directory.CreateDirectory(unrelated);
        await File.WriteAllTextAsync(Path.Combine(unrelated, "keep.txt"), "keep");
        var creator = new AlbumCreator(new FakePhotoAnalyzer((_, _, _) => throw new IOException("Mock interrupted.")),
            new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier());
        await Assert.ThrowsAsync<IOException>(() => creator.CreateAsync(directory.Path, "Trip", [new Picture(source)], null, default));
        await Assert.ThrowsAnyAsync<Exception>(() => creator.CancelSavedAsync(unrelated));
        Assert.True(File.Exists(Path.Combine(unrelated, "keep.txt")));
        await creator.CancelSavedAsync(Path.Combine(directory.Path, "Trip"));
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "Trip")));
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(Path.Combine(unrelated, "keep.txt")));
    }

    private static FakeBatchClient Provider() => new()
    { OutputText = ProcessTestSupport.ResponseText, ReportedInputTokens = 1000, ReportedOutputTokens = 100 };
    private static bool IsPhoto(JsonElement request) => request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString() == "photo_analysis";
    private static string QuotaResult(string id) => JsonSerializer.Serialize(new
    { custom_id = id, response = new { status_code = 429, body = new { error = new { code = "insufficient_quota" } } }, error = (object?)null });
    private static int ImageInputCount(JsonElement request) => request.GetProperty("body").GetProperty("input")[0].GetProperty("content")
        .EnumerateArray().Count(part => part.GetProperty("type").GetString() == "input_image");
}
