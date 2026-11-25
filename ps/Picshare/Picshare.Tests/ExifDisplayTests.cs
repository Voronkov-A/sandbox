using Avalonia.Media.Imaging;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Picshare.Services;
using SkiaSharp;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class ExifDisplayTests
{
    static ExifDisplayTests() => TestRenderingPlatform.EnsureInitialized();

    public static IEnumerable<object[]> OrientationsAndPaths() =>
        Enumerable.Range(0, 9).SelectMany(orientation => new[] { "original", "displayCached", "displayUncached", "detailed", "fast" }
            .Select(path => new object[] { orientation, path }));

    [Theory]
    [MemberData(nameof(OrientationsAndPaths))]
    public async Task DisplayPaths_ApplyExifOnce_AndKeepOriginalDownloadBytes(int orientation, string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-exif-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var bytes = ExifImageFixture.Jpeg(orientation == 0 ? null : orientation);
        var source = Path.Combine(root, "source.jpg");
        await File.WriteAllBytesAsync(source, bytes);
        var cache = new ImageCacheService(root);
        if (path == "displayUncached") cache.Limits = cache.Limits with
        {
            OriginalImageMemoryBytes = 0, OriginalImageBitmapMemoryBytes = 0, OriginalImageDiskBytes = 0
        };
        using var client = new HttpClient(new NoNetworkHandler());
        try
        {
            using var lease = path switch
            {
                "original" => await cache.LoadOriginalBitmapAsync("album", "photo-full.jpg", source, client, default),
                "fast" => (await cache.LoadFastThumbnailBitmapAsync("album", "photo", source, client, AlbumImageCacheReadMode.Eager, default)).Bitmap,
                "detailed" => (await cache.LoadDetailedThumbnailBitmapAsync("album", "photo", "photo-full.jpg", source, client,
                    30, 20, AlbumImageCacheReadMode.Eager, AlbumImageCacheReadMode.Eager, default)).Bitmap,
                _ => await cache.LoadDisplayBitmapAsync("album", "photo-full.jpg", source, client, 30, 20, default)
            };
            if (path == "original")
            {
                Assert.Equal(new PixelSize(80, 40), lease.Bitmap.PixelSize); // Original pixels are never transformed on the CPU.
                Assert.Equal(orientation == 0 ? 1 : orientation, lease.ExifOrientation);
                using var encodedPixels = ReadPixels(lease.Bitmap);
                ExifImageFixture.AssertCorners(encodedPixels, 1);
                using var cached = await cache.LoadOriginalBitmapAsync("album", "photo-full.jpg", source, client, AlbumImageCacheReadMode.Lookup, default);
                Assert.Equal(lease.ExifOrientation, cached.ExifOrientation);
                Assert.Same(lease.Bitmap, cached.Bitmap);
            }
            else Assert.Equal(1, lease.ExifOrientation);
            using var pixels = ReadDisplayedPixels(lease.Bitmap, lease.ExifOrientation, 0);
            var swap = orientation >= 5;
            var nativeSize = path is "original" or "fast";
            Assert.Equal(swap ? (nativeSize ? 40 : 10) : (nativeSize ? 80 : 30), pixels.Width);
            Assert.Equal(swap ? (nativeSize ? 80 : 20) : (nativeSize ? 40 : 15), pixels.Height);
            ExifImageFixture.AssertCorners(pixels, orientation);
            using var download = new MemoryStream();
            await cache.CopyOriginalToAsync("album", "photo-full.jpg", source, client, download, default);
            Assert.Equal(bytes, download.ToArray());
        }
        finally
        {
            await cache.ClearAlbumAsync("album");
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void UploadPreview_AppliesExif_AndLeavesTheSourceOpen()
    {
        using var source = new MemoryStream(ExifImageFixture.Jpeg(6));
        using var preview = PhotoImageDecoder.DecodeForDisplay(source, 96, int.MaxValue, default);
        using var pixels = ReadPixels(preview);
        Assert.Equal(40, pixels.Width);
        Assert.Equal(80, pixels.Height);
        ExifImageFixture.AssertCorners(pixels, 6);
        Assert.True(source.CanRead);
    }

    [Fact]
    public void DisplayDecode_RejectsCancelledAndInvalidWork_WithoutDisposingTheSource()
    {
        using var source = new MemoryStream([1, 2, 3]);
        Assert.Throws<InvalidOperationException>(() => PhotoImageDecoder.DecodeForDisplay(source, 96, 96, default));
        Assert.True(source.CanRead);
        using var image = new MemoryStream(ExifImageFixture.Jpeg(6));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PhotoImageDecoder.DecodeForDisplay(image, 96, 96, cancellation.Token));
        Assert.True(image.CanRead);
    }

    internal static SKBitmap ReadPixels(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return SKBitmap.Decode(stream.ToArray());
    }

    internal static SKBitmap ReadDisplayedPixels(Bitmap bitmap, int orientation, int rotation)
    {
        var swap = PhotoDisplayTransform.SwapsAxes(orientation, rotation);
        var size = bitmap.PixelSize;
        var displayed = swap ? new PixelSize(size.Height, size.Width) : size;
        var image = new Image
        {
            Source = bitmap, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill,
            RenderTransformOrigin = RelativePoint.Center, RenderTransform = PhotoDisplayTransform.Create(orientation, rotation)
        };
        var host = new Canvas { Width = displayed.Width, Height = displayed.Height };
        Canvas.SetLeft(image, (displayed.Width - size.Width) / 2d);
        Canvas.SetTop(image, (displayed.Height - size.Height) / 2d);
        host.Children.Add(image);
        host.Measure(new Size(displayed.Width, displayed.Height));
        host.Arrange(new Rect(0, 0, displayed.Width, displayed.Height));
        using var target = new RenderTargetBitmap(displayed, new Vector(96, 96));
        target.Render(host);
        return ReadPixels(target);
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new InvalidOperationException("Image fixtures must use local files only.");
    }
}
