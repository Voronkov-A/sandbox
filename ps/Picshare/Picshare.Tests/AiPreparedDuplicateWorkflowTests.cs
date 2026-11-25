using System.Text;
using Picshare.Services;

namespace Picshare.Tests;

public sealed class AiPreparedDuplicateWorkflowTests
{
    [Fact]
    public async Task OrientationIsPersistedBeforeDuplicateRequests_AndOnlyExistingGroupRepresentativesAreSent()
    {
        var stored = new Dictionary<string, int>();
        var loaded = new List<string>();
        var orientation = new OrientationDetector(photos =>
        {
            Assert.Equal(new[] { "b", "c" }, photos.Select(photo => photo.Id));
            return [new("b", 90), new("c", 0)];
        });
        var duplicate = new DuplicateDetector(photos =>
        {
            Assert.Equal(270, stored["b"]);
            Assert.True(stored.ContainsKey("c")); // Deliberately upright, not unknown.
            Assert.Equal("270", Encoding.UTF8.GetString(photos[0].JpegBytes));
            return [["b", "c"]];
        });
        var result = await new AiPreparedDuplicateWorkflow(orientation, duplicate, new()).FindDuplicatesAsync(
            [new(["a", "b"], "b"), new(["c"], "c")], [new("b", 0, false), new("c", 0, false)],
            (id, _, _) => { loaded.Add(id); return Task.FromResult(Encoding.UTF8.GetBytes(stored.GetValueOrDefault(id).ToString())); },
            (rotations, _) => { foreach (var (id, angle) in rotations) stored[id] = angle; return Task.CompletedTask; },
            "Keep different poses separate", null, null, default);
        Assert.Equal(new[] { "a", "b", "c" }, Assert.Single(result).Order());
        Assert.DoesNotContain("a", loaded);
        Assert.Equal(4, loaded.Count);
        Assert.Equal("", orientation.Prompt); // Duplicate preferences do not change the orientation rubric.
        Assert.Equal("Keep different poses separate", duplicate.Prompt);
    }

    [Fact]
    public async Task FailedDuplicateAnalysis_DoesNotLoseOrientation_AndTheRetrySkipsIt_WhenOptimizationIsEnabled()
    {
        var stored = new Dictionary<string, int>();
        var orientation = new OrientationDetector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList());
        var duplicate = new DuplicateDetector(_ => throw new HttpRequestException("Mock failure"));
        var workflow = new AiPreparedDuplicateWorkflow(orientation, duplicate, new(SkipKnownOrientations: true));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => workflow.FindDuplicatesAsync(
                [new(["a"], "a"), new(["b"], "b")],
                [new("a", stored.GetValueOrDefault("a"), stored.ContainsKey("a")), new("b", stored.GetValueOrDefault("b"), stored.ContainsKey("b"))],
                (_, _, _) => Task.FromResult(Array.Empty<byte>()),
                (rotations, _) => { foreach (var (id, value) in rotations) stored[id] = value; return Task.CompletedTask; }, "", null, null, default));
        }
        Assert.Equal(1, orientation.Calls);
        Assert.Equal(2, duplicate.Calls);
        Assert.Equal(0, stored["a"]);
        Assert.Equal(0, stored["b"]);
    }

    [Fact]
    public async Task PersistenceFailure_StopsBeforeDuplicateAnalysis()
    {
        var orientation = new OrientationDetector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList());
        var duplicate = new DuplicateDetector(_ => throw new InvalidOperationException("Must not analyze duplicates"));
        await Assert.ThrowsAsync<IOException>(() => new AiPreparedDuplicateWorkflow(orientation, duplicate, new()).FindDuplicatesAsync(
            [new(["a"], "a"), new(["b"], "b")], [new("a", 0, false), new("b", 0, false)],
            (_, _, _) => Task.FromResult(Array.Empty<byte>()), (_, _) => throw new IOException("Mock persistence failure"), "", null, null, default));
        Assert.Equal(0, duplicate.Calls);
    }

    [Fact]
    public async Task DefaultDuplicatePreparation_RechecksKnownImagesOnEveryRun_ForAgentEvaluation()
    {
        var stored = new Dictionary<string, int> { ["a"] = 90, ["b"] = 0 };
        var orientation = new OrientationDetector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, stored[photo.Id])).ToList());
        var duplicate = new DuplicateDetector(_ => []);
        var workflow = new AiPreparedDuplicateWorkflow(orientation, duplicate, new());
        var saves = 0;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await workflow.FindDuplicatesAsync([new(["a"], "a"), new(["b"], "b")],
                [new("a", stored["a"], true), new("b", stored["b"], true)],
                (_, _, _) => Task.FromResult(Array.Empty<byte>()), (rotations, _) =>
                {
                    saves++;
                    foreach (var (id, rotation) in rotations) stored[id] = rotation;
                    return Task.CompletedTask;
                }, "", null, null, default);
        }
        Assert.Equal(2, orientation.Calls);
        Assert.Equal(2, duplicate.Calls);
        Assert.Equal(2, saves);
        Assert.Equal(0, stored["a"]);
        Assert.Equal(0, stored["b"]);
    }

    [Fact]
    public async Task OrientationFailure_DoesNotPersistOrStartDuplicateAnalysis()
    {
        var orientation = new OrientationDetector(_ => throw new InvalidDataException("Mock invalid orientation"));
        var duplicate = new DuplicateDetector(_ => throw new InvalidOperationException("Must not analyze duplicates"));
        await Assert.ThrowsAsync<InvalidDataException>(() => new AiPreparedDuplicateWorkflow(orientation, duplicate, new()).FindDuplicatesAsync(
            [new(["a"], "a"), new(["b"], "b")], [new("a", 0, false), new("b", 0, false)],
            (_, _, _) => Task.FromResult(Array.Empty<byte>()), (_, _) => throw new InvalidOperationException("Must not persist"), "", null, null, default));
        Assert.Equal(0, duplicate.Calls);
    }

    [Fact]
    public async Task ExistingGroupWithoutABest_UsesOneFixedRepresentativeInBothPhases()
    {
        var orientation = new OrientationDetector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList());
        var duplicate = new DuplicateDetector(photos =>
        {
            Assert.Equal(new[] { "a", "c" }, photos.Select(photo => photo.Id));
            return [["a", "c"]];
        });
        var result = await new AiPreparedDuplicateWorkflow(orientation, duplicate, new()).FindDuplicatesAsync(
            [new(["a", "b"]), new(["c"])], [new("a", 0, false), new("c", 0, false)],
            (id, _, _) => { Assert.NotEqual("b", id); return Task.FromResult(Array.Empty<byte>()); },
            (_, _) => Task.CompletedTask, "", null, null, default);
        Assert.Equal(new[] { "a", "b", "c" }, Assert.Single(result).Order());
    }

    [Fact]
    public async Task CancellationAfterOrientationPersistence_DoesNotStartDuplicateRequests()
    {
        using var cancellation = new CancellationTokenSource();
        var stored = new Dictionary<string, int>();
        var orientation = new OrientationDetector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList());
        var duplicate = new DuplicateDetector(_ => throw new InvalidOperationException("Must not analyze duplicates"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AiPreparedDuplicateWorkflow(orientation, duplicate, new()).FindDuplicatesAsync(
            [new(["a"], "a"), new(["b"], "b")], [new("a", 0, false), new("b", 0, false)],
            (_, _, _) => Task.FromResult(Array.Empty<byte>()), (rotations, _) =>
            {
                foreach (var (id, rotation) in rotations) stored[id] = rotation;
                cancellation.Cancel();
                return Task.CompletedTask;
            }, "", null, null, cancellation.Token));
        Assert.Equal(0, duplicate.Calls);
        Assert.Equal(0, stored["a"]);
        Assert.Equal(0, stored["b"]);
    }

    private sealed class OrientationDetector(Func<IReadOnlyList<AiPhoto>, IReadOnlyList<AiPhotoOrientation>> analyze) : IAiOrientationDetector
    {
        public int Calls { get; private set; }
        public string Prompt { get; private set; } = "";
        public Task<IReadOnlyList<AiPhotoOrientation>> DetectOrientationsAsync(IReadOnlyList<AiPhoto> photos, string additionalPrompt, CancellationToken cancellationToken)
        { Calls++; Prompt = additionalPrompt; return Task.FromResult(analyze(photos)); }
    }

    private sealed class DuplicateDetector(Func<IReadOnlyList<AiPhoto>, IReadOnlyList<IReadOnlyList<string>>> analyze) : IAiDuplicateDetector
    {
        public int Calls { get; private set; }
        public string Prompt { get; private set; } = "";
        public Task<IReadOnlyList<IReadOnlyList<string>>> FindDuplicatesAsync(IReadOnlyList<AiPhoto> photos, string additionalPrompt, CancellationToken cancellationToken)
        { Calls++; Prompt = additionalPrompt; return Task.FromResult(analyze(photos)); }
    }
}
