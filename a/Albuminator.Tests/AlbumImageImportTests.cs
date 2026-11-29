using System.Text.Json;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;
using Albuminator.ViewModels;

namespace Albuminator.Tests;

public sealed class AlbumImageImportTests
{
    [Theory]
    [InlineData(true, "20200203040506")]
    [InlineData(false, "19700101000000")]
    public async Task UnavailableTimesUseThePreviousPictureOrTheInitialNamingFallback(bool firstHasMetadata, string expectedSecond)
    {
        using var directory = new TestDirectory();
        var a = directory.CreateImage("a.jpg", 32, 16);
        var b = directory.CreateImage("b.jpg", 32, 16);
        if (firstHasMetadata) ExifPhotoFixture.AddTo(a, timestamp: "2020:02:03 04:05:06");
        var album = Path.Combine(directory.Path, "Trip");
        var id = Guid.NewGuid().ToString("N");
        var store = new CheckpointStore(Path.Combine(album, "process"));
        // Simulate a filesystem that supplied no modification timestamp in the source snapshot.
        var sources = new[] { a, b }.Select(path => new SourceSnapshot(path, new FileInfo(path).Length, null)).ToArray();
        await store.WriteAsync("operation.json", new OperationCheckpoint(2, "create-album", id, album, "copy", "running",
            sources, null, 0, DateTime.UtcNow));
        await new CheckpointStore(album).WriteAsync("project.json", new AlbumProject(Guid.NewGuid().ToString("N"), id, "running", 0, 0, 0, DateTime.UtcNow));
        await using var context = await AlbumProcessContext.OpenAsync(album, new ProcessExecution(), null, default);
        await AlbumImageImporter.CopyAsync(context, default);
        Assert.Equal(new[] { $"img_{expectedSecond}0000.jpg", $"img_{expectedSecond}0001.jpg" },
            context.Checkpoint.Sources.Select(source => Path.GetFileName(source.Path)));
    }

    [Fact]
    public async Task FractionalCaptureTimesDetermineOrderButShareOneSecondCounter()
    {
        using var directory = new TestDirectory();
        var a = directory.CreateImage("a.jpg", 32, 16);
        var b = directory.CreateImage("b.jpg", 34, 17);
        ExifPhotoFixture.AddTo(a, timestamp: "2020:02:03 04:05:06", offset: "+09:00", subseconds: "9");
        ExifPhotoFixture.AddTo(b, timestamp: "2020:02:03 04:05:06", offset: "+09:00", subseconds: "1000000");
        var album = await new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier())
            .CreateAsync(directory.Path, "Trip", [new Picture(a), new Picture(b)], null, default);
        Assert.Equal(File.ReadAllBytes(b), File.ReadAllBytes(Path.Combine(album, "img", "img_202002030405060000.jpg")));
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(Path.Combine(album, "img", "img_202002030405060001.jpg")));
    }

    [Fact]
    public async Task SortsByCaptureTimeThenModifiedTimeThenNameAndFullPathAndPreservesCompoundExtensions()
    {
        using var directory = new TestDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, "a"));
        Directory.CreateDirectory(Path.Combine(directory.Path, "b"));
        var later = directory.CreateImage("later.MP.jpeg", 60, 30);
        var modified = directory.CreateImage("first.jpg", 64, 32);
        var second = directory.CreateImage("b.mp.JPEG", 66, 33);
        var sameB = directory.CreateImage(Path.Combine("b", "same.jpg"), 68, 34);
        var sameA = directory.CreateImage(Path.Combine("a", "same.jpg"), 70, 35);
        ExifPhotoFixture.AddTo(later, timestamp: "2020:01:02 03:04:06", offset: "+09:00");
        foreach (var path in new[] { second, sameA, sameB })
            ExifPhotoFixture.AddTo(path, timestamp: "2020:01:02 03:04:05", offset: "+09:00");
        foreach (var path in new[] { later, second, sameA, sameB })
            File.SetLastWriteTime(path, new DateTime(2010, 1, 1)); // EXIF must win over this earlier time.
        File.SetLastWriteTime(modified, new DateTime(2020, 1, 2, 3, 4, 5));
        var selected = new[] { later, sameB, second, sameA, modified };
        var expected = new[] { second, modified, sameA, sameB, later }; // Same-second ties use filename, then full path.
        var originals = expected.Select(File.ReadAllBytes).ToArray();
        var analyzer = new FakePhotoAnalyzer((index, process, _) =>
        {
            if (index == 0)
            {
                Assert.Equal(5, Directory.GetFiles(Path.Combine(Path.GetDirectoryName(process)!, "img")).Length);
                foreach (var path in selected) File.Delete(path);
            }
            return Task.CompletedTask;
        });
        var album = await new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier())
            .CreateAsync(directory.Path, "Trip", selected.Select(path => new Picture(path)).ToArray(), null, default, "trip_");
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "manifest.json")));
        var paths = manifest.RootElement.GetProperty("pictures").EnumerateArray().Select(item => item.GetProperty("originalPath").GetString()!).ToArray();
        Assert.Equal(new[]
        {
            "img/trip_202001020304050000.mp.JPEG", "img/trip_202001020304050001.jpg",
            "img/trip_202001020304050002.jpg", "img/trip_202001020304050003.jpg", "img/trip_202001020304060000.MP.jpeg"
        }, paths);
        for (var index = 0; index < paths.Length; index++) Assert.Equal(originals[index], File.ReadAllBytes(Path.Combine(album, paths[index])));
        Assert.Equal(Enumerable.Range(0, paths.Length).Select(index => index.ToString("D4")),
            manifest.RootElement.GetProperty("pictures").EnumerateArray().OrderBy(item => item.GetProperty("originalPath").GetString(), StringComparer.Ordinal)
                .Select(item => item.GetProperty("imageId").GetString()));
        Assert.All(selected, path => Assert.False(File.Exists(path)));
        AlbumAssertions.Completed(album);
    }

    [Fact]
    public async Task EntireAiPipelineUsesOnlyAlbumCopiesAndPreservesModifiedTimeAsCaptureContext()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var modified = new DateTime(2021, 4, 5, 6, 7, 8, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, modified);
        var bytes = File.ReadAllBytes(source);
        var requests = 0;
        var provider = new FakeBatchClient
        {
            OutputText = request =>
            {
                if (requests++ == 0)
                {
                    Assert.Equal(3, Directory.GetFiles(Path.Combine(directory.Path, "Trip", "img")).Length);
                    File.Delete(source);
                }
                var format = request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
                if (format != "duplicate_candidates") return ProcessTestSupport.ResponseText(request);
                using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
                var ids = input.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).ToArray();
                return JsonSerializer.Serialize(new { groups = new[] { new { itemIds = ids, representativeId = ids[0], description = "Same scene." } } });
            },
            ReportedInputTokens = 1000, ReportedOutputTokens = 100
        };
        var result = await new AlbumCreator(ProcessTestSupport.Settings(), provider).CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source), new Picture(source)], null, default,
            new ProcessExecution { Interaction = new RecordingInteraction() });
        AlbumAssertions.Completed(result.Path);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(result.Path, "manifest.json")));
        Assert.Single(manifest.RootElement.GetProperty("duplicateVerification").GetProperty("groups").EnumerateArray());
        foreach (var picture in manifest.RootElement.GetProperty("pictures").EnumerateArray())
        {
            Assert.Equal("2021-04-05T06:07:08.0000000Z", picture.GetProperty("timestamp").GetString());
            var path = Path.Combine(result.Path, picture.GetProperty("originalPath").GetString()!);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(modified, File.GetLastWriteTimeUtc(path));
        }
        foreach (var request in provider.Uploads.SelectMany(batch => batch).Where(request => request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString() == "photo_analysis"))
            Assert.Contains("2021-04-05T06:07:08.0000000Z", request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
        var moved = Path.Combine(directory.Path, "Moved album");
        Directory.Move(result.Path, moved);
        Assert.All(manifest.RootElement.GetProperty("pictures").EnumerateArray(), picture =>
            Assert.True(File.Exists(Path.Combine(moved, picture.GetProperty("originalPath").GetString()!))));
    }

    [Fact]
    public async Task PauseDuringCopyReusesCompletedCopiesWithoutTheirSourcesAndKeepsTheNamingPlan()
    {
        using var directory = new TestDirectory();
        var a = directory.CreateImage("a.jpg", 64, 32);
        var b = directory.CreateImage("b.jpg", 64, 32);
        File.SetLastWriteTime(a, new DateTime(2022, 1, 2, 3, 4, 5));
        File.SetLastWriteTime(b, new DateTime(2022, 1, 2, 3, 4, 5));
        using var control = new ProcessControl();
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier());
        await Assert.ThrowsAsync<ProcessPausedException>(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(b), new Picture(a)], null, default, new ProcessExecution
            {
                Control = control,
                Progress = new InlineProgress<OperationProgress>(progress =>
                {
                    if (progress.Message.StartsWith("Copying images: 1 ", StringComparison.Ordinal)) control.Pause();
                })
            }, "holiday_"));
        var album = Path.Combine(directory.Path, "Trip");
        var firstCopy = Assert.Single(Directory.GetFiles(Path.Combine(album, "img")));
        var expected = File.ReadAllBytes(a);
        File.Delete(a);
        await creator.ResumeAsync(album, null, default);
        Assert.Equal(expected, File.ReadAllBytes(firstCopy));
        Assert.Equal(new[] { "holiday_202201020304050000.jpg", "holiday_202201020304050001.jpg" },
            Directory.GetFiles(Path.Combine(album, "img")).Select(Path.GetFileName).Order());
        AlbumAssertions.Completed(album);
    }

    [Fact]
    public async Task CancellationDuringCopyRollsBackTheAlbumAndKeepsSources()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        using var control = new ProcessControl();
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => creator.CreateWithResultAsync(directory.Path, "Trip",
            [new Picture(source), new Picture(source)], null, default, new ProcessExecution
            {
                Control = control,
                Progress = new InlineProgress<OperationProgress>(progress =>
                { if (progress.Message.StartsWith("Copying images: 1 ", StringComparison.Ordinal)) control.Cancel(); })
            }));
        Assert.False(Directory.Exists(Path.Combine(directory.Path, "Trip")));
        Assert.True(File.Exists(source));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("folder\\image_")]
    [InlineData("invalid:")]
    [InlineData("CON.")]
    public async Task PrefixValidationPreventsWritingOutsideTheImageDirectory(string prefix)
    {
        using var directory = new TestDirectory();
        Assert.NotNull(AlbumImageImporter.ValidatePrefix(prefix));
        var model = new NewAlbumViewModel { AlbumName = "Trip", ParentDirectory = directory.Path, ImagePrefix = prefix };
        Assert.True(model.HasPrefixError);
        Assert.False(model.CanCreate);
        await model.CreateAsync();
        Assert.True(model.HasError);
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory.Path));
    }
}
