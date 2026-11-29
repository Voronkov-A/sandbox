using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;

namespace Albuminator.Tests;

public sealed class DuplicateDiscoveryTests
{
    private const string NoGroups = "{\"groups\":[]}";

    [Fact]
    public async Task SendsNormalizedCategoryLabelsOfTheActualRepresentativeAcrossMerges()
    {
        using var directory = new TestDirectory();
        await using var context = await ProcessTestSupport.ContextAsync(directory);
        var pictures = Pictures(4);
        var path = await SaveAsync(directory, pictures);
        await context.Store.WriteAsync("category-normalization.json", new CategoryNormalizationResult("complete",
            pictures.Select((picture, index) => new NormalizedCategory("cat-" + index, "mainSubject", "Subject " + index, "Definition")).ToArray(),
            pictures.Select((picture, index) => new PhotoCategoryAssignment(picture.Id, PhotoDimensions.Empty,
                new Dictionary<string, string[]> { ["mainSubject"] = ["cat-" + index], ["conditions"] = [] })).ToArray()));
        var rounds = new HashSet<int>();
        var client = new FakeBatchClient { OutputText = request =>
        {
            rounds.Add(Iteration(request));
            var items = Inputs(request);
            foreach (var item in items)
            {
                var id = item.GetProperty("id").GetString()!;
                var index = Array.FindIndex(pictures, picture => picture.Id == id);
                Assert.Equal("Subject " + index, Assert.Single(item.GetProperty("categories").GetProperty("mainSubject").EnumerateArray()).GetString());
                Assert.Empty(item.GetProperty("categories").GetProperty("conditions").EnumerateArray());
                Assert.Equal(pictures[index].Description, item.GetProperty("representativeDescription").GetString());
                Assert.DoesNotContain("cat-", item.GetProperty("categories").GetRawText());
            }
            return Groups(items.Chunk(2).Select(pair => Group(pair, representative: 1)));
        } };
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), Options(batchSize: 4, min: 2, max: 2), client,
            TimeSpan.Zero, new Random(2), context);
        var groups = new List<DuplicateCandidateGroup>();
        await foreach (var group in finder.FindAsync(path, context.Store.DirectoryPath, null, default)) groups.Add(group);
        Assert.Equal(4, Assert.Single(groups).PictureIds.Length);
        Assert.Equal(2, rounds.Count);
        Assert.Contains("Shared categories alone never prove duplication", DuplicateDiscoveryRequest.Instructions);
    }

    [Fact]
    public async Task OrdersByTimeThenLocationThenRandomAndHonorsMinimumIterations()
    {
        using var directory = new TestDirectory();
        var pictures = Pictures(6);
        pictures[0] = pictures[0] with { Timestamp = "2026-11-28T03:00:00+03:00", Location = new(40, 0) };
        pictures[1] = pictures[1] with { Timestamp = "2026-11-28T01:00:00+00:00", Location = new(10, 0) };
        pictures[2] = pictures[2] with { Timestamp = "2026-11-28T02:00:00+03:00", Location = new(30, 0) };
        pictures[3] = pictures[3] with { Timestamp = "2026-11-28T04:00:00", Location = new(20, 0) };
        pictures[5] = pictures[5] with { Location = new(0, 0) };
        var path = await SaveAsync(directory, pictures.Reverse());
        var client = new FakeBatchClient { OutputText = _ => NoGroups };
        var options = Options(batchSize: 2);
        Assert.Empty(await FindAsync(path, directory, client, options));

        Assert.Equal(3, client.Uploads.Count);
        var timeIds = RoundIds(client, 1);
        var locationIds = RoundIds(client, 2);
        var randomIds = RoundIds(client, 3);
        Assert.Equal(["picture-2", "picture-0", "picture-1", "picture-3", "picture-4", "picture-5"], timeIds);
        Assert.Equal(["picture-5", "picture-1", "picture-3", "picture-2", "picture-0", "picture-4"], locationIds);
        Assert.Equal(timeIds.Order(), randomIds.Order());
        Assert.False(randomIds.SequenceEqual(timeIds));
        Assert.False(randomIds.SequenceEqual(locationIds));
        Assert.Equal(6, client.Deleted.Count);
        Assert.Empty(client.Canceled);
        Assert.Single(Directory.GetFiles(directory.Path));
        foreach (var request in client.Uploads.SelectMany(upload => upload))
        {
            var body = request.GetProperty("body");
            Assert.Equal("mock-model", body.GetProperty("model").GetString());
            Assert.False(body.GetProperty("store").GetBoolean());
            Assert.Equal("input_text", body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("type").GetString());
            Assert.DoesNotContain("image_url", request.GetRawText());
            Assert.DoesNotContain("private-source", request.GetRawText());
            Assert.DoesNotContain("quality report", request.GetRawText());
            Assert.True(Encoding.UTF8.GetByteCount(request.GetRawText()) <= options.MaxRequestBytes);
            Assert.All(Inputs(request), item => Assert.Equal(JsonValueKind.Null, item.GetProperty("groupDescription").ValueKind));
            foreach (var item in Inputs(request))
                AssertCaptureContext(item, pictures.Single(p => p.Id == item.GetProperty("id").GetString()));
        }
    }

    [Fact]
    public async Task MergesGroupsAcrossIterationsWithoutLosingMembershipOrOriginalDescriptions()
    {
        using var directory = new TestDirectory();
        var pictures = Pictures(8).Select((picture, index) => picture with
        {
            Timestamp = index % 2 == 0 ? null : $"2026-11-28T0{index}:15:00+09:00",
            Location = index % 3 == 0 ? null : new PhotoLocation(35 + index / 10d, 138 + index / 10d)
        }).ToArray();
        var path = await SaveAsync(directory, pictures);
        var originalBytes = File.ReadAllBytes(path);
        string? expectedRepresentative = null;
        var client = new FakeBatchClient
        {
            OutputText = request =>
            {
                var iteration = Iteration(request);
                var items = Inputs(request);
                if (iteration == 3) expectedRepresentative = items[1].GetProperty("id").GetString();
                foreach (var item in items)
                {
                    var id = item.GetProperty("id").GetString()!;
                    Assert.Equal(pictures.Single(p => p.Id == id).Description, item.GetProperty("representativeDescription").GetString());
                    AssertCaptureContext(item, pictures.Single(p => p.Id == id));
                    Assert.Equal(iteration == 1 ? 1 : iteration == 2 ? 2 : 4, item.GetProperty("pictureCount").GetInt32());
                    if (iteration > 1) Assert.Equal($"Shared scene round {iteration - 1}.", item.GetProperty("groupDescription").GetString());
                }
                return Groups(items.Chunk(2).Where(chunk => chunk.Length > 1).Select(chunk =>
                    Group(chunk, $"Shared scene round {iteration}.", representative: 1)));
            }
        };
        var groups = await FindAsync(path, directory, client, Options(batchSize: 4));
        var group = Assert.Single(groups);
        Assert.Equal(pictures.Select(p => p.Id).Order(), group.PictureIds.Order());
        Assert.Equal(expectedRepresentative, group.RepresentativePictureId);
        Assert.Equal("Shared scene round 3.", group.Description);
        Assert.Equal(3, client.Uploads.Count);
        Assert.Equal(originalBytes, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    public async Task UsesStrictPointEightThreshold(int mergedCount, int expectedIterations)
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(10));
        var client = new FakeBatchClient
        {
            OutputText = request => Iteration(request) == 1
                ? Groups([Group(Inputs(request).Take(mergedCount).ToArray())]) : NoGroups
        };
        var groups = await FindAsync(path, directory, client, Options(min: 1, lowProgress: 1));
        Assert.Equal(expectedIterations, client.Uploads.Count);
        Assert.Equal(mergedCount, Assert.Single(groups).PictureIds.Length);
    }

    [Fact]
    public async Task MeasuresReductionAcrossTheWholeIteration()
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(8));
        var client = new FakeBatchClient
        {
            OutputText = request => request.GetProperty("custom_id").GetString() == "duplicates-1-0"
                ? Groups([Group(Inputs(request))]) : NoGroups
        };
        var groups = await FindAsync(path, directory, client, Options(batchSize: 4, min: 1, lowProgress: 1));
        Assert.Equal(2, client.Uploads.Count);
        Assert.Equal(4, Assert.Single(groups).PictureIds.Length);
    }

    [Fact]
    public async Task StrongProgressResetsTheConsecutiveLowProgressCounter()
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(20));
        var client = new FakeBatchClient
        {
            OutputText = request => Iteration(request) == 2
                ? Groups([Group(Inputs(request).Take(10).ToArray())]) : NoGroups
        };
        await FindAsync(path, directory, client, Options(min: 1));
        Assert.Equal(4, client.Uploads.Count);
    }

    [Fact]
    public async Task StopsAtTheMaximumEvenWhenEveryIterationMakesStrongProgress()
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(16));
        var client = new FakeBatchClient
        {
            OutputText = request => Groups(Inputs(request).Chunk(2).Where(chunk => chunk.Length == 2).Select(chunk => Group(chunk)))
        };
        var groups = await FindAsync(path, directory, client, Options(min: 1, max: 2));
        Assert.Equal(2, client.Uploads.Count);
        Assert.Equal(4, groups.Count);
        Assert.All(groups, group => Assert.Equal(4, group.PictureIds.Length));
        Assert.Equal(16, groups.SelectMany(group => group.PictureIds).Distinct().Count());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ZeroOrOnePictureDoesNotContactAi(int count)
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(count));
        var client = new FakeBatchClient { OutputText = _ => throw new InvalidOperationException("AI should not be called.") };
        Assert.Empty(await FindAsync(path, directory, client, Options()));
        Assert.Empty(client.Uploads);
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task BoundsRequestsByBytesWithoutTruncatingDescriptions()
    {
        using var directory = new TestDirectory();
        var pictures = Pictures(30).Select(p => p with { Description = new string('x', 4000) + " 写真" }).ToArray();
        var path = await SaveAsync(directory, pictures);
        var client = new FakeBatchClient { OutputText = _ => NoGroups };
        var options = Options(min: 1, max: 1, lowProgress: 1, maxBytes: 32_000);
        await FindAsync(path, directory, client, options);
        var requests = client.Uploads.SelectMany(upload => upload).ToArray();
        Assert.True(requests.Length > 1);
        Assert.Equal(30, requests.Sum(request => Inputs(request).Length));
        Assert.All(requests, request =>
        {
            Assert.True(Encoding.UTF8.GetByteCount(request.GetRawText()) <= options.MaxRequestBytes);
            Assert.All(Inputs(request), item => Assert.Equal(pictures[0].Description, item.GetProperty("representativeDescription").GetString()));
        });
    }

    [Fact]
    public async Task HandlesThreeThousandPicturesInBoundedRequests()
    {
        using var directory = new TestDirectory();
        var path = await SaveAsync(directory, Pictures(3000));
        var client = new FakeBatchClient { OutputText = _ => NoGroups };
        Assert.Empty(await FindAsync(path, directory, client, Options()));
        Assert.Equal(3, client.Uploads.Count);
        Assert.Equal(45, client.Uploads.Sum(upload => upload.Count));
        Assert.All(client.Uploads.SelectMany(upload => upload), request => Assert.Equal(200, Inputs(request).Length));
        foreach (var iteration in Enumerable.Range(1, 3)) Assert.Equal(3000, RoundIds(client, iteration).Distinct().Count());
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    [Theory]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\",\"unknown\"],\"representativeId\":\"picture-0\",\"description\":\"Shared.\"}]}")]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\",\"picture-0\"],\"representativeId\":\"picture-0\",\"description\":\"Shared.\"}]}")]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\"],\"representativeId\":\"picture-0\",\"description\":\"Shared.\"}]}")]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\",\"picture-1\"],\"representativeId\":\"unknown\",\"description\":\"Shared.\"}]}")]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\",\"picture-1\"],\"representativeId\":\"picture-0\",\"description\":\" \"}]}")]
    [InlineData("{\"groups\":[{\"itemIds\":[\"picture-0\",\"picture-1\"],\"representativeId\":\"picture-0\",\"description\":\"Shared.\"},{\"itemIds\":[\"picture-1\",\"picture-2\"],\"representativeId\":\"picture-1\",\"description\":\"Other.\"}]}")]
    [InlineData("{\"groups\":null}")]
    [InlineData("{}")]
    [InlineData("private malformed content")]
    public async Task InvalidGroupsCannotCommitAnAlbum(string output)
    {
        using var directory = new TestDirectory();
        var client = new FakeBatchClient { OutputText = _ => output };
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), Options(), client, TimeSpan.Zero);
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), finder, new FakeDuplicateGroupVerifier());
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() => creator.CreateAsync(directory.Path, "Invalid",
            Enumerable.Range(0, 3).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg", 32, 16))).ToArray(), null, default));
        Assert.DoesNotContain("private malformed content", error.ToString());
        Assert.Contains("input-0", client.Deleted);
        Assert.Contains("output-0", client.Deleted);
        AlbumAssertions.Interrupted(System.IO.Path.Combine(directory.Path, "Invalid"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("refusal")]
    [InlineData("incomplete")]
    [InlineData("http-error")]
    [InlineData("failed")]
    [InlineData("expired")]
    [InlineData("partial-failure")]
    public async Task InvalidBatchResponsesCannotCommitAnAlbum(string mode)
    {
        using var directory = new TestDirectory();
        var client = new FakeBatchClient { Mode = mode, OutputText = _ => NoGroups };
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), Options(batchSize: 2), client, TimeSpan.Zero);
        await Assert.ThrowsAsync<PhotoAnalysisException>(() => new AlbumCreator(new FakePhotoAnalyzer(), finder, new FakeDuplicateGroupVerifier()).CreateAsync(
            directory.Path, "Invalid", Enumerable.Range(0, 4).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg", 32, 16))).ToArray(), null, default));
        Assert.Contains("input-0", client.Deleted);
        AlbumAssertions.Interrupted(System.IO.Path.Combine(directory.Path, "Invalid"));
    }

    [Fact]
    public async Task CancellationDuringDiscoveryCancelsRemoteJobsAndDiscardsTheWholeAlbum()
    {
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        var client = new FakeBatchClient { Mode = "waiting", OnPoll = cancellation.Cancel, OutputText = _ => NoGroups };
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), Options(), client, TimeSpan.Zero);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AlbumCreator(new FakePhotoAnalyzer(), finder, new FakeDuplicateGroupVerifier()).CreateAsync(
            directory.Path, "Canceled", Enumerable.Range(0, 2).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg", 32, 16))).ToArray(), null, cancellation.Token));
        Assert.Equal(["batch-0"], client.Canceled);
        Assert.Contains("input-0", client.Deleted);
        Assert.Empty(Directory.GetDirectories(directory.Path));
    }

    [Fact]
    public async Task CommitsCandidateGroupsAlongsideAllPicturesAndLeavesSourcesUntouched()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 3).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg"))).ToArray();
        var originalBytes = pictures.Select(p => File.ReadAllBytes(p.Path)).ToArray();
        var client = new FakeBatchClient { OutputText = request => Groups([Group(Inputs(request))]) };
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), Options(), client, TimeSpan.Zero);
        var album = await new AlbumCreator(new FakePhotoAnalyzer(), finder, new FakeDuplicateGroupVerifier()).CreateAsync(directory.Path, "Candidates", pictures, null, default);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(album, "manifest.json")));
        Assert.Equal(3, manifest.RootElement.GetProperty("pictures").GetArrayLength());
        var group = Assert.Single(manifest.RootElement.GetProperty("duplicateCandidateGroups").EnumerateArray());
        Assert.Equal(["picture-0", "picture-1", "picture-2"], group.GetProperty("pictureIds").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal("picture-0", group.GetProperty("representativePictureId").GetString());
        AlbumAssertions.Completed(album);
        Assert.Single(client.Uploads);
        for (var i = 0; i < pictures.Length; i++) Assert.Equal(originalBytes[i], File.ReadAllBytes(pictures[i].Path));
    }

    internal static DuplicateDiscoverySettings Options(int batchSize = 200, int min = 3, int max = 10,
        int lowProgress = 2, int maxBytes = 256_000) => new()
    {
        BatchSize = batchSize, ReductionThreshold = 0.8, MinIterations = min, MaxIterations = max,
        LowProgressIterations = lowProgress, MaxRequestBytes = maxBytes
    };

    internal static AnalyzedPicture[] Pictures(int count) => Enumerable.Range(0, count).Select(index =>
        new AnalyzedPicture($"picture-{index}", $"private-source-{index}.jpg", $"Title {index}",
            $"Original scene 写真 {index} with foreground and background.", "", "quality report", 0)).ToArray();

    internal static async Task<string> SaveAsync(TestDirectory directory, IEnumerable<AnalyzedPicture> pictures)
    {
        var path = System.IO.Path.Combine(directory.Path, "analyses.jsonl");
        await using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var picture in pictures) await writer.WriteLineAsync(JsonSerializer.Serialize(picture, DuplicateDiscoveryRequest.JsonOptions));
        return path;
    }

    private static async Task<List<DuplicateCandidateGroup>> FindAsync(string path, TestDirectory directory,
        FakeBatchClient client, DuplicateDiscoverySettings options)
    {
        var finder = new OpenAiDuplicateCandidateFinder(OpenAiPhotoAnalyzerTests.Settings(), options, client, TimeSpan.Zero, new Random(123));
        var result = new List<DuplicateCandidateGroup>();
        await foreach (var group in finder.FindAsync(path, directory.Path, null, default)) result.Add(group);
        return result;
    }

    private static void AssertCaptureContext(JsonElement item, AnalyzedPicture representative)
    {
        Assert.Equal(representative.Timestamp, item.GetProperty("timestamp").GetString());
        var location = item.GetProperty("location");
        if (representative.Location is { } expected)
        {
            Assert.Equal(expected.Latitude, location.GetProperty("latitude").GetDouble());
            Assert.Equal(expected.Longitude, location.GetProperty("longitude").GetDouble());
        }
        else Assert.Equal(JsonValueKind.Null, location.ValueKind);
    }

    private static int Iteration(JsonElement request) => int.Parse(request.GetProperty("custom_id").GetString()!.Split('-')[1]);
    private static string[] RoundIds(FakeBatchClient client, int iteration) => client.Uploads.SelectMany(upload => upload)
        .Where(request => Iteration(request) == iteration).SelectMany(Inputs).Select(item => item.GetProperty("id").GetString()!).ToArray();

    private static JsonElement[] Inputs(JsonElement request)
    {
        using var document = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
        return document.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToArray();
    }

    private static object Group(JsonElement[] items, string description = "Shared scene and composition.", int representative = 0) => new
    {
        itemIds = items.Select(item => item.GetProperty("id").GetString()).ToArray(),
        representativeId = items[representative].GetProperty("id").GetString(), description
    };

    private static string Groups(IEnumerable<object> groups) => JsonSerializer.Serialize(new { groups });
}
