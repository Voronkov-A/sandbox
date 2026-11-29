using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.ViewModels;

namespace Albuminator.Tests;

public sealed class AlbumGalleryStoreTests
{
    [Fact]
    public async Task CaptureSortUsesKnownOffsetsAndKeepsUnknownTimesSeparate()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, groupSize: 0);
        var manifest = GalleryTestAlbum.Manifest(album);
        string?[] timestamps = ["2026-01-01T10:00:00+09:00", "2026-01-01T03:00:00Z", "2026-01-01T02:00:00", null, "invalid"];
        for (var index = 0; index < timestamps.Length; index++) manifest["pictures"]![index]!["timestamp"] = timestamps[index];
        File.WriteAllText(Path.Combine(album, "manifest.json"), manifest.ToJsonString());
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album)) { Sort = GallerySort.CaptureTime };
        Assert.Equal(["p0", "p1", "p2", "p4", "p3"], model.VisibleItems.Select(item => item.Best.Id));
    }

    [Theory]
    [InlineData("nullPicture")]
    [InlineData("duplicateIdentity")]
    [InlineData("rotation")]
    [InlineData("missingGroupMembers")]
    public async Task RejectsMalformedManifestRecordsWithAnActionableError(string problem)
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var manifest = GalleryTestAlbum.Manifest(album);
        switch (problem)
        {
            case "nullPicture": manifest["pictures"]![0] = null; break;
            case "duplicateIdentity": manifest["pictures"]![0]!["id"] = "p1"; break;
            case "rotation": manifest["pictures"]![0]!["relativeRotation"] = 42; break;
            case "missingGroupMembers": manifest["duplicateVerification"]!["groups"]![0]!["pictureIds"] = null; break;
        }
        File.WriteAllText(Path.Combine(album, "manifest.json"), manifest.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => AlbumGalleryStore.OpenAsync(album));
    }
    [Fact]
    public async Task FilenameOrderedIdsSurviveSortingAndFiltersAndGroupsUseTheWinner()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var store = await AlbumGalleryStore.OpenAsync(album);
        var group = Assert.Single(store.Items, item => item.Photos.Length > 1);
        Assert.Equal("p2", group.Best.Id);
        Assert.Equal("0002", group.Best.ImageId); Assert.Equal(2, group.DuplicateCount);
        var model = new AlbumGalleryViewModel(store);
        Assert.Equal("p2", model.VisibleItems[0].Best.Id);
        model.Sort = GallerySort.Quality;
        Assert.Equal("p3", model.VisibleItems[0].Best.Id);
        Assert.Equal("0001", model.VisibleItems[0].Best.ImageId);
        model.Sort = GallerySort.ImageId;
        Assert.Equal(["0000", "0001", "0002"], model.VisibleItems.Select(item => item.Best.ImageId));
        model.SetFilter("mainSubject", "temple");
        Assert.Equal(["p4", "p2"], model.VisibleItems.Select(item => item.Best.Id));
        model.SetFilter("conditions", "sunny"); Assert.Empty(model.VisibleItems);
        model.ClearFilters(); Assert.Equal(3, model.VisibleItems.Length);
        model.Open(group.Photos[1]); Assert.Equal(group.Id, model.CurrentItem!.Id);
        model.Navigate(1); // Current group is last in ID order: no wrapping.
        Assert.Equal(group.Photos[1].Id, model.CurrentPhoto!.Id);
    }

    [Fact]
    public async Task BestAndDetachPersistAllLiveMembershipsWithoutChangingFilesOrAccounting()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var images = Directory.GetFiles(Path.Combine(album, "img")).ToDictionary(path => path, File.ReadAllBytes);
        var before = GalleryTestAlbum.Manifest(album);
        var store = await AlbumGalleryStore.OpenAsync(album);
        await store.EditGroupAsync("p1", true);
        Assert.Equal("p0", GalleryTestAlbum.Manifest(album)["duplicateVerification"]!["groups"]![0]!["representativePictureId"]!.GetValue<string>());
        store = await AlbumGalleryStore.OpenAsync(album);
        var group = Assert.Single(store.Items, item => item.Photos.Length > 1);
        Assert.Equal("p1", group.Best.Id); Assert.Equal(0, group.VarietyRank);
        await store.EditGroupAsync("p1", false);
        store = await AlbumGalleryStore.OpenAsync(album);
        Assert.Equal(4, store.Items.Length);
        Assert.Single(store.Items, item => item.Best.Id == "p1" && item.Photos.Length == 1);
        group = Assert.Single(store.Items, item => item.Photos.Length > 1);
        Assert.Equal(["p2", "p0"], group.Photos.Select(photo => photo.Id));
        var after = GalleryTestAlbum.Manifest(album);
        Assert.True(JsonNode.DeepEquals(before["aiSpending"], after["aiSpending"]));
        Assert.True(JsonNode.DeepEquals(before["duplicateCandidateGroups"], after["duplicateCandidateGroups"]));
        Assert.Equal("Keep me", after["futureField"]!.GetValue<string>());
        var ranks = after["globalRanking"]!.Deserialize<GlobalRankingResult>(GalleryTestAlbum.Json)!;
        Assert.Equal(Enumerable.Range(0, 4), ranks.Items.Select(item => item.VarietyRank).Order());
        Assert.Equal(Enumerable.Range(0, 4), ranks.Items.Select(item => item.TournamentRank).Order());
        Assert.Equal(5, ranks.Items.SelectMany(item => item.PictureIds).Distinct().Count());
        var verification = after["duplicateVerification"]!.Deserialize<DuplicateVerificationResult>(GalleryTestAlbum.Json)!;
        Assert.Contains("p1", verification.SingletonPictureIds);
        Assert.DoesNotContain("p1", Assert.Single(verification.Groups).PictureIds);
        Assert.All(after["pictures"]!.AsArray(), picture => Assert.Matches("^[0-9]{4}$", picture!["imageId"]!.GetValue<string>()));
        foreach (var pair in images) Assert.Equal(pair.Value, File.ReadAllBytes(pair.Key));
        Assert.False(File.Exists(Path.Combine(album, "process", "gallery-edit.json")));
        await store.EditGroupAsync("p0", false);
        Assert.All((await AlbumGalleryStore.OpenAsync(album)).Items, item => Assert.Single(item.Photos));
        Assert.Empty(GalleryTestAlbum.Manifest(album)["bestPictureSelection"]!["groups"]!.AsArray());
    }

    [Fact]
    public async Task RefusesStaleEditsAndCancellationBeforeCommitLeavesManifestIntact()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var first = await AlbumGalleryStore.OpenAsync(album); var stale = await AlbumGalleryStore.OpenAsync(album);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        var before = File.ReadAllBytes(Path.Combine(album, "manifest.json"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.EditGroupAsync("p1", true, canceled.Token));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(album, "manifest.json")));
        await first.EditGroupAsync("p1", true);
        await Assert.ThrowsAsync<IOException>(() => stale.EditGroupAsync("p0", true));
        Assert.Equal("p1", Assert.Single((await AlbumGalleryStore.OpenAsync(album)).Items, item => item.Photos.Length > 1).Best.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedManifestEditsRecoverIdempotently(bool alreadyCommitted)
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var path = Path.Combine(album, "manifest.json"); var before = File.ReadAllBytes(path);
        var edited = GalleryTestAlbum.Manifest(album); edited["futureField"] = "Recovered";
        var process = Path.Combine(album, "process"); Directory.CreateDirectory(process);
        File.WriteAllText(Path.Combine(process, "gallery-edit.json"), JsonSerializer.Serialize(new
        { before = Convert.ToHexString(SHA256.HashData(before)), manifest = edited }, GalleryTestAlbum.Json));
        if (alreadyCommitted) File.WriteAllText(path, edited.ToJsonString());
        await AlbumGalleryStore.OpenAsync(album);
        Assert.Equal("Recovered", GalleryTestAlbum.Manifest(album)["futureField"]!.GetValue<string>());
        Assert.False(File.Exists(Path.Combine(process, "gallery-edit.json")));
    }

    [Theory]
    [InlineData("../secret.jpg")]
    [InlineData("img/../../secret.jpg")]
    [InlineData("C:/private/photo.jpg")]
    public async Task RejectsPathsOutsideOwnedImages(string path)
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var manifest = GalleryTestAlbum.Manifest(album); manifest["pictures"]![0]!["originalPath"] = path;
        File.WriteAllText(Path.Combine(album, "manifest.json"), manifest.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => AlbumGalleryStore.OpenAsync(album));
    }
}
