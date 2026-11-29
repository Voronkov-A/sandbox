using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class OpenAiPhotoAnalyzerTests
{
    internal static OpenAiSettings Settings(int size = 768) => new()
    { ApiKey = "mock-api-key-never-real", Model = "mock-model", ImageMaxDimension = size };

    [Fact]
    public async Task SubmitsAllChunksBeforePollingMapsUnorderedResultsAndCleansUpFiles()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 5).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg"))).ToArray();
        var fake = new FakeBatchClient();
        var analyzer = new OpenAiPhotoAnalyzer(Settings(), fake, TimeSpan.Zero, maximumBatchRequests: 2);
        var count = 0;
        await foreach (var result in analyzer.AnalyzeAsync(pictures, directory.Path, null, default))
        {
            Assert.Equal(3, fake.Uploads.Count);
            var index = Array.FindIndex(pictures, picture => picture.Path == result.OriginalPath);
            Assert.Equal($"Mock title picture-{index}", result.Title);
            Assert.Equal($"Mock description picture-{index}", result.Description);
            Assert.Equal("", result.InterestingDetails);
            Assert.Equal(0, result.RelativeRotation);
            Assert.Equal(0, result.OriginalRotation);
            Assert.Null(result.Location);
            Assert.Equal(PhotoMetadataReader.ModifiedTimestamp(pictures[index].Path), result.Timestamp);
            count++;
        }
        Assert.Equal(5, count);
        Assert.Equal(3, fake.Events.TakeWhile(e => e != "poll").Count(e => e == "create"));
        Assert.Empty(fake.Canceled);
        Assert.Equal(6, fake.Deleted.Count);
        Assert.False(File.Exists(System.IO.Path.Combine(directory.Path, "requests.jsonl")));
        foreach (var request in fake.Uploads.SelectMany(upload => upload))
        {
            Assert.Equal("/v1/responses", request.GetProperty("url").GetString());
            var body = request.GetProperty("body");
            Assert.Equal("mock-model", body.GetProperty("model").GetString());
            Assert.False(body.GetProperty("store").GetBoolean());
            Assert.Equal("none", body.GetProperty("reasoning").GetProperty("effort").GetString());
            var format = body.GetProperty("text").GetProperty("format");
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
            Assert.Contains("title", format.GetProperty("schema").GetProperty("required")
                .EnumerateArray().Select(field => field.GetString()));
            var content = body.GetProperty("input")[0].GetProperty("content");
            var image = content[1].GetProperty("image_url").GetString()!;
            using var decoded = SKBitmap.Decode(Convert.FromBase64String(image[(image.IndexOf(',') + 1)..]));
            Assert.Equal(768, Math.Max(decoded.Width, decoded.Height));
            Assert.DoesNotContain(pictures[0].Path, request.GetRawText());
            Assert.DoesNotContain("mock-api-key", request.GetRawText());
        }
    }

    [Fact]
    public async Task CaptureContextAndManifestMetadataMatchUnorderedResultsAndKeepRotationsSeparate()
    {
        using var directory = new TestDirectory();
        var pictures = Enumerable.Range(0, 3).Select(i => new Picture(directory.CreateImage($"photo-{i}.jpg"))).ToArray();
        ExifPhotoFixture.AddTo(pictures[0].Path, orientation: 6, timestamp: "2026:11:28 06:15:30",
            offset: "+09:00", latitude: 35.5, longitude: 138.75);
        ExifPhotoFixture.AddTo(pictures[1].Path, orientation: 2, timestamp: "2026:11:27 17:45:00",
            latitude: 34, longitude: 137, latitudeRef: "S", longitudeRef: "W");
        var originals = pictures.Select(picture => File.ReadAllBytes(picture.Path)).ToArray();
        var fake = new FakeBatchClient { Mode = "rotated" };
        var analyzer = new OpenAiPhotoAnalyzer(Settings(), fake, TimeSpan.Zero, maximumBatchRequests: 2);
        var album = await new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).CreateAsync(directory.Path, "Context", pictures, null, default);

        var expectedTimes = new string?[] { "2026-11-27T17:45:00", "2026-11-28T06:15:30+09:00", PhotoMetadataReader.ModifiedTimestamp(pictures[2].Path) };
        var expectedLocations = new PhotoLocation?[] { new(-34, -137), new(35.5, 138.75), null };
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(album, "manifest.json")));
        var entries = manifest.RootElement.GetProperty("pictures").EnumerateArray().ToArray();
        foreach (var entry in entries)
        {
            var index = int.Parse(entry.GetProperty("id").GetString()!.AsSpan(8));
            Assert.StartsWith("img/img_", entry.GetProperty("originalPath").GetString());
            Assert.Equal($"Mock title picture-{index}", entry.GetProperty("title").GetString());
            Assert.Equal($"Mock description picture-{index}", entry.GetProperty("description").GetString());
            Assert.Equal(expectedTimes[index], entry.GetProperty("timestamp").GetString());
            Assert.Equal(90, entry.GetProperty("relativeRotation").GetInt32());
            Assert.Equal(index == 1 ? 90 : 0, entry.GetProperty("originalRotation").GetInt32());
            Assert.Equal(index == 0, entry.GetProperty("originalMirrored").GetBoolean());
            Assert.False(entry.TryGetProperty("rotation", out _));
            var location = entry.GetProperty("location");
            if (expectedLocations[index] is { } expected)
            {
                Assert.Equal(expected.Latitude, location.GetProperty("latitude").GetDouble());
                Assert.Equal(expected.Longitude, location.GetProperty("longitude").GetDouble());
            }
            else Assert.Equal(JsonValueKind.Null, location.ValueKind);
        }
        foreach (var request in fake.Uploads.SelectMany(upload => upload))
        {
            var index = int.Parse(request.GetProperty("custom_id").GetString()!.AsSpan(8));
            var body = request.GetProperty("body");
            var text = body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!;
            using var context = JsonDocument.Parse(text[(text.LastIndexOf('\n') + 1)..]);
            Assert.Equal(expectedTimes[index], context.RootElement.GetProperty("timestamp").GetString());
            var location = context.RootElement.GetProperty("location");
            if (expectedLocations[index] is { } expected)
            {
                Assert.Equal(expected.Latitude, location.GetProperty("latitude").GetDouble());
                Assert.Equal(expected.Longitude, location.GetProperty("longitude").GetDouble());
            }
            else Assert.Equal(JsonValueKind.Null, location.ValueKind);
            Assert.DoesNotContain("originalRotation", text);
            Assert.DoesNotContain("originalMirrored", text);
            var schema = body.GetProperty("text").GetProperty("format").GetProperty("schema").GetProperty("properties");
            Assert.Equal(6, schema.EnumerateObject().Count());
            Assert.True(schema.TryGetProperty("title", out _));
            Assert.True(schema.TryGetProperty("relativeRotation", out _));
            Assert.False(schema.TryGetProperty("originalRotation", out _));
            Assert.Equal(originals[index], File.ReadAllBytes(pictures[index].Path));
        }
    }

    [Fact]
    public async Task ChunksByActualEncodedBytesAsWellAsPictureCount()
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        var prepared = AiPhotoImageEncoder.Encode(path, 768, default);
        var lineBytes = PhotoAnalysisRequest.CreateLine(0, "mock-model", prepared).Length + 1;
        var client = new FakeBatchClient();
        var analyzer = new OpenAiPhotoAnalyzer(Settings(), client, TimeSpan.Zero, maximumBatchBytes: lineBytes + 10);
        var pictures = Enumerable.Range(0, 3).Select(_ => new Picture(path)).ToArray();
        await foreach (var _ in analyzer.AnalyzeAsync(pictures, directory.Path, null, default)) { }
        Assert.Equal(3, client.Uploads.Count);
        Assert.All(client.Uploads, upload => Assert.Single(upload));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("rotation")]
    [InlineData("null-title")]
    [InlineData("empty-title")]
    [InlineData("long-title")]
    [InlineData("multiline-title")]
    [InlineData("malformed")]
    [InlineData("refusal")]
    [InlineData("incomplete")]
    [InlineData("http-error")]
    [InlineData("failed")]
    [InlineData("expired")]
    [InlineData("partial-failure")]
    public async Task InvalidOrIncompleteBatchesCannotCreateAnAlbum(string mode)
    {
        using var directory = new TestDirectory();
        var pictures = new[] { new Picture(directory.CreateImage("one.jpg")), new Picture(directory.CreateImage("two.jpg")) };
        var client = new FakeBatchClient { Mode = mode };
        var analyzer = new OpenAiPhotoAnalyzer(Settings(), client, TimeSpan.Zero);
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() =>
            new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).CreateAsync(directory.Path, "Rejected", pictures, null, default));
        Assert.DoesNotContain("private malformed data", error.Message);
        AlbumAssertions.Interrupted(System.IO.Path.Combine(directory.Path, "Rejected"));
        Assert.Empty(Directory.GetDirectories(directory.Path, ".albuminator-*"));
        Assert.True(client.Deleted.Contains("input-0"), $"Remote input cleanup failed after: {error.Message}; events: {string.Join(",", client.Events)}; canceled: {string.Join(",", client.Canceled)}");
    }

    [Fact]
    public async Task CancellationWhileWaitingAlsoCancelsTheRemoteJobAndRemovesStagingFiles()
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        using var cancellation = new CancellationTokenSource();
        var client = new FakeBatchClient { Mode = "waiting", OnPoll = cancellation.Cancel };
        var analyzer = new OpenAiPhotoAnalyzer(Settings(), client, TimeSpan.Zero);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).CreateAsync(
            directory.Path, "Canceled", [new Picture(path)], null, cancellation.Token));
        Assert.Equal(["batch-0"], client.Canceled);
        Assert.Contains("input-0", client.Deleted);
        Assert.Empty(Directory.GetDirectories(directory.Path));
    }

    [Fact]
    public void UprightPriorIsStrongerWithOrientationMetadataAndNeverMentionsExifToTheModel()
    {
        var ordinary = Encoding.UTF8.GetString(PhotoAnalysisRequest.CreateLine(0, "mock-model", new PreparedPhoto([1, 2], new PhotoMetadata())));
        var oriented = Encoding.UTF8.GetString(PhotoAnalysisRequest.CreateLine(1, "mock-model", new PreparedPhoto([1, 2], new PhotoMetadata(HasOrientationMetadata: true))));
        Assert.Contains("97%", ordinary);
        Assert.Contains("extremely high", oriented);
        Assert.DoesNotContain("extremely high", ordinary);
        Assert.DoesNotContain("EXIF", oriented, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("empty string", PhotoAnalysisRequest.Instructions);
        Assert.Contains("Do not give scores", PhotoAnalysisRequest.Instructions);
        Assert.Contains("CLOCKWISE", PhotoAnalysisRequest.Instructions);
    }

    [Fact]
    public void SettingsAreReadFromSyntheticDataAndInvalidValuesDoNotExposeCredentials()
    {
        using var stream = new MemoryStream("""
            {"openAi":{"apiKey":"mock-api-key-never-real","model":"mock-model","imageMaxDimension":512}}
            """u8.ToArray());
        var settings = AppSettings.Read(stream).OpenAi;
        Assert.Equal("mock-model", settings.Model);
        Assert.Equal(512, settings.ImageMaxDimension);
        settings.Validate();
        var invalid = new OpenAiSettings { ApiKey = "mock-api-key-never-real", Model = "mock-model", ImageMaxDimension = 0 };
        var error = Assert.Throws<InvalidOperationException>(invalid.Validate);
        Assert.DoesNotContain(invalid.ApiKey, error.Message);
        Assert.Throws<InvalidOperationException>(() => new OpenAiSettings { ApiKey = "<SECRET>", Model = "mock-model" }.Validate());
    }
}
