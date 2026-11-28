using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Picshare.Models;
using Picshare.Services;
using Picshare.ViewModels;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class AiDuplicateResolutionStateTests
{
    [Theory]
    [InlineData("feedback")]
    [InlineData("album")]
    [InlineData("session")]
    [InlineData("database")]
    [InlineData("permission")]
    public async Task SharedCommitGuard_RejectsStaleResolutionBeforeChangingOrSavingFeedback(string change)
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var manifest = (AlbumManifest)RuntimeHelpers.GetUninitializedObject(typeof(AlbumManifest));
        var session = Session();
        var database = new ReviewerFeedbackDatabase { AlbumId = "album", ReviewerUserId = "reviewer" };
        using var gate = new SemaphoreSlim(1);
        Set(model, "_feedbackSyncGate", gate);
        Set(model, "_currentManifest", manifest);
        Set(model, "_feedbackSession", session);
        Set(model, "_feedbackDatabase", database);
        Set(model, "_canModifyFeedback", true);
        var type = typeof(MainViewModel).GetNestedType("AiFeedbackSnapshot", BindingFlags.NonPublic)!;
        var snapshot = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [manifest, session, database, JsonSerializer.Serialize(database), true], null)!;
        switch (change)
        {
            case "feedback": database.PhotoCategories["changed"] = "nice"; break;
            case "album": Set(model, "_currentManifest", RuntimeHelpers.GetUninitializedObject(typeof(AlbumManifest))); break;
            case "session": Set(model, "_feedbackSession", Session()); break;
            case "database": Set(model, "_feedbackDatabase", new ReviewerFeedbackDatabase { AlbumId = "album", ReviewerUserId = "reviewer" }); break;
            case "permission": Set(model, "_canModifyFeedback", false); break;
        }
        var invoked = false;
        Func<ReviewerFeedbackDatabase, ReviewerFeedbackDatabase> update = current => { invoked = true; return current; };
        var task = (Task)typeof(MainViewModel).GetMethod("PersistAiFeedbackAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(model, [snapshot, new[] { "a", "b" }, update, "Resolve duplicates with AI", false, CancellationToken.None])!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.False(invoked);
        Assert.Equal(1, gate.CurrentCount);
    }

    [Fact]
    public async Task NativeScope_IsDisposedWhenCancellationArrivesWhileStartingResolution()
    {
        var previous = LongRunningOperationHost.Current;
        var host = new Host();
        LongRunningOperationHost.Current = host;
        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
            var task = (ValueTask<ILongRunningOperationScope>)typeof(MainViewModel).GetMethod("BeginLongRunningOperationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(model, [LongRunningOperationKind.AiDuplicateResolution, "Resolve", "Starting", 0, 1, cancellation.Token])!;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.AsTask());
            Assert.True(host.Scope.Disposed);
        }
        finally { LongRunningOperationHost.Current = previous; }
    }

    private static ReviewerFeedbackSession Session() => new()
    {
        AlbumId = "album", ReviewerUserId = "reviewer", ReviewerStoreId = "reviewer", LocalFolderPath = "unused", State = new()
    };
    private static void Set(MainViewModel model, string field, object value) =>
        typeof(MainViewModel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, value);

    private sealed class Scope : ILongRunningOperationScope
    {
        public Guid OperationId { get; } = Guid.NewGuid();
        public bool Disposed;
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
    private sealed class Host : ILongRunningOperationHost
    {
        public Scope Scope { get; } = new();
        public ValueTask<ILongRunningOperationScope> BeginAsync(LongRunningOperationKind kind, string title, string message, int value, int maximum, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ILongRunningOperationScope>(Scope);
        public void Update(LongRunningOperationInfo operation) { }
    }
}
