using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class AiPresentationTests
{
    [Fact]
    public async Task DescriptionItemsGetOpaqueIdsAndShuffledOrderWithoutChangingContextOrFreeText()
    {
        using var directory = new TestDirectory();
        var store = await StoreAsync(directory);
        var items = Enumerable.Range(0, 40).Select(index => new DuplicateDiscoveryInput($"img_20261129{index:D6}.MP.jpeg", 1,
            $"Scene {index}", null, $"Time {index}", new PhotoLocation(index, -index))).ToArray();
        string? description = null;
        var fake = new FakeBatchClient { OutputText = request =>
        {
            var sent = Items(request);
            var a = sent.Single(item => item.GetProperty("representativeDescription").GetString() == "Scene 10").GetProperty("id").GetString()!;
            var b = sent.Single(item => item.GetProperty("representativeDescription").GetString() == "Scene 13").GetProperty("id").GetString()!;
            description = b; // Free text equal to an alias must not be rewritten.
            return JsonSerializer.Serialize(new { groups = new[] { new { itemIds = new[] { a, b }, representativeId = b, description } } });
        } };
        var client = new RandomizedAiBatchClient(fake, store);
        var line = DuplicateDiscoveryRequest.CreateLine("discovery-1", "mock-model", items);
        var result = await SendAsync(client, line);
        using var output = JsonDocument.Parse(Assert.Single(result));
        Assert.Equal("discovery-1", output.RootElement.GetProperty("custom_id").GetString());
        var groups = DuplicateDiscoveryRequest.ParseResult(Text(output.RootElement), items.Select(item => item.Id).ToHashSet());
        var group = Assert.Single(groups);
        Assert.Equal(new[] { items[10].Id, items[13].Id }, group.ItemIds);
        Assert.Equal(items[13].Id, group.RepresentativeId);
        Assert.Equal(description, group.Description);
        var request = Assert.Single(Assert.Single(fake.Uploads));
        Assert.Matches("^[a-f0-9]{32}$", request.GetProperty("custom_id").GetString()!);
        var sentItems = Items(request);
        Assert.False(sentItems.Select(item => item.GetProperty("representativeDescription").GetString()).SequenceEqual(items.Select(item => item.RepresentativeDescription)));
        Assert.Equal(40, sentItems.Select(item => item.GetProperty("id").GetString()).Distinct().Count());
        Assert.All(sentItems, item =>
        {
            Assert.Matches("^[a-f0-9]{8}$", item.GetProperty("id").GetString()!);
            var index = int.Parse(item.GetProperty("representativeDescription").GetString()!.AsSpan(6));
            Assert.Equal(items[index].Timestamp, item.GetProperty("timestamp").GetString());
            Assert.Equal(items[index].Location!.Latitude, item.GetProperty("location").GetProperty("latitude").GetDouble());
            Assert.DoesNotContain(items[index].Id, request.GetRawText());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShuffledImagePairsKeepTheirPixelsMetadataAndAnchorAndRestoreAllMembership(bool validate)
    {
        using var directory = new TestDirectory();
        var store = await StoreAsync(directory);
        var pictures = Enumerable.Range(0, 12).Select(index =>
        {
            var path = Path.Combine(directory.Path, $"photo-{index}.jpg");
            using var bitmap = new SKBitmap(32, 16);
            bitmap.Erase(new SKColor((byte)(20 + index * 16), 30, 40));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
            File.WriteAllBytes(path, data.ToArray());
            return new VerificationPicture($"original-{index}.MP.jpeg", path, 0, $"Time {index}", new PhotoLocation(index, -index));
        }).ToArray();
        var anchor = validate ? pictures[5].Id : null;
        string[] expectedMembers = [];
        string[] expectedRejected = [];
        string[] expectedUncertain = [];
        string? expectedRepresentative = null;
        var fake = new FakeBatchClient { OutputText = request =>
        {
            var content = request.GetProperty("body").GetProperty("input")[0].GetProperty("content");
            using var header = JsonDocument.Parse(content[0].GetProperty("text").GetString()!);
            var originals = new Dictionary<string, string>();
            var order = new List<string>();
            for (var index = 1; index < content.GetArrayLength(); index += 2)
            {
                using var label = JsonDocument.Parse(content[index].GetProperty("text").GetString()!);
                var number = int.Parse(label.RootElement.GetProperty("timestamp").GetString()!.AsSpan(5));
                var alias = label.RootElement.GetProperty("id").GetString()!;
                Assert.Matches("^[a-f0-9]{8}$", alias);
                Assert.Equal(number, label.RootElement.GetProperty("location").GetProperty("latitude").GetDouble());
                using var bitmap = SKBitmap.Decode(Convert.FromBase64String(content[index + 1].GetProperty("image_url").GetString()!.Split(',')[1]));
                Assert.InRange((int)bitmap.GetPixel(8, 8).Red, 20 + number * 16 - 4, 20 + number * 16 + 4);
                originals.Add(alias, pictures[number].Id); order.Add(pictures[number].Id);
            }
            Assert.False(order.SequenceEqual(pictures.Select(picture => picture.Id)));
            var ids = header.RootElement.GetProperty("candidateIds").EnumerateArray().Select(value => value.GetString()!).ToArray();
            Assert.Equal(pictures.Where(picture => picture.Id != anchor).Select(picture => picture.Id).Order(), ids.Select(id => originals[id]).Order());
            if (validate)
            {
                Assert.Equal(anchor, originals[header.RootElement.GetProperty("anchorId").GetString()!]);
                Assert.NotEqual(anchor, order[0]);
                expectedMembers = ids.Take(3).Select(id => originals[id]).ToArray();
                expectedRejected = ids.Skip(3).SkipLast(1).Select(id => originals[id]).ToArray();
                expectedUncertain = [originals[ids[^1]]];
                return JsonSerializer.Serialize(new { matching = ids.Take(3), rejected = ids.Skip(3).SkipLast(1), uncertain = ids.TakeLast(1) });
            }
            expectedMembers = ids.Take(3).Select(id => originals[id]).ToArray();
            expectedRepresentative = originals[ids[1]];
            expectedRejected = ids.Skip(3).SkipLast(1).Select(id => originals[id]).ToArray();
            expectedUncertain = [originals[ids[^1]]];
            return JsonSerializer.Serialize(new { groups = new[] { new { pictureIds = ids.Take(3), representativePictureId = ids[1] } },
                singletons = ids.Skip(3).SkipLast(1), uncertain = ids.TakeLast(1) });
        } };
        var client = new RandomizedAiBatchClient(fake, store);
        var inputPictures = validate ? new[] { pictures[5] }.Concat(pictures.Where(picture => picture.Id != anchor)).ToArray() : pictures;
        var line = DuplicateVerificationRequest.Create("verify-1", "mock-model", inputPictures, new DuplicateVerificationSettings(), default, anchor).Json;
        using var output = JsonDocument.Parse(Assert.Single(await SendAsync(client, line)));
        if (validate)
        {
            var result = DuplicateVerificationRequest.ParseValidation(Text(output.RootElement), pictures.Where(picture => picture.Id != anchor).Select(picture => picture.Id).ToHashSet());
            Assert.Equal(expectedMembers, result.MatchingIds); Assert.Equal(expectedRejected, result.RejectedIds); Assert.Equal(expectedUncertain, result.UncertainIds);
        }
        else
        {
            var result = DuplicateVerificationRequest.ParsePartition(Text(output.RootElement), pictures.Select(picture => picture.Id).ToHashSet());
            var group = Assert.Single(result.Groups);
            Assert.Equal(expectedMembers, group.PictureIds); Assert.Equal(expectedRepresentative, group.RepresentativePictureId);
            Assert.Equal(expectedRejected, result.SingletonIds); Assert.Equal(expectedUncertain, result.UncertainIds);
        }
        Assert.DoesNotContain("original-", Assert.Single(Assert.Single(fake.Uploads)).GetRawText());
    }

    [Fact]
    public async Task PhotoUploadsShuffleRequestsRestoreUnorderedResultsAndReusePresentationAfterRestart()
    {
        using var directory = new TestDirectory();
        var store = await StoreAsync(directory);
        var source = directory.CreateImage(width: 32, height: 16);
        var prepared = AiPhotoImageEncoder.Encode(source, 64, default);
        var lines = Enumerable.Range(0, 30).Select(index =>
        {
            var root = JsonNode.Parse(PhotoAnalysisRequest.CreateLine(index, "mock-model", prepared))!;
            root["custom_id"] = $"img_20261129{index:D6}.jpeg";
            return Encoding.UTF8.GetBytes(root.ToJsonString());
        }).ToArray();
        var fake = new FakeBatchClient();
        var first = await SendAsync(new RandomizedAiBatchClient(fake, store), lines);
        var expectedIds = Enumerable.Range(0, 30).Select(index => $"img_20261129{index:D6}.jpeg").ToArray();
        Assert.Equal(expectedIds.Order(), first.Select(line => JsonNode.Parse(line)!["custom_id"]!.GetValue<string>()).Order());
        var maps = Directory.GetFiles(store.PathFor("presentation/requests"), "*.json").Select(path =>
            JsonSerializer.Deserialize<AiPresentationMap>(File.ReadAllText(path), CheckpointStore.JsonOptions)!).ToDictionary(map => map.OriginalRequestId);
        var actualOrder = fake.Uploads[0].Select(request =>
            JsonSerializer.Deserialize<AiPresentationMap>(File.ReadAllText(store.PathFor("presentation/requests/" + request.GetProperty("custom_id").GetString() + ".json")), CheckpointStore.JsonOptions)!.OriginalRequestId).ToArray();
        Assert.False(expectedIds.SequenceEqual(actualOrder));
        Assert.Equal(30, maps.Count);
        Assert.DoesNotContain("img_20261129", string.Join("", fake.Uploads[0].Select(request => request.GetRawText())));
        await SendAsync(new RandomizedAiBatchClient(fake, new CheckpointStore(directory.Path)), lines);
        Assert.Equal(fake.Uploads[0].Select(request => request.GetRawText()), fake.Uploads[1].Select(request => request.GetRawText()));
        Assert.Empty(Directory.GetFiles(store.PathFor("presentation"), "upload-*"));
    }

    [Fact]
    public async Task AModelCannotBypassAliasValidationByGuessingAnInternalId()
    {
        using var directory = new TestDirectory();
        var store = await StoreAsync(directory);
        var items = new[] { new DuplicateDiscoveryInput("private-a.jpg", 1, "Scene A", null, null, null),
            new DuplicateDiscoveryInput("private-b.jpg", 1, "Scene B", null, null, null) };
        var fake = new FakeBatchClient { OutputText = _ => """{"groups":[{"itemIds":["private-a.jpg","private-b.jpg"],"representativeId":"private-a.jpg","description":"A scene."}]}""" };
        var output = await SendAsync(new RandomizedAiBatchClient(fake, store), DuplicateDiscoveryRequest.CreateLine("request", "mock-model", items));
        using var document = JsonDocument.Parse(Assert.Single(output));
        Assert.Throws<PhotoAnalysisException>(() => DuplicateDiscoveryRequest.ParseResult(Text(document.RootElement), items.Select(item => item.Id).ToHashSet()));
    }

    [Fact]
    public async Task ProjectsAndRequestsUseIndependentAliasesForTheSameAlbumItems()
    {
        using var a = new TestDirectory();
        using var b = new TestDirectory();
        var items = Enumerable.Range(0, 20).Select(index => new DuplicateDiscoveryInput($"private-{index}.jpg", 1, $"Scene {index}", null, null, null)).ToArray();
        var fake = new FakeBatchClient { OutputText = _ => "{\"groups\":[]}" };
        await SendAsync(new RandomizedAiBatchClient(fake, new CheckpointStore(a.Path)),
            DuplicateDiscoveryRequest.CreateLine("request-1", "mock-model", items), DuplicateDiscoveryRequest.CreateLine("request-2", "mock-model", items));
        await SendAsync(new RandomizedAiBatchClient(fake, new CheckpointStore(b.Path)), DuplicateDiscoveryRequest.CreateLine("request-1", "mock-model", items));
        var requests = fake.Uploads.SelectMany(upload => upload).ToArray();
        Assert.Equal(3, requests.Select(request => request.GetProperty("custom_id").GetString()).Distinct().Count());
        var aliases = requests.Select(request => Items(request).Select(item => item.GetProperty("id").GetString()).Order().ToArray()).ToArray();
        Assert.All(aliases, ids => Assert.Equal(20, ids.Distinct().Count()));
        Assert.False(aliases[0].SequenceEqual(aliases[1]));
        Assert.False(aliases[0].SequenceEqual(aliases[2]));
    }

    [Fact]
    public async Task CancellationDuringProviderUploadRemovesSpoolsAndKeepsPresentationForResume()
    {
        using var directory = new TestDirectory();
        var store = await StoreAsync(directory);
        using var cancellation = new CancellationTokenSource();
        var fake = new FakeBatchClient { BeforeUpload = cancellation.Cancel };
        var client = new RandomizedAiBatchClient(fake, store);
        using var input = new MemoryStream("{\"custom_id\":\"photo.jpg\"}\n"u8.ToArray());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.UploadAsync(input, cancellation.Token));
        Assert.Empty(Directory.GetFiles(store.PathFor("presentation"), "upload-*"));
        Assert.Single(Directory.GetFiles(store.PathFor("presentation/requests"), "*.json"));
    }

    [Fact]
    public async Task ResultsFromPreviouslySubmittedJobsKeepTheirExistingIdentities()
    {
        using var directory = new TestDirectory();
        var fake = new FakeBatchClient();
        using var input = new MemoryStream("{\"custom_id\":\"legacy-request\"}\n"u8.ToArray());
        var file = await fake.UploadAsync(input, default);
        var job = await fake.CreateAsync(file, default);
        var status = await fake.GetAsync(job.Id, default);
        var client = new RandomizedAiBatchClient(fake, new CheckpointStore(directory.Path));
        await foreach (var line in client.ReadOutputLinesAsync(status.OutputFileId!, default))
            Assert.Equal("legacy-request", JsonNode.Parse(line)!["custom_id"]!.GetValue<string>());
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "presentation")));
    }

    private static async Task<CheckpointStore> StoreAsync(TestDirectory directory)
    {
        var store = new CheckpointStore(directory.Path);
        await store.WriteAsync("presentation/salt.json", Convert.ToBase64String(Enumerable.Range(0, 32).Select(index => (byte)index).ToArray()));
        return store;
    }

    private static async Task<List<string>> SendAsync(IAiBatchClient client, params byte[][] lines)
    {
        using var input = new MemoryStream();
        foreach (var line in lines) { await input.WriteAsync(line); await input.WriteAsync("\n"u8.ToArray()); }
        input.Position = 0;
        var file = await client.UploadAsync(input, default);
        var job = await client.CreateAsync(file, default);
        var status = await client.GetAsync(job.Id, default);
        var result = new List<string>();
        await foreach (var line in client.ReadOutputLinesAsync(status.OutputFileId!, default)) result.Add(line);
        return result;
    }

    private static string Text(JsonElement result) => result.GetProperty("response").GetProperty("body").GetProperty("output")[0].GetProperty("content")[0].GetProperty("text").GetString()!;
    private static JsonElement[] Items(JsonElement request)
    {
        using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
        return input.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToArray();
    }
}
