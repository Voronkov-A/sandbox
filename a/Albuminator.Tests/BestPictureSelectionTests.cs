using System.Globalization;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class BestPictureSelectionTests
{
    [Fact]
    public async Task ThreeThousandPicturesUseOnePassWithAWinnerCarriedIntoEachNextComparison()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var pictures = Enumerable.Range(0, 3000).Select(index => new AnalyzedPicture($"picture-{index}", source,
            "Mock title", $"Scene {index}", "", $"Quality {index}", 0)).ToArray();
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, pictures);
        var groups = new DuplicateVerificationResult("complete", [new VerifiedDuplicateGroup(pictures.Select(picture => picture.Id).ToArray(), "picture-0")], [], [], null);
        var idsSeen = new HashSet<string>();
        string? previousWinner = null;
        var fake = new FakeBatchClient { OutputText = request =>
        {
            var labels = Labels(request);
            Assert.InRange(labels.Length, 2, 40);
            if (previousWinner is not null) Assert.Contains(labels, label => label.GetProperty("id").GetString() == previousWinner);
            foreach (var label in labels)
            {
                var id = label.GetProperty("id").GetString()!;
                if (id != previousWinner) Assert.True(idsSeen.Add(id), "A challenger was compared more than once.");
            }
            var winner = labels.MaxBy(Quality);
            previousWinner = winner.GetProperty("id").GetString();
            return JsonSerializer.Serialize(new { bestPictureId = previousWinner });
        } };
        var selector = new OpenAiBestPictureSelector(OpenAiPhotoAnalyzerTests.Settings(), new BestPictureSelectionSettings(), fake, TimeSpan.Zero);
        var result = await selector.SelectAsync(path, groups, directory.Path, null, default);
        Assert.Equal("picture-2999", Assert.Single(result.Groups).BestPictureId);
        Assert.Equal(3000, idsSeen.Count);
        var requests = fake.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(77, requests.Length);
        Assert.Equal(3076, requests.Sum(request => Labels(request).Length));
        await selector.SelectAsync(path, groups, directory.Path, null, default);
        Assert.Equal(77, fake.Uploads.Sum(upload => upload.Count)); // Completed checkpoints cost no further calls.
    }

    [Fact]
    public void ComparisonsSendReportsAndRotationContextWithNormalized512PixelImagesAndASharedQualityChecklist()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        ExifPhotoFixture.AddTo(source, orientation: 6);
        var picture = new AnalyzedPicture("private-picture.jpg", source, "Title", "Detailed scene.", "A curious detail.", "Exposure report.",
            90, 90, false);
        var request = BestPictureSelectionRequest.Create("comparison", "mock-model",
            [new BestPictureInput(picture, source), new BestPictureInput(picture with { Id = "other.jpg" }, source)], new BestPictureSelectionSettings(), default);
        using var document = JsonDocument.Parse(request.Json);
        var body = document.RootElement.GetProperty("body");
        Assert.Equal(128, body.GetProperty("max_output_tokens").GetInt32());
        Assert.Equal("none", body.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.Contains(PhotoQualityChecklist.Criteria, body.GetProperty("instructions").GetString());
        Assert.Contains(PhotoQualityChecklist.Criteria, PhotoAnalysisRequest.Instructions);
        Assert.Contains("portrait or landscape", PhotoQualityChecklist.Criteria);
        Assert.Contains("SLIGHT advantage", BestPictureSelectionRequest.Instructions);
        var labels = Labels(document.RootElement);
        Assert.Equal(picture.Description, labels[0].GetProperty("description").GetString());
        Assert.Equal(picture.InterestingDetails, labels[0].GetProperty("interestingDetails").GetString());
        Assert.Equal(picture.PhotographyAnalysis, labels[0].GetProperty("photographyAnalysis").GetString());
        Assert.Equal(90, labels[0].GetProperty("originalRotation").GetInt32());
        Assert.Equal(90, labels[0].GetProperty("relativeRotation").GetInt32());
        var content = body.GetProperty("input")[0].GetProperty("content");
        using var bitmap = SKBitmap.Decode(Convert.FromBase64String(content[2].GetProperty("image_url").GetString()!.Split(',')[1]));
        Assert.Equal(512, bitmap.Width); Assert.Equal(256, bitmap.Height); // EXIF 90 + relative 90.
        using var pixels = new MemoryStream(Convert.FromBase64String(content[2].GetProperty("image_url").GetString()!.Split(',')[1]));
        Assert.Equal(0, PhotoMetadataReader.Read(pixels).OriginalRotation);
        Assert.DoesNotContain(source, document.RootElement.GetRawText());
        Assert.Equal("picture-a", BestPictureSelectionRequest.ParseResult("{\"bestPictureId\":\"picture-a\"}", new HashSet<string> { "picture-a" }));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"bestPictureId\":\"unknown\"}")]
    [InlineData("{\"bestPictureId\":null}")]
    [InlineData("{\"bestPictureId\":5}")]
    [InlineData("{\"bestPictureId\":\"picture-a\",\"reason\":\"Because…\"}")]
    [InlineData("{\"bestPictureId\":\"picture-a\",\"bestPictureId\":\"picture-a\"}")]
    [InlineData("private malformed output")]
    public void UnknownIdsExtraFieldsAndMalformedResultsAreRejectedWithoutExposingProviderText(string text)
    {
        var error = Assert.Throws<PhotoAnalysisException>(() => BestPictureSelectionRequest.ParseResult(text, new HashSet<string> { "picture-a" }));
        Assert.DoesNotContain("private malformed", error.ToString());
    }

    [Theory]
    [InlineData("{\"batchSize\":1}")]
    [InlineData("{\"imageMaxDimension\":4096}")]
    [InlineData("{\"maxOutputTokens\":10}")]
    [InlineData("{\"maxRequestBytes\":1}")]
    public void InvalidSettingsAreRejected(string json)
    {
        var settings = JsonSerializer.Deserialize<BestPictureSelectionSettings>(json, CheckpointStore.JsonOptions)!;
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }

    [Fact]
    public async Task EmptyVerifiedGroupsNeverCallAiAndSettingsLoadFromSyntheticJson()
    {
        using var directory = new TestDirectory();
        var fake = new FakeBatchClient { BeforeUpload = () => throw new InvalidOperationException("AI must not be contacted.") };
        var selector = new OpenAiBestPictureSelector(OpenAiPhotoAnalyzerTests.Settings(), new BestPictureSelectionSettings(), fake, TimeSpan.Zero);
        Assert.Empty((await selector.SelectAsync("not-needed.jsonl", DuplicateVerificationResult.Empty, directory.Path, null, default)).Groups);
        using var input = new MemoryStream("{\"bestPictureSelection\":{\"batchSize\":5,\"imageMaxDimension\":256,\"maxOutputTokens\":96,\"maxRequestBytes\":1000000}}"u8.ToArray());
        var settings = AppSettings.Read(input).BestPictureSelection;
        settings.Validate();
        Assert.Equal(5, settings.BatchSize); Assert.Equal(256, settings.ImageMaxDimension);
        Assert.Equal(96, settings.MaxOutputTokens); Assert.Equal(1_000_000, settings.MaxRequestBytes);
    }

    [Fact]
    public async Task SelectionPausesMidWaveAndReusesTheExistingBatchWhilePickingOneWinnerForEachGroup()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 18).Select(index =>
        {
            var path = directory.CreateImage($"source-{index}.jpg", 32, 16);
            File.SetLastWriteTimeUtc(path, CaptureStart.AddSeconds(index));
            return new Picture(path);
        }).ToArray();
        var provider = PipelineProvider();
        var settings = PipelineSettings();
        using var control = new ProcessControl();
        var creator = new AlbumCreator(settings, provider);
        await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip", pictures, null, default,
            new ProcessExecution { Control = control, Interaction = new RecordingInteraction(), Progress = new InlineProgress<OperationProgress>(progress =>
            { if (progress.Message.Contains("; 4 of 18 pictures compared", StringComparison.Ordinal)) control.Pause(); }) }));
        var album = Path.Combine(directory.Path, "Trip");
        var checkpoint = await creator.InspectAsync(album);
        Assert.Equal("best-picture-selection", checkpoint.Phase);
        Assert.Equal(4, checkpoint.Configuration!.BestPictureSelection!.BatchSize);
        var firstWave = provider.Uploads.Last();
        Assert.Equal(2, firstWave.Count);
        Assert.All(firstWave, request => Assert.Equal("best_picture_selection", Format(request)));
        foreach (var picture in pictures) File.Delete(picture.Path);
        var changedSettings = new AppSettings { OpenAi = settings.OpenAi, BestPictureSelection = new BestPictureSelectionSettings { BatchSize = 2 } };
        await new AlbumCreator(changedSettings, provider).ResumeAsync(album, null, default, new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(album);
        var selections = provider.Uploads.SelectMany(upload => upload).Where(request => Format(request) == "best_picture_selection").ToArray();
        Assert.Equal(6, selections.Length);
        Assert.Equal(6, selections.Select(request => request.GetProperty("custom_id").GetString()).Distinct().Count());
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "manifest.json")));
        var selected = manifest.RootElement.GetProperty("bestPictureSelection").GetProperty("groups").EnumerateArray().ToArray();
        Assert.Equal(new[] { "picture-8", "picture-17" }.Order(), selected.Select(group => group.GetProperty("bestPictureId").GetString()).Order());
        Assert.All(selected, group => Assert.Contains(group.GetProperty("bestPictureId").GetString(), group.GetProperty("pictureIds").EnumerateArray().Select(id => id.GetString())));
        Assert.DoesNotContain("picture-", string.Join("", selections.Select(request => request.GetRawText())));
    }

    [Fact]
    public async Task InvalidWinnerResponsesRetrySilentlyAndTheirUsageIsIncludedInProjectSpending()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 2).Select(index =>
        {
            var path = directory.CreateImage($"source-{index}.jpg", 32, 16);
            File.SetLastWriteTimeUtc(path, CaptureStart.AddSeconds(index));
            return new Picture(path);
        }).ToArray();
        var provider = PipelineProvider(invalidWinners: 2);
        var result = await new AlbumCreator(PipelineSettings(), provider).CreateWithResultAsync(directory.Path, "Trip", pictures, null, default,
            new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(result.Path);
        var selections = provider.Uploads.SelectMany(upload => upload).Where(request => Format(request) == "best_picture_selection").ToArray();
        Assert.Equal(3, selections.Length);
        Assert.Single(selections.Select(request => request.GetProperty("custom_id").GetString()).Distinct());
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(result.Path, "project.json")));
        Assert.Equal(provider.Uploads.Sum(upload => upload.Count) * 0.000075m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(result.Path, "manifest.json")));
        Assert.Equal("picture-1", manifest.RootElement.GetProperty("bestPictureSelection").GetProperty("groups")[0].GetProperty("bestPictureId").GetString());
    }

    [Fact]
    public async Task CancellationDuringSelectionRemovesTheUnfinishedAlbumAndPreservesSources()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 2).Select(index =>
        {
            var path = directory.CreateImage($"source-{index}.jpg", 32, 16);
            File.SetLastWriteTimeUtc(path, CaptureStart.AddSeconds(index));
            return new Picture(path);
        }).ToArray();
        using var control = new ProcessControl();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AlbumCreator(PipelineSettings(), PipelineProvider())
            .CreateWithResultAsync(directory.Path, "Trip", pictures, null, default, new ProcessExecution
            {
                Control = control, Interaction = new RecordingInteraction(),
                Progress = new InlineProgress<OperationProgress>(progress =>
                { if (progress.Message.Contains("; 2 of 2 pictures compared", StringComparison.Ordinal)) control.Cancel(); })
            }));
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "Trip")));
        Assert.All(pictures, picture => Assert.True(File.Exists(picture.Path)));
    }

    private static readonly DateTime CaptureStart = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static AppSettings PipelineSettings() => new()
    {
        OpenAi = OpenAiPhotoAnalyzerTests.Settings(256), AiSpending = new AiSpendingSettings { PricingModel = "mock-model", FirstWarningUsd = 100 },
        Processing = new ProcessSettings { MaxBatchRequests = 100, MaxBatchBytes = 2_000_000, PollIntervalSeconds = 0 },
        BestPictureSelection = new BestPictureSelectionSettings { BatchSize = 4 }
    };

    private static FakeBatchClient PipelineProvider(int invalidWinners = 0) => new()
    {
        RawResult = request =>
        {
            var format = Format(request);
            string text;
            if (format == "photo_analysis")
            {
                var context = request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!;
                using var capture = JsonDocument.Parse(context[(context.LastIndexOf('\n') + 1)..]);
                var timestamp = DateTimeOffset.Parse(capture.RootElement.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture);
                var index = (int)(timestamp.UtcDateTime - CaptureStart).TotalSeconds;
                text = JsonSerializer.Serialize(new { title = "Mock picture", description = $"Scene {index}", interestingDetails = "",
                    photographyAnalysis = $"Quality {index}", relativeRotation = 0, dimensions = PhotoDimensions.Empty });
            }
            else if (format == "duplicate_candidates")
            {
                using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
                var groups = input.RootElement.GetProperty("items").EnumerateArray().GroupBy(item =>
                    int.Parse(item.GetProperty("representativeDescription").GetString()!.AsSpan(6)) / 9)
                    .Where(group => group.Count() > 1).Select(group => group.Select(item => item.GetProperty("id").GetString()!).ToArray()).ToArray();
                text = JsonSerializer.Serialize(new { groups = groups.Select(ids => new { itemIds = ids, representativeId = ids[0], description = "Shared scene." }) });
            }
            else if (format == "best_picture_selection")
                text = invalidWinners-- > 0 ? "{\"bestPictureId\":\"unknown\"}" : JsonSerializer.Serialize(new { bestPictureId = Labels(request).MaxBy(Quality).GetProperty("id").GetString() });
            else text = ProcessTestSupport.ResponseText(request);
            return FakeBatchClient.Result(request.GetProperty("custom_id").GetString()!, outputText: text, inputTokens: 1000, outputTokens: 100);
        }
    };

    private static string? Format(JsonElement request) => request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
    private static int Quality(JsonElement label) => int.Parse(label.GetProperty("photographyAnalysis").GetString()!.AsSpan(8));
    private static JsonElement[] Labels(JsonElement request) => request.GetProperty("body").GetProperty("input")[0].GetProperty("content").EnumerateArray()
        .Where((_, index) => index % 2 == 1).Select(part => JsonSerializer.Deserialize<JsonElement>(part.GetProperty("text").GetString()!)).ToArray();
}
