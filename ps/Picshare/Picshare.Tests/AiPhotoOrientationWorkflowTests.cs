using Picshare.Services;

namespace Picshare.Tests;

public sealed class AiPhotoOrientationWorkflowTests
{
    [Fact]
    public async Task OnlyUnknownImagesAreLoaded_AndEachIsSentOnce_InConfiguredBatches()
    {
        var detector = new Detector(photos => photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList());
        var candidates = Enumerable.Range(0, 9).Select(index => new AiRotationCandidate(index.ToString(), 0, index < 2)).ToList();
        var loaded = new List<string>();
        var progress = new List<AiRotationProgress>();
        var result = await new AiPhotoOrientationWorkflow(detector, new(3, 256, SkipKnownOrientations: true)).FindRotationsAsync(candidates, (id, size, _) =>
        {
            Assert.Equal(256, size);
            loaded.Add(id);
            return Task.FromResult(Array.Empty<byte>());
        }, "Prefer the labels upright", progress.Add, default);
        Assert.Equal(Enumerable.Range(2, 7).Select(index => index.ToString()), loaded);
        Assert.Equal(new[] { 3, 3, 1 }, detector.Calls.Select(call => call.Count));
        Assert.Equal(7, result.Count);
        Assert.All(result.Values, angle => Assert.Equal(0, angle));
        Assert.Equal("Prefer the labels upright", detector.Prompt);
        Assert.Equal(7, progress.Last().CompletedImages);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 90, 270)]
    [InlineData(0, 180, 180)]
    [InlineData(0, 270, 90)]
    [InlineData(90, 90, 0)]
    [InlineData(270, 180, 90)]
    public async Task CurrentClockwiseOrientation_IsSubtractedFromTheDisplayedRotation(int current, int detected, int expected)
    {
        var detector = new Detector(_ => [new("a", detected)]);
        var result = await new AiPhotoOrientationWorkflow(detector, new()).FindRotationsAsync([new("a", current, false)],
            (_, _, _) => Task.FromResult(Array.Empty<byte>()), "", null, default);
        Assert.Equal(expected, result["a"]);
    }

    [Fact]
    public async Task DefaultTemporarilyAnalyzesEveryImage_IncludingKnownZeroAndKnownNonzero()
    {
        var detector = new Detector(_ => [new("a", 90), new("b", 90), new("c", 0)]);
        var loaded = new List<string>();
        var options = new AiDuplicateOptions();
        Assert.False(options.SkipKnownOrientations);
        var result = await new AiPhotoOrientationWorkflow(detector, options).FindRotationsAsync(
            [new("a", 0, true), new("b", 90, true), new("c", 0, false)],
            (id, _, _) => { loaded.Add(id); return Task.FromResult(Array.Empty<byte>()); }, "", null, default);
        Assert.Equal(new[] { "a", "b", "c" }, loaded);
        Assert.Equal(3, Assert.Single(detector.Calls).Count);
        Assert.Equal(270, result["a"]);
        Assert.Equal(0, result["b"]);
        Assert.Equal(0, result["c"]);
    }

    [Fact]
    public async Task KnownZeroAndKnownNonzeroOrientations_RequireNoApiOrImageWork()
    {
        var detector = new Detector(_ => throw new InvalidOperationException("Must not analyze known photos"));
        var result = await new AiPhotoOrientationWorkflow(detector, new(SkipKnownOrientations: true)).FindRotationsAsync([new("a", 0, true), new("b", 90, true)],
            (_, _, _) => throw new InvalidOperationException("Must not load known photos"), "", null, default);
        Assert.Empty(result);
        Assert.Empty(detector.Calls);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unknown")]
    [InlineData("repeated")]
    [InlineData("angle")]
    public async Task IncompleteOrInvalidProviderResults_AreRejected(string problem)
    {
        var detector = new Detector(_ => problem switch
        {
            "missing" => [new("a", 0)],
            "unknown" => [new("a", 0), new("unknown", 0)],
            "repeated" => [new("a", 0), new("a", 0)],
            _ => [new("a", 45), new("b", 0)]
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => new AiPhotoOrientationWorkflow(detector, new()).FindRotationsAsync(
            [new("a", 0, false), new("b", 0, false)], (_, _, _) => Task.FromResult(Array.Empty<byte>()), "", null, default));
    }

    [Fact]
    public async Task Cancellation_DoesNotReturnAnIncompleteRotationSet()
    {
        using var cancellation = new CancellationTokenSource();
        var detector = new Detector(photos => { cancellation.Cancel(); return photos.Select(photo => new AiPhotoOrientation(photo.Id, 0)).ToList(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AiPhotoOrientationWorkflow(detector, new()).FindRotationsAsync(
            [new("a", 0, false)], (_, _, _) => Task.FromResult(Array.Empty<byte>()), "", null, cancellation.Token));
    }

    private sealed class Detector(Func<IReadOnlyList<AiPhoto>, IReadOnlyList<AiPhotoOrientation>> analyze) : IAiOrientationDetector
    {
        public List<IReadOnlyList<AiPhoto>> Calls { get; } = [];
        public string Prompt { get; private set; } = "";
        public Task<IReadOnlyList<AiPhotoOrientation>> DetectOrientationsAsync(IReadOnlyList<AiPhoto> photos, string additionalPrompt, CancellationToken cancellationToken)
        {
            Calls.Add(photos);
            Prompt = additionalPrompt;
            return Task.FromResult(analyze(photos));
        }
    }
}
