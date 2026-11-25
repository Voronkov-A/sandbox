using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Picshare.Models;
using Picshare.Services;
using Picshare.ViewModels;

namespace Picshare.Tests;

public sealed class PhotoOrientationPersistenceTests
{
    [Fact]
    public async Task IntentionalZero_IsPersistedAndRoundTrips_WhileAnUntouchedPhotoRemainsUnknown()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-orientation-state-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ReviewerFeedbackService(root);
            var session = new ReviewerFeedbackSession
            {
                AlbumId = "album", ReviewerUserId = "reviewer", ReviewerStoreId = "reviewer", LocalFolderPath = root,
                State = new ReviewerFeedbackLocalState()
            };
            var database = new ReviewerFeedbackDatabase { AlbumId = "album", ReviewerUserId = "reviewer" };
            foreach (var angle in new[] { 90, 180, 270, 360 })
                await service.SaveLocalPhotoRotationAsync(session, database, "a", angle, default);
            Assert.True(database.PhotoRotations.ContainsKey("a"));
            Assert.Equal(0, database.PhotoRotations["a"]);
            Assert.False(database.PhotoRotations.ContainsKey("b"));
            var reloaded = JsonSerializer.Deserialize<ReviewerFeedbackDatabase>(await File.ReadAllTextAsync(Path.Combine(root, "feedback.json")),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.True(reloaded.PhotoRotations.ContainsKey("a"));
            Assert.Equal(0, reloaded.PhotoRotations["a"]);
            Assert.False(reloaded.PhotoRotations.ContainsKey("b"));
            Assert.True(session.State.LocalDirty);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void UndoRegion_DistinguishesUnknownFromZero_ButUndoingARotationKeepsZeroKnown()
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var database = new ReviewerFeedbackDatabase { AlbumId = "album", ReviewerUserId = "reviewer" };
        database.PhotoRotations["a"] = 0;
        typeof(MainViewModel).GetField("_feedbackDatabase", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, database);
        var capture = typeof(MainViewModel).GetMethod("CaptureFeedbackUndoRegion", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var restore = typeof(MainViewModel).GetMethod("RestoreFeedbackUndoRegion", BindingFlags.NonPublic | BindingFlags.Static)!;
        var equal = typeof(MainViewModel).GetMethod("AreFeedbackUndoRegionsEqual", BindingFlags.NonPublic | BindingFlags.Static)!;
        var before = capture.Invoke(model, [new[] { "a", "b" }])!;
        database.PhotoRotations["b"] = 0;
        var after = capture.Invoke(model, [new[] { "a", "b" }])!;
        Assert.False((bool)equal.Invoke(null, [before, after])!);
        restore.Invoke(null, [database, before]);
        Assert.True(database.PhotoRotations.ContainsKey("a"));
        Assert.Equal(0, database.PhotoRotations["a"]);
        Assert.True(database.PhotoRotations.ContainsKey("b"));
        Assert.Equal(0, database.PhotoRotations["b"]);
        restore.Invoke(null, [database, after]);
        Assert.True(database.PhotoRotations.ContainsKey("b"));
        Assert.Equal(0, database.PhotoRotations["b"]);
    }
}
