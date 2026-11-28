using Picshare.Services;

namespace Picshare.Tests;

public sealed class AiDuplicateResolutionWorkflowTests
{
    [Fact]
    public async Task RollingBatches_ConsumeAlbumOrder_CarryOnlyWinner_AndLoadEachPhotoOnce()
    {
        var loaded = new List<string>();
        var saved = new List<AiResolvedDuplicateGroup>();
        var progress = new List<AiDuplicateResolutionProgress>();
        var selector = new Selector(photos => photos.MaxBy(photo => photo.Id, StringComparer.Ordinal)!.Id);
        var result = await new AiDuplicateResolutionWorkflow(selector, new(3, 768), random: new Random(42)).ResolveAsync(
            [new("group", ["a", "b", "c", "d", "e", "f", "g", "h"])],
            (id, size, token) => { Assert.Equal(768, size); loaded.Add(id); return Task.FromResult(new byte[] { (byte)id[0] }); },
            ["focus", "light"], "Prefer clear waves", (group, _) => { saved.Add(group); return Task.CompletedTask; }, progress.Add, default);
        Assert.Equal(new[] { "a", "b", "c", "d", "e", "f", "g", "h" }, loaded);
        Assert.Equal(4, selector.Batches.Count);
        Assert.Equal(new[] { "a", "b", "c" }, selector.Batches[0].Select(photo => photo.Id).Order());
        Assert.Equal(new[] { "c", "d", "e" }, selector.Batches[1].Select(photo => photo.Id).Order());
        Assert.Equal(new[] { "e", "f", "g" }, selector.Batches[2].Select(photo => photo.Id).Order());
        Assert.Equal(new[] { "g", "h" }, selector.Batches[3].Select(photo => photo.Id).Order());
        Assert.Same(selector.Batches[0].Single(photo => photo.Id == "c"), selector.Batches[1].Single(photo => photo.Id == "c"));
        Assert.All(selector.Criteria, criteria => Assert.Equal(new[] { "focus", "light" }, criteria));
        Assert.All(selector.Prompts, prompt => Assert.Equal("Prefer clear waves", prompt));
        Assert.Equal([new AiResolvedDuplicateGroup("group", "h")], result);
        Assert.Equal(result, saved);
        Assert.Equal(4, progress[^1].CompletedBatches);
        Assert.Equal(4, progress[^1].TotalBatches);
    }

    [Theory]
    [InlineData(2, 7)]
    [InlineData(3, 4)]
    [InlineData(5, 2)]
    [InlineData(50, 1)]
    public async Task DialogBatchSizes_RespectCapacityAndProcessTheFinalShortBatch(int size, int requests)
    {
        var selector = new Selector(photos => photos[0].Id);
        var result = await new AiDuplicateResolutionWorkflow(selector, new(size)).ResolveAsync(
            [new("group", Enumerable.Range(0, 8).Select(index => index.ToString()).ToArray())], Load, [], "", Save, null, default);
        Assert.Single(result);
        Assert.Equal(requests, selector.Batches.Count);
        Assert.All(selector.Batches, batch => Assert.InRange(batch.Length, 2, size));
    }

    [Fact]
    public async Task SinglesAndGroupsWithKnownBest_AreSkippedWithoutLoadingOrRequests()
    {
        var selector = new Selector(_ => throw new Exception("Should skip"));
        var results = await new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync(
            [new("single", ["a"]), new("best", ["b", "c"], "c")],
            (_, _, _) => throw new Exception("Should not load"), [], "", (_, _) => throw new Exception("Should not save"), null, default);
        Assert.Empty(results);
        Assert.Empty(selector.Batches);
    }

    [Fact]
    public async Task FailedGroup_DoesNotSaveAnIntermediateWinner_AndEarlierCompletedGroupsRemainSaved()
    {
        var saved = new List<AiResolvedDuplicateGroup>();
        var calls = 0;
        var selector = new Selector(photos => ++calls == 3 ? throw new IOException("fake failure") : photos[0].Id);
        await Assert.ThrowsAsync<IOException>(() => new AiDuplicateResolutionWorkflow(selector, new(2)).ResolveAsync(
            [new("completed", ["a", "b"]), new("failed", ["c", "d", "e"])], Load, [], "",
            (group, _) => { saved.Add(group); return Task.CompletedTask; }, null, default));
        Assert.Equal("completed", Assert.Single(saved).GroupId);
    }

    [Fact]
    public async Task CancellationAfterProviderCompletion_DoesNotSaveItsResult()
    {
        using var cancellation = new CancellationTokenSource();
        var selector = new Selector(photos => { cancellation.Cancel(); return photos[0].Id; });
        var saved = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync(
            [new("group", ["a", "b"])], Load, [], "", (_, _) => { saved = true; return Task.CompletedTask; }, null, cancellation.Token));
        Assert.False(saved);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("")]
    public async Task InvalidWinner_IsRejectedBeforePersistence(string winner)
    {
        var selector = new Selector(_ => winner);
        await Assert.ThrowsAsync<InvalidDataException>(() => new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync(
            [new("group", ["a", "b"])], Load, [], "", (_, _) => throw new Exception("Must not save"), null, default));
    }

    [Fact]
    public async Task PersistenceFailure_StopsBeforeTheNextGroup()
    {
        var selector = new Selector(photos => photos[0].Id);
        await Assert.ThrowsAsync<IOException>(() => new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync(
            [new("first", ["a", "b"]), new("next", ["c", "d"])], Load, [], "", (_, _) => throw new IOException("fake write failure"), null, default));
        Assert.Single(selector.Batches);
    }

    [Fact]
    public async Task InvalidPlansAndOptions_AreRejectedWithoutProviderRequests()
    {
        var selector = new Selector(_ => throw new Exception("No requests"));
        foreach (var groups in new AiDuplicateResolutionGroup[][]
        {
            [new("same", ["a", "b"]), new("same", ["c", "d"])],
            [new("g1", ["a", "b"]), new("g2", ["b", "c"])],
            [new("", ["a", "b"])], [new("group", ["a", "a"])], [new("group", ["a", " "])]
        })
            await Assert.ThrowsAsync<ArgumentException>(() => new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync(groups, Load, [], "", Save, null, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new AiDuplicateResolutionWorkflow(selector, new(1)).ResolveAsync([], Load, [], "", Save, null, default));
        await Assert.ThrowsAsync<ArgumentException>(() => new AiDuplicateResolutionWorkflow(selector, new()).ResolveAsync([], Load, ["unknown"], "", Save, null, default));
        Assert.Empty(selector.Batches);
    }

    private static Task<byte[]> Load(string id, int size, CancellationToken token) => Task.FromResult(new byte[] { 1 });
    private static Task Save(AiResolvedDuplicateGroup result, CancellationToken token) => Task.CompletedTask;

    private sealed class Selector(Func<IReadOnlyList<AiPhoto>, string> select) : IAiBestPhotoSelector
    {
        public List<AiPhoto[]> Batches { get; } = [];
        public List<string[]> Criteria { get; } = [];
        public List<string> Prompts { get; } = [];
        public Task<string> SelectBestAsync(IReadOnlyList<AiPhoto> photos, IReadOnlyList<string> criteria, string prompt, CancellationToken token)
        {
            Batches.Add(photos.ToArray());
            Criteria.Add(criteria.ToArray());
            Prompts.Add(prompt);
            return Task.FromResult(select(photos));
        }
    }
}
