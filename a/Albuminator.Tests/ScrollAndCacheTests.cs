using Albuminator.Services;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class ScrollAndCacheTests
{
    [Fact]
    public void FastScrollingDefersUntilSlowScrollingOrIdle()
    {
        var policy = new ScrollLoadingPolicy();
        policy.RecordInput(TimeSpan.Zero);
        Assert.True(policy.IsDeferred);
        policy.RecordScroll(80, TimeSpan.FromMilliseconds(100));
        Assert.True(policy.IsDeferred);
        policy.RecordScroll(1, TimeSpan.FromMilliseconds(210));
        Assert.False(policy.IsDeferred); // 1 DIP in 110 ms
        policy.RecordScroll(40, TimeSpan.FromMilliseconds(220));
        Assert.True(policy.IsDeferred);
        policy.ResumeIfIdle(TimeSpan.FromMilliseconds(399));
        Assert.True(policy.IsDeferred);
        policy.ResumeIfIdle(TimeSpan.FromMilliseconds(400));
        Assert.False(policy.IsDeferred);
    }

    [Fact]
    public void CacheEvictsLeastRecentlyUsedAndReleasesEachEntryExactlyOnce()
    {
        var released = new List<string>();
        var cache = new BoundedLruCache<string, string>(10, released.Add);
        cache.Set("a", "first", 5);
        cache.Set("b", "second", 5);
        Assert.True(cache.TryGet("a", out _));
        cache.Set("c", "third", 5);
        Assert.False(cache.TryGet("b", out _));
        Assert.Equal(["second"], released);
        cache.Set("a", "replacement", 5);
        Assert.Contains("first", released);
        cache.Dispose();
        cache.Dispose();
        Assert.Equal(4, released.Distinct().Count());
        Assert.Equal(4, released.Count);
        Assert.Equal(0, cache.Size);
    }

    [Fact]
    public void OversizedCacheEntriesAreReleasedWithoutExceedingTheBudget()
    {
        var released = new List<string>();
        using var cache = new BoundedLruCache<string, string>(10, released.Add);
        cache.Set("large", "large", 11);
        Assert.Equal(0, cache.Size);
        Assert.False(cache.TryGet("large", out _));
        Assert.Equal(["large"], released);
    }

    [Theory]
    [InlineData(4000, 2000, 128, 64)]
    [InlineData(200, 800, 32, 128)]
    [InlineData(40, 20, 40, 20)]
    public void ThumbnailIsSmallAndKeepsItsAspectRatio(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage(width: width, height: height);
        using var result = SKBitmap.Decode(ThumbnailDecoder.Create(path, default));
        Assert.Equal(expectedWidth, result.Width);
        Assert.Equal(expectedHeight, result.Height);
    }
}
