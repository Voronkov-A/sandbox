using Albuminator.Services;
using Albuminator.ViewModels;
using Albuminator.Models;
using System.Text.Json;

namespace Albuminator.Tests;

public sealed class AlbumCreationTests
{
    [Fact]
    public async Task CreatesAnAnalysisManifestAndLeavesSourcePicturesUntouched()
    {
        using var directory = new TestDirectory();
        var photo = directory.CreateImage();
        var original = File.ReadAllBytes(photo);
        var model = new NewAlbumViewModel(new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier())) { AlbumName = "Summer 2026", ParentDirectory = directory.Path };
        model.AddPictures([photo]);

        await model.CreateAsync();

        var album = System.IO.Path.Combine(directory.Path, "Summer 2026");
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(album, "manifest.json")));
        var picture = Assert.Single(manifest.RootElement.GetProperty("pictures").EnumerateArray());
        Assert.Equal("picture-0", picture.GetProperty("id").GetString());
        Assert.Empty(manifest.RootElement.GetProperty("duplicateCandidateGroups").EnumerateArray());
        Assert.StartsWith("img/img_", picture.GetProperty("originalPath").GetString());
        Assert.Equal(original, File.ReadAllBytes(System.IO.Path.Combine(album, picture.GetProperty("originalPath").GetString()!)));
        Assert.Equal("Mock title 0", picture.GetProperty("title").GetString());
        Assert.Equal("Mock description 0", picture.GetProperty("description").GetString());
        Assert.Equal("", picture.GetProperty("interestingDetails").GetString());
        Assert.Equal("Mock photography analysis", picture.GetProperty("photographyAnalysis").GetString());
        Assert.Equal(0, picture.GetProperty("relativeRotation").GetInt32());
        Assert.Equal(0, picture.GetProperty("originalRotation").GetInt32());
        Assert.False(picture.GetProperty("originalMirrored").GetBoolean());
        Assert.Equal(JsonValueKind.Null, picture.GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Null, picture.GetProperty("timestamp").ValueKind);
        Assert.False(picture.TryGetProperty("rotation", out _));
        AlbumAssertions.Completed(album);
        Assert.Equal(original, File.ReadAllBytes(photo));
        Assert.False(model.IsBusy);
        Assert.False(model.HasError);
        Assert.Contains(album, model.Status);
        Assert.Empty(Directory.GetDirectories(directory.Path, ".albuminator-*"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusesExistingDirectoryEvenWhenEmpty(bool withManifest)
    {
        using var directory = new TestDirectory();
        var album = System.IO.Path.Combine(directory.Path, "Existing");
        Directory.CreateDirectory(album);
        var manifest = System.IO.Path.Combine(album, "manifest.json");
        if (withManifest) await File.WriteAllTextAsync(manifest, "keep this");

        await Assert.ThrowsAsync<IOException>(() => new AlbumCreator().CreateAsync(directory.Path, "Existing", default));

        if (withManifest) Assert.Equal("keep this", await File.ReadAllTextAsync(manifest));
        else Assert.Empty(Directory.EnumerateFileSystemEntries(album));
    }

    [Fact]
    public async Task CompetingCreationsProduceOneAlbumAndDoNotLeaveStagingDirectories()
    {
        using var directory = new TestDirectory();
        var creator = new AlbumCreator();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try { await creator.CreateAsync(directory.Path, "Same name", default); return true; }
            catch (IOException) { return false; }
        }));
        Assert.Single(results, success => success);
        Assert.Single(Directory.GetDirectories(directory.Path));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(directory.Path, "Same name", "manifest.json")));
        Assert.Empty(manifest.RootElement.GetProperty("pictures").EnumerateArray());
    }

    [Fact]
    public async Task CanceledCreationWritesNothing()
    {
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AlbumCreator().CreateAsync(directory.Path, "Canceled", cancellation.Token));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData("folder\\escape")]
    [InlineData("CON.jpg")]
    [InlineData("LPT1")]
    [InlineData("bad:")]
    [InlineData("trailing.")]
    [InlineData(" trailing")]
    public async Task InvalidNameCannotWriteOutsideTheParent(string name)
    {
        using var directory = new TestDirectory();
        Assert.NotNull(AlbumCreator.ValidateName(name));
        await Assert.ThrowsAsync<ArgumentException>(() => new AlbumCreator().CreateAsync(directory.Path, name, default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory.Path));
    }

    [Fact]
    public async Task MissingParentAndExistingFileAreReportedWithoutBusyStateGettingStuck()
    {
        using var directory = new TestDirectory();
        var model = new NewAlbumViewModel { AlbumName = "Album", ParentDirectory = System.IO.Path.Combine(directory.Path, "missing") };
        await model.CreateAsync();
        Assert.True(model.HasError);
        Assert.False(model.IsBusy);
        model.ParentDirectory = directory.Path;
        await File.WriteAllTextAsync(System.IO.Path.Combine(directory.Path, "Album"), "keep this");
        await model.CreateAsync();
        Assert.True(model.HasError);
        Assert.False(model.IsBusy);
        Assert.Equal("keep this", await File.ReadAllTextAsync(System.IO.Path.Combine(directory.Path, "Album")));
    }

    [Fact]
    public async Task StreamsEachReportBeforeRequestingTheNextAndHandles3000Pictures()
    {
        using var directory = new TestDirectory();
        var checks = 0;
        var analyzer = new FakePhotoAnalyzer(async (index, staging, _) =>
        {
            if (index is 1 or 1500 or 2999)
            {
                using var previous = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(staging, "analyses", $"picture-{index - 1}.json")));
                Assert.Equal($"Mock description {index - 1}", previous.RootElement.GetProperty("description").GetString());
                Assert.False(File.Exists(System.IO.Path.Combine(staging, "analyses", $"picture-{index}.json")));
                checks++;
            }
        });
        var source = directory.CreateImage(width: 32, height: 16);
        var pictures = Enumerable.Range(0, 3000).Select(_ => new Picture(source)).ToArray();
        var album = await new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).CreateAsync(directory.Path, "Streaming", pictures, null, default);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(album, "manifest.json")));
        Assert.Equal(3000, manifest.RootElement.GetProperty("pictures").GetArrayLength());
        Assert.Equal(3000, Directory.GetFiles(System.IO.Path.Combine(album, "img")).Length);
        Assert.EndsWith("2999.jpg", manifest.RootElement.GetProperty("pictures")[2999].GetProperty("originalPath").GetString());
        Assert.Equal(3, checks);
        AlbumAssertions.Completed(album);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureOrCancellationAfterAPartialReportDoesNotCommitAnAlbum(bool cancel)
    {
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        var analyzer = new FakePhotoAnalyzer((index, _, token) =>
        {
            if (index == 1)
            {
                if (cancel) { cancellation.Cancel(); token.ThrowIfCancellationRequested(); }
                throw new PhotoAnalysisException("Mock analysis failed.");
            }
            return Task.CompletedTask;
        });
        var source = directory.CreateImage(width: 32, height: 16);
        var pictures = new[] { new Picture(source), new Picture(source) };
        var task = new AlbumCreator(analyzer, new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()).CreateAsync(directory.Path, "Incomplete", pictures, null, cancellation.Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        else await Assert.ThrowsAsync<PhotoAnalysisException>(() => task);
        if (cancel) Assert.Empty(Directory.GetDirectories(directory.Path));
        else AlbumAssertions.Interrupted(System.IO.Path.Combine(directory.Path, "Incomplete"));
    }

    [Fact]
    public void AddsAndRemovesThousandsOfPicturesInBatchesWithoutDuplicates()
    {
        var model = new NewAlbumViewModel();
        var changes = 0;
        model.Pictures.CollectionChanged += (_, _) => changes++;
        var paths = Enumerable.Range(0, 3000).Select(i => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"photo-{i}.jpg")).ToArray();
        model.AddPictures(paths.Concat(paths));
        Assert.Equal(3000, model.Pictures.Count);
        Assert.Equal(1, changes);
        model.RemovePictures(model.Pictures.Where((_, i) => i % 2 == 0));
        Assert.Equal(1500, model.Pictures.Count);
        Assert.Equal(2, changes);
        model.AddPictures(paths);
        Assert.Equal(3000, model.Pictures.Count);
    }
}
