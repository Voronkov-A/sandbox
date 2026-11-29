using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;

namespace Albuminator.Tests;

public sealed class DimensionRankingTests
{
    [Fact]
    public async Task ThreeThousandShortDimensionValuesFitOneRequestAndAllReachTheModel()
    {
        using var directory = new TestDirectory();
        var photos = Enumerable.Range(0, 3000).Select(index => Photo(index) with { Dimensions = new PhotoDimensions([$"Fuji {index}"], [], [], []) }).ToArray();
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, photos);
        var fake = new FakeBatchClient { OutputText = request =>
        {
            using var input = Input(request);
            var items = input.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(3000, items.Length);
            Assert.Equal(3000, items.Select(item => item.GetProperty("label").GetString()).Distinct().Count());
            Assert.All(items, item => Assert.Matches("^[a-f0-9]{8}$", item.GetProperty("id").GetString()!));
            return Categories([("Mount Fuji", items.Select(Id).ToArray())]);
        } };
        var client = new RandomizedAiBatchClient(fake, new CheckpointStore(directory.Path));
        var result = await new OpenAiCategoryNormalizer(Ai(), new CategoryNormalizationSettings(), client, TimeSpan.Zero)
            .NormalizeAsync(path, directory.Path, null, default);
        Assert.Equal("complete", result.Status);
        Assert.Equal("mainSubject", Assert.Single(result.Categories).Dimension);
        Assert.Equal(3000, result.Pictures.Length);
        Assert.All(result.Pictures, photo => Assert.Equal(result.Categories[0].Id, Assert.Single(photo.CategoryIds["mainSubject"])));
        Assert.Single(Assert.Single(fake.Uploads));
    }

    [Fact]
    public async Task AFinalGlobalPassTakesPrecedenceOverThePointEightReductionThreshold()
    {
        using var directory = new TestDirectory();
        var photos = Enumerable.Range(0, 11).Select(index => Photo(index)).ToArray();
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, photos);
        var normalized = 0; var reconciled = 0;
        var fake = new FakeBatchClient { OutputText = request =>
        {
            using var input = Input(request);
            var items = input.RootElement.GetProperty("items").EnumerateArray().ToArray();
            if (input.RootElement.GetProperty("mode").GetString() == "reconcile")
            {
                reconciled++;
                Assert.Equal(10, items.Length);
                return Categories([("Equivalent values", items.Take(2).Select(Id).ToArray())]);
            }
            normalized++;
            var groups = new List<(string, string[])>();
            if (items.Length > 1) groups.Add(("First pair", items.Take(2).Select(Id).ToArray()));
            groups.AddRange(items.Skip(items.Length > 1 ? 2 : 0).Select(item => (item.GetProperty("label").GetString()!, new[] { Id(item) })));
            return Categories(groups);
        } };
        var settings = new CategoryNormalizationSettings { BatchSize = 10, MinIterations = 1, LowProgressIterations = 1 };
        var result = await new OpenAiCategoryNormalizer(Ai(), settings, fake, TimeSpan.Zero).NormalizeAsync(path, directory.Path, null, default);
        Assert.Equal(2, normalized); Assert.Equal(1, reconciled);
        Assert.Equal("complete", result.Status); Assert.Equal(9, result.Categories.Length);
        Assert.All(result.Pictures, photo => Assert.Single(photo.CategoryIds["mainSubject"]));
    }

    [Fact]
    public async Task MultipleCategoriesCanShareAPhraseAndLegacyDescriptionsCanSupplyMissingDimensions()
    {
        using var directory = new TestDirectory();
        var photo = Photo(0) with { Dimensions = null, Description = "Fuji above a lake." };
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, [photo]);
        var fake = new FakeBatchClient { OutputText = request =>
        {
            using var input = Input(request);
            var items = input.RootElement.GetProperty("items").EnumerateArray().ToArray();
            if (Format(request) == "dimension_extraction")
                return JsonSerializer.Serialize(new { items = items.Select(item => new { id = Id(item), dimensions = new PhotoDimensions(["Fuji and lake"], [], [], []) }) });
            return Categories([("Mount Fuji", items.Select(Id).ToArray()), ("Lake", items.Select(Id).ToArray())]);
        } };
        var result = await new OpenAiCategoryNormalizer(Ai(), new CategoryNormalizationSettings(),
            new RandomizedAiBatchClient(fake, new CheckpointStore(directory.Path)), TimeSpan.Zero).NormalizeAsync(path, directory.Path, null, default);
        Assert.Equal(2, result.Categories.Length);
        Assert.Equal(2, Assert.Single(result.Pictures).CategoryIds["mainSubject"].Length);
        Assert.Equal("Fuji and lake", Assert.Single(result.Pictures[0].Dimensions.MainSubject));
        Assert.DoesNotContain(fake.Uploads.SelectMany(upload => upload), request => request.GetRawText().Contains("image_url", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TokenAndByteLimitsSplitRequestsAndRetainUsableCategoriesAtTheIterationLimit()
    {
        using var directory = new TestDirectory();
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, Enumerable.Range(0, 200).Select(index => Photo(index) with {
            Dimensions = new PhotoDimensions([new string('x', 100) + index], [], [], []) }));
        var fake = new FakeBatchClient { OutputText = ProcessTestSupport.ResponseText };
        var options = new CategoryNormalizationSettings { MaxInputTokens = 8192, MaxRequestBytes = 32000, MaxOutputTokens = 4096,
            MaxIterations = 1, MinIterations = 1, LowProgressIterations = 1 };
        var result = await new OpenAiCategoryNormalizer(Ai(), options, fake, TimeSpan.Zero).NormalizeAsync(path, directory.Path, null, default);
        Assert.Equal("partial", result.Status); Assert.Equal(200, result.Pictures.Length);
        Assert.All(result.Pictures, picture => Assert.NotEmpty(picture.CategoryIds["mainSubject"]));
        var requests = fake.Uploads.SelectMany(upload => upload).ToArray();
        Assert.True(requests.Length > 1);
        Assert.All(requests, request => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(request.GetRawText()), 1, options.MaxRequestBytes));
    }

    [Fact]
    public async Task GlobalRankingHandlesThreeThousandItemsInBoundedFivePictureComparisons()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 32, height: 16);
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, Enumerable.Range(0, 3000).Select(index => Photo(index) with { OriginalPath = source }));
        var fake = new FakeBatchClient { OutputText = RankedResponse };
        var result = await new OpenAiGlobalImageRanker(Ai(), new GlobalRankingSettings { MinRounds = 1, MaxRounds = 1, StableRounds = 1 }, fake, TimeSpan.Zero)
            .RankAsync(path, BestPictureSelectionResult.Empty, CategoryNormalizationResult.Empty, directory.Path, null, default);
        Assert.Equal(1, result.Rounds); Assert.Equal("maxRounds", result.StopReason);
        Assert.Equal(Enumerable.Range(0, 3000), result.Items.Select(item => item.TournamentRank).Order());
        Assert.Equal(Enumerable.Range(0, 3000), result.Items.Select(item => item.VarietyRank).Order());
        var requests = fake.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(600, requests.Length); Assert.All(requests, request => Assert.Equal(5, Labels(request).Length));
    }

    [Fact]
    public void DuplicateGroupsOccupyOneRankAndDiversityUsesTheWholePrefixWithAQualityGuard()
    {
        var ids = Enumerable.Range(0, 100).Select(index => $"picture-{index}").ToArray();
        var items = OpenAiGlobalImageRanker.CreateItems(ids, new BestPictureSelectionResult("complete", [new BestPictureChoice(ids.Take(3).ToArray(), ids[2])]));
        Assert.Equal(98, items.Length); Assert.Equal(ids[2], items[0].PictureId); Assert.Equal(3, items[0].PictureIds.Length);
        var ranked = ids.Select((id, index) => new RankedAlbumItem(id, id, [id], index, index)).ToArray();
        var assignments = ranked.Select((item, index) => new PhotoCategoryAssignment(item.PictureId, PhotoDimensions.Empty, new()
            { ["mainSubject"] = [index == 7 ? "city" : index == 95 ? "weak-still-life" : "fuji"] })).ToArray();
        var varied = OpenAiGlobalImageRanker.Diversify(ranked, new CategoryNormalizationResult("complete", [], assignments), new GlobalRankingSettings());
        Assert.Equal(ids[0], varied[0]); Assert.Equal(ids[7], varied[1]);
        Assert.DoesNotContain(ids[95], varied.Take(25));
        Assert.Equal(ids.Order(), varied.Order());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"orderedIds\":[\"a\",\"a\"]}")]
    [InlineData("{\"orderedIds\":[\"a\",\"unknown\"]}")]
    [InlineData("{\"orderedIds\":[\"a\"]}")]
    [InlineData("{\"orderedIds\":[\"a\",\"b\"],\"score\":4}")]
    public void RankingRejectsIncompleteInventedOrScoredResults(string text) =>
        Assert.Throws<PhotoAnalysisException>(() => GlobalRankingRequest.Parse(text, new HashSet<string> { "a", "b" }));

    [Fact]
    public async Task OnlyTheWinningMemberOfADuplicateGroupIsPresentedForGlobalRanking()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 32, height: 16);
        var path = await DuplicateDiscoveryTests.SaveAsync(directory, Enumerable.Range(0, 6).Select(index => Photo(index) with { OriginalPath = source }));
        var selection = new BestPictureSelectionResult("complete", [new BestPictureChoice(["picture-0", "picture-1", "picture-2"], "picture-2")]);
        var fake = new FakeBatchClient { OutputText = RankedResponse };
        var result = await new OpenAiGlobalImageRanker(Ai(), new GlobalRankingSettings(),
            new RandomizedAiBatchClient(fake, new CheckpointStore(directory.Path)), TimeSpan.Zero)
            .RankAsync(path, selection, CategoryNormalizationResult.Empty, directory.Path, null, default);
        Assert.Equal(1, result.Rounds); Assert.Equal(4, result.Items.Length);
        var labels = Labels(Assert.Single(Assert.Single(fake.Uploads)));
        Assert.Equal(new[] { "Quality 2", "Quality 3", "Quality 4", "Quality 5" }, labels.Select(label => label.GetProperty("photographyAnalysis").GetString()).Order());
        var group = Assert.Single(result.Items, item => item.PictureIds.Length > 1);
        Assert.Equal("picture-2", group.PictureId); Assert.Equal(3, group.TournamentRank);
    }

    [Fact]
    public async Task AlreadySubmittedLegacyPhotoJobsAreReusedAndDimensionsCanBeBackfilledLater()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 32, height: 16);
        var settings = ProcessTestSupport.Settings();
        await using var context = await ProcessTestSupport.ContextAsync(directory);
        await context.SaveConfigurationAsync(new ProcessConfiguration(settings.OpenAi.Model, settings.OpenAi.ImageMaxDimension, settings.OpenAi.MaxOutputTokens,
            settings.DuplicateDiscovery, settings.DuplicateVerification, settings.AiSpending, settings.Processing), default);
        var provider = new FakeBatchClient { OutputText = _ => """{"title":"Legacy","description":"Saved scene.","interestingDetails":"","photographyAnalysis":"Saved quality.","relativeRotation":0}""" };
        var spending = new ProjectSpending(context, settings.AiSpending);
        await spending.RestoreAsync(default);
        var client = new ProcessAiBatchClient(provider, context, spending, TimeSpan.Zero);
        var prepared = AiPhotoImageEncoder.Encode(source, settings.OpenAi.ImageMaxDimension, default);
        var legacy = JsonNode.Parse(PhotoAnalysisRequest.CreateLine(0, settings.OpenAi.Model, prepared))!;
        var format = legacy["body"]!["text"]!["format"]!;
        format["schema"]!["properties"]!.AsObject().Remove("dimensions");
        var required = format["schema"]!["required"]!.AsArray(); required.RemoveAt(required.Count - 1);
        legacy["body"]!["instructions"] = "Legacy five-field photo analysis.";
        using (var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(legacy.ToJsonString() + "\n")))
            await client.CreateAsync(await client.UploadAsync(input, default), default);
        var analyzer = new OpenAiPhotoAnalyzer(settings.OpenAi, client, TimeSpan.Zero, context: context);
        var results = new List<AnalyzedPicture>();
        await foreach (var photo in analyzer.AnalyzeAsync([new Picture(source)], context.Store.DirectoryPath, null, default)) results.Add(photo);
        Assert.Equal("Legacy", Assert.Single(results).Title); Assert.Null(results[0].Dimensions);
        Assert.Single(provider.Uploads);
        Assert.Throws<PhotoAnalysisException>(() => PhotoAnalysisRequest.ParseResult(new AiBatchResponse("picture-0",
            """{"title":"Legacy","description":"Scene","interestingDetails":"","photographyAnalysis":"Quality","relativeRotation":0}"""), [new Picture(source)]));
    }

    [Fact]
    public async Task InvalidCategoryMappingsAndRankOrdersRetryOnlyFailedRequestsAndKeepUsageAccounting()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 3).Select(index =>
        {
            var path = directory.CreateImage($"source-{index}.jpg", 32, 16); File.SetLastWriteTimeUtc(path, Epoch.AddSeconds(index)); return new Picture(path);
        }).ToArray();
        var provider = Provider(invalidCategories: 2, invalidRankings: 2);
        var interaction = new RecordingInteraction();
        var result = await new AlbumCreator(Settings(), provider).CreateWithResultAsync(directory.Path, "Trip", pictures, null, default,
            new ProcessExecution { Interaction = interaction });
        AlbumAssertions.Completed(result.Path); Assert.Empty(interaction.Prompts);
        var requests = provider.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(6, requests.Count(request => Format(request) == "category_normalization"));
        Assert.Equal(3, requests.Count(request => Format(request) == "global_ranking"));
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(result.Path, "project.json")));
        Assert.Equal(requests.Length * 0.000075m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
    }

    [Theory]
    [InlineData("{\"batchSize\":1}", true)]
    [InlineData("{\"maxOutputTokens\":128001}", true)]
    [InlineData("{\"maxIterations\":0}", true)]
    [InlineData("{\"maxRounds\":0}", false)]
    [InlineData("{\"batchSize\":2}", false)]
    [InlineData("{\"maxPromotionFraction\":1.5}", false)]
    public void UnsafeNormalizationAndRankingLimitsAreRejected(string json, bool normalization)
    {
        if (normalization) Assert.Throws<InvalidOperationException>(() => JsonSerializer.Deserialize<CategoryNormalizationSettings>(json, CheckpointStore.JsonOptions)!.Validate());
        else Assert.Throws<InvalidOperationException>(() => JsonSerializer.Deserialize<GlobalRankingSettings>(json, CheckpointStore.JsonOptions)!.Validate());
    }

    [Theory]
    [InlineData("category-normalization")]
    [InlineData("global-ranking")]
    public async Task InterruptedWavesResumeWithoutRepeatedPaidRequestsOrDependenceOnOriginals(string phase)
    {
        using var directory = new TestDirectory();
        var photos = Enumerable.Range(0, 12).Select(index =>
        {
            var source = directory.CreateImage($"source-{index}.jpg", 32, 16);
            File.SetLastWriteTimeUtc(source, Epoch.AddSeconds(index));
            return new Picture(source);
        }).ToArray();
        using var control = new ProcessControl();
        var provider = Provider(); var settings = Settings();
        var creator = new AlbumCreator(settings, provider);
        await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip", photos, null, default,
            new ProcessExecution { Control = control, Interaction = new RecordingInteraction(), Progress = new InlineProgress<OperationProgress>(progress =>
            {
                if (phase == "category-normalization" && progress.Message == "Normalizing categories: 1 of 4 batches saved" ||
                    phase == "global-ranking" && progress.Message == "Global ranking round 1: 1 of 3 comparisons saved") control.Pause();
            }) }));
        var album = Path.Combine(directory.Path, "Trip");
        Assert.Equal(phase, (await creator.InspectAsync(album)).Phase);
        if (phase == "global-ranking")
        {
            using var state = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "process", "ranking", "state.json")));
            Assert.Equal(0, state.RootElement.GetProperty("round").GetInt32());
            Assert.All(state.RootElement.GetProperty("points").EnumerateObject(), point => Assert.Equal(0m, point.Value.GetDecimal()));
        }
        foreach (var photo in photos) File.Delete(photo.Path);
        await new AlbumCreator(settings, provider).ResumeAsync(album, null, default, new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(album);
        var requests = provider.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(requests.Length, requests.Select(Id).Distinct().Count());
        Assert.Equal(4, requests.Count(request => Format(request) == "category_normalization"));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "manifest.json")));
        var root = manifest.RootElement;
        Assert.Equal("complete", root.GetProperty("categoryNormalization").GetProperty("status").GetString());
        var categoryIds = root.GetProperty("categoryNormalization").GetProperty("categories").EnumerateArray().Select(Id).ToHashSet();
        Assert.All(root.GetProperty("pictures").EnumerateArray(), picture =>
        {
            Assert.Equal(4, picture.GetProperty("dimensions").EnumerateObject().Count());
            Assert.All(picture.GetProperty("categoryIds").EnumerateObject().SelectMany(value => value.Value.EnumerateArray()), value => Assert.Contains(value.GetString()!, categoryIds));
        });
        var ranking = root.GetProperty("globalRanking"); var rounds = ranking.GetProperty("rounds").GetInt32();
        Assert.InRange(rounds, 3, 6);
        Assert.Equal(rounds * 3, requests.Count(request => Format(request) == "global_ranking"));
        var ranked = ranking.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(Enumerable.Range(0, 12), ranked.Select(item => item.GetProperty("tournamentRank").GetInt32()).Order());
        Assert.Equal(Enumerable.Range(0, 12), ranked.Select(item => item.GetProperty("varietyRank").GetInt32()).Order());
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "project.json")));
        Assert.Equal(requests.Length * 0.000075m, project.RootElement.GetProperty("estimatedSpentUsd").GetDecimal());
    }

    private static readonly DateTime Epoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static OpenAiSettings Ai() => OpenAiPhotoAnalyzerTests.Settings(256);
    private static AnalyzedPicture Photo(int index) => new($"picture-{index}", "unused.jpg", "Title", "Scene", "", $"Quality {index}", 0,
        Dimensions: new PhotoDimensions([$"Subject {index}"], [], [], []));
    private static AppSettings Settings() => new() { OpenAi = Ai(), AiSpending = new AiSpendingSettings { PricingModel = "mock-model", FirstWarningUsd = 100 },
        Processing = new ProcessSettings { MaxBatchRequests = 100, MaxBatchBytes = 2_000_000, PollIntervalSeconds = 0 } };
    private static FakeBatchClient Provider(int invalidCategories = 0, int invalidRankings = 0) => new() { ReportedInputTokens = 1000, ReportedOutputTokens = 100, OutputText = request =>
    {
        if (Format(request) == "category_normalization" && invalidCategories-- > 0) return "{}";
        if (Format(request) == "global_ranking") return invalidRankings-- > 0 ? "{\"orderedIds\":[]}" : RankedResponse(request);
        if (Format(request) != "photo_analysis") return ProcessTestSupport.ResponseText(request);
        var text = request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!;
        using var capture = JsonDocument.Parse(text[(text.LastIndexOf('\n') + 1)..]);
        var index = (int)(DateTimeOffset.Parse(capture.RootElement.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture).UtcDateTime - Epoch).TotalSeconds;
        return JsonSerializer.Serialize(new { title = "Title", description = $"Scene {index}", interestingDetails = "", photographyAnalysis = $"Quality {index}", relativeRotation = 0,
            dimensions = new PhotoDimensions([index < 9 ? "Mount Fuji" : "Tokyo street"], [index < 9 ? "Landscape" : "Urban"], ["Wide view"], ["Daylight"]) });
    } };
    private static string RankedResponse(JsonElement request) => JsonSerializer.Serialize(new { orderedIds = Labels(request)
        .OrderByDescending(label => int.TryParse(label.GetProperty("photographyAnalysis").GetString()!.AsSpan(8), out var score) ? score : 0).Select(Id) });
    private static string Categories(IEnumerable<(string Label, string[] Ids)> groups) => JsonSerializer.Serialize(new { categories = groups.Select(group =>
        new { label = group.Label, definition = "Shared category " + group.Label, itemIds = group.Ids }) });
    private static string Id(JsonElement item) => item.GetProperty(item.TryGetProperty("custom_id", out _) ? "custom_id" : "id").GetString()!;
    private static string? Format(JsonElement request) => request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
    private static JsonDocument Input(JsonElement request) => JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
    private static JsonElement[] Labels(JsonElement request) => request.GetProperty("body").GetProperty("input")[0].GetProperty("content").EnumerateArray()
        .Where((_, index) => index % 2 == 1).Select(part => JsonSerializer.Deserialize<JsonElement>(part.GetProperty("text").GetString()!)).ToArray();
}
