using System.Text.Json;
using Picshare.Models;
using Picshare.Services;

namespace Picshare.Tests;

public sealed class AiDuplicateResolutionFeedbackMergerTests
{
    [Fact]
    public async Task MarksOnlyTheRequestedBest_PreservesAllOtherFeedback_AndPersistsLocally()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-ai-resolution-feedback", Guid.NewGuid().ToString("N"));
        try
        {
            var current = Database();
            var before = JsonSerializer.Serialize(current);
            var updated = AiDuplicateResolutionFeedbackMerger.MarkBest(current, new("selected", ["a", "b"]), "b");
            Assert.Equal(before, JsonSerializer.Serialize(current));
            Assert.Equal("b", updated.DuplicateGroups[0].BestPhotoId);
            Assert.Equal("x", updated.DuplicateGroups[1].BestPhotoId);
            Assert.Equal(current.PhotoCategories, updated.PhotoCategories);
            Assert.Equal(current.PhotoRotations, updated.PhotoRotations);
            Assert.Equal(current.PhotoScores, updated.PhotoScores);
            Assert.Equal(current.BookmarkPhotoId, updated.BookmarkPhotoId);
            var session = new ReviewerFeedbackSession { AlbumId = "album", ReviewerUserId = "reviewer", ReviewerStoreId = "reviewer", LocalFolderPath = root, State = new() };
            await new ReviewerFeedbackService(root).RestoreLocalDatabaseAsync(session, updated, default);
            var reloaded = JsonSerializer.Deserialize<ReviewerFeedbackDatabase>(await File.ReadAllTextAsync(Path.Combine(root, "feedback.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal("b", reloaded.DuplicateGroups[0].BestPhotoId);
            Assert.True(session.State.LocalDirty);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("unknown-winner")]
    [InlineData("already-best")]
    [InlineData("frozen")]
    [InlineData("changed-members")]
    [InlineData("missing-group")]
    public void StaleOrInvalidResults_AreRejectedWithoutMutatingFeedback(string kind)
    {
        var current = Database();
        if (kind == "already-best") current.DuplicateGroups[0].BestPhotoId = "a";
        if (kind == "frozen") current.FrozenPhotoIds.Add("b");
        if (kind == "changed-members") current.DuplicateGroups[0].PhotoIds.Add("c");
        if (kind == "missing-group") current.DuplicateGroups.RemoveAt(0);
        var before = JsonSerializer.Serialize(current);
        Assert.Throws<InvalidOperationException>(() => AiDuplicateResolutionFeedbackMerger.MarkBest(current, new("selected", ["a", "b"]), kind == "unknown-winner" ? "x" : "a"));
        Assert.Equal(before, JsonSerializer.Serialize(current));
    }

    private static ReviewerFeedbackDatabase Database() => new()
    {
        AlbumId = "album", ReviewerUserId = "reviewer", BookmarkPhotoId = "x",
        DuplicateGroups = [new() { Id = "selected", PhotoIds = ["a", "b"] }, new() { Id = "untouched", PhotoIds = ["x", "y"], BestPhotoId = "x" }],
        PhotoCategories = new() { ["a"] = "nice", ["b"] = "nice", ["x"] = "ok" },
        PhotoRotations = new() { ["b"] = 90 }, PhotoScores = new() { ["a"] = 3 }
    };
}
