using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;
using SkiaSharp;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class PhotoViewerResolutionTests
{
    static PhotoViewerResolutionTests() => TestRenderingPlatform.EnsureInitialized();

    [Theory]
    [InlineData(800, 400, 300, 300, 1, 0, 300, 150)]
    [InlineData(800, 400, 100, 300, 6, 0, 200, 100)]
    [InlineData(800, 400, 100, 300, 6, 90, 100, 50)]
    [InlineData(800, 400, 2000, 3000, 1, 0, 800, 400)]
    [InlineData(403, 807, 150, 300, 1, 0, 152, 303)]
    [InlineData(3888, 5184, 2000, 3000, 1, 0, 2430, 3240)]
    public void NativeDecode_CoversFittedSize_PreservesExifAndSourceDimensions(
        int width, int height, int viewportWidth, int viewportHeight, int orientation, int rotation, int expectedWidth, int expectedHeight)
    {
        using var source = new MemoryStream(Image(width, height, orientation));
        var decoded = PhotoImageDecoder.DecodeViewer(source, new PixelSize(viewportWidth, viewportHeight), rotation, false, default);
        using var bitmap = decoded.Bitmap;
        Assert.Equal(new PixelSize(expectedWidth, expectedHeight), bitmap.PixelSize);
        Assert.Equal(new PixelSize(width, height), decoded.OriginalPixelSize);
        Assert.Equal(orientation, decoded.ExifOrientation);
        Assert.True(source.CanRead);
    }

    [Fact]
    public void Decode_WritesIntoTheBufferUsedForDrawing_WithoutASecondPixelRaster()
    {
        using var source = new MemoryStream(Image(403, 807));
        var decoded = PhotoImageDecoder.DecodeViewer(source, new PixelSize(150, 300), 0, false, default);
        using var bitmap = Assert.IsType<WriteableBitmap>(decoded.Bitmap);
        var reference = typeof(Bitmap).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bitmap)!;
        var implementation = reference.GetType().GetProperty("Item")!.GetValue(reference)!;
        using var snapshot = (SKImage)implementation.GetType().GetMethod("GetSnapshot")!.Invoke(implementation, null)!;
        using var snapshotPixels = snapshot.PeekPixels();
        using var pixels = bitmap.Lock();
        Assert.Equal(pixels.Address, snapshotPixels.GetPixels());
    }

    [Fact]
    public void Decode_PreservesRawQuadrants_ForAllExifOrientationsAndUserRotations()
    {
        foreach (var orientation in Enumerable.Range(1, 8))
        foreach (var rotation in new[] { 0, 90, 180, 270 })
        {
            using var source = new MemoryStream(ExifImageFixture.Jpeg(orientation));
            var decoded = PhotoImageDecoder.DecodeViewer(source, new PixelSize(30, 20), rotation, false, default);
            using var bitmap = decoded.Bitmap;
            using var displayed = ExifDisplayTests.ReadDisplayedPixels(bitmap, decoded.ExifOrientation, rotation);
            ExifImageFixture.AssertCorners(displayed, orientation, rotation);
        }
    }

    [Fact]
    public async Task Resize_InvalidatesAllAlbumsAndRotationVariants_RetainsEncodedOriginals_AndReloadsEvenWhenNativeSizeMatches()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(299, 300));
        using var first = await fixture.Load();
        using var rotated = await fixture.Load(rotation: 90);
        using var otherAlbum = await fixture.Load(album: "other");
        using var hit = await fixture.Load();
        Assert.Same(first.Bitmap, hit.Bitmap);
        Assert.Equal(2, fixture.Handler.Requests);
        Assert.False(fixture.Cache.SetPhotoViewerViewport(new PixelSize(299, 300)));
        Assert.True(fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300)));
        using var replacement = await fixture.Load();
        using var replacementRotated = await fixture.Load(rotation: 90);
        using var replacementAlbum = await fixture.Load(album: "other");
        Assert.NotSame(first.Bitmap, replacement.Bitmap);
        Assert.Equal(first.Bitmap.PixelSize, replacement.Bitmap.PixelSize);
        Assert.NotSame(rotated.Bitmap, replacementRotated.Bitmap);
        Assert.NotSame(otherAlbum.Bitmap, replacementAlbum.Bitmap);
        Assert.Equal(2, fixture.Handler.Requests);
        Assert.Equal(new PixelSize(800, 400), replacement.OriginalPixelSize);
        using var download = new MemoryStream();
        await fixture.Cache.CopyOriginalToAsync("album", "photo-full.jpg", "https://example.invalid/photo", fixture.Client, download, default);
        Assert.Equal(fixture.Handler.Bytes, download.ToArray());
    }

    [Fact]
    public async Task Zoom_AlwaysReturnsAnEphemeralOriginal_LeavingTheFitBitmapCached()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        using var fit = await fixture.Load();
        using var full = await fixture.Load(full: true);
        using var anotherFull = await fixture.Load(full: true);
        using var fitAgain = await fixture.Load();
        Assert.Equal(new PixelSize(300, 150), fit.Bitmap.PixelSize);
        Assert.Equal(new PixelSize(800, 400), full.Bitmap.PixelSize);
        Assert.NotSame(full.Bitmap, anotherFull.Bitmap);
        Assert.Same(fit.Bitmap, fitAgain.Bitmap);
        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Fact]
    public async Task StretchMode_InvalidatesFitBitmaps_AndDecodesEnoughPixelsForBothViewportAxes()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        using var fit = await fixture.Load();
        Assert.True(fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300), stretchToFit: true));
        using var stretched = await fixture.Load();
        Assert.NotSame(fit.Bitmap, stretched.Bitmap);
        Assert.Equal(new PixelSize(600, 300), stretched.Bitmap.PixelSize);
        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Fact]
    public async Task Resize_CancelsDecodeAlreadyQueued_AndReloadsFromEncodedCache()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        await fixture.Cache.WarmOriginalAsync("album", "photo-full.jpg", "https://example.invalid/photo", fixture.Client, AlbumImageCacheReadMode.Eager, default);
        var gate = (SemaphoreSlim)typeof(ImageCacheService).GetField("DecodeGate", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        await gate.WaitAsync();
        await gate.WaitAsync();
        try
        {
            var oldLoad = fixture.Load();
            fixture.Cache.SetPhotoViewerViewport(new PixelSize(150, 300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => oldLoad);
        }
        finally { gate.Release(2); }
        using var current = await fixture.Load();
        Assert.Equal(new PixelSize(200, 100), current.Bitmap.PixelSize);
        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resize_RejectsACompletedDecodeBeforeItCanBeCachedOrReturned(bool fullResolution)
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        await fixture.Cache.WarmOriginalAsync("album", "photo-full.jpg", "https://example.invalid/photo", fixture.Client, AlbumImageCacheReadMode.Eager, default);
        var context = new QueuedContext();
        var previous = SynchronizationContext.Current;
        Task<AlbumImageBitmapLease> load;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            load = fixture.Load(full: fullResolution);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        await context.Posted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(150, 300));
        await PumpUntil(() => { context.Run(); return load.IsCompleted; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        using var current = await fixture.Load();
        Assert.Equal(new PixelSize(200, 100), current.Bitmap.PixelSize);
        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Fact]
    public async Task Viewer_ZoomSwapsResolutionWithoutMovingTheImage_ReturnToFitDisposesFullBitmap_AndResizeReloads()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        using var loader = new AlbumImageListLoader(fixture.Cache, fixture.Client);
        var model = Model(fixture, loader);
        var photo = new AlbumPhotoViewModel("album", "photo", "photo.jpg", "https://example.invalid/photo", "https://example.invalid/thumb");
        Set(model, "_selectedViewedPhoto", photo);
        Set(model, "_isPhotoViewerVisible", true);
        Set(model, "_photoViewerCancellation", new CancellationTokenSource());
        ApplyImage(model, await fixture.Load());
        var viewer = new PhotoViewerView { DataContext = model };
        try
        {
            viewer.Measure(new Size(300, 300));
            viewer.Arrange(new Rect(0, 0, 300, 300));
            var scroll = viewer.FindControl<ScrollViewer>("PhotoViewerScrollViewer")!;
            scroll.Measure(new Size(300, 300));
            scroll.Arrange(new Rect(0, 0, 300, 300));
            Call(viewer, "ResetPhotoViewerZoom");
            Dispatcher.UIThread.RunJobs();
            var zoom = typeof(PhotoViewerView).GetMethod("SetPhotoViewerZoom", BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(double), typeof(Point)])!;
            zoom.Invoke(viewer, [2d, new Point(150, 150)]);
            var image = viewer.FindControl<Avalonia.Controls.Image>("PhotoViewerImageControl")!;
            var left = Canvas.GetLeft(image);
            var top = Canvas.GetTop(image);
            await PumpUntil(() => model.PhotoViewerImage?.PixelSize.Width == 800);
            Assert.Equal(2d, Field(viewer, "_photoViewerZoom"));
            Assert.Equal(left, Canvas.GetLeft(image));
            Assert.Equal(top, Canvas.GetTop(image));
            var full = model.PhotoViewerImage!;
            var fullReference = typeof(Bitmap).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(full)!;
            var limits = fixture.Cache.Limits;
            fixture.Cache.Limits = limits with { OriginalImageBitmapMemoryBytes = 0 };
            zoom.Invoke(viewer, [1d, new Point(150, 150)]);
            await PumpUntil(() => model.PhotoViewerImage?.PixelSize.Width == 300);
            Assert.Null(fullReference.GetType().GetProperty("Item")!.GetValue(fullReference));
            fixture.Cache.Limits = limits;
            // A full-resolution decode finishing after resize must not replace the new fit image.
            zoom.Invoke(viewer, [2d, new Point(150, 150)]);
            model.SetPhotoViewerViewportSize(150, 300);
            await PumpUntil(() => model.PhotoViewerImage?.PixelSize.Width == 200);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1d, Field(viewer, "_photoViewerZoom"));
            Assert.Equal(1, fixture.Handler.Requests);
        }
        finally
        {
            viewer.DataContext = null;
            Call(model, "CancelPhotoViewerLoad");
            ApplyImage(model, null);
            await Stop(loader);
        }
    }

    [Fact]
    public async Task ListLayout_ReportsViewerSizeBeforeViewerExists_AndTracksWindowResizing()
    {
        using var fixture = new CacheFixture();
        using var loader = new AlbumImageListLoader(fixture.Cache, fixture.Client);
        var model = Model(fixture, loader);
        var view = new MainView { DataContext = model };
        try
        {
            foreach (var size in new[] { new Size(800, 600), new Size(600, 800) })
            {
                view.Measure(size);
                view.Arrange(new Rect(size));
                var root = view.FindControl<Grid>("RootLayout")!;
                root.Measure(size);
                root.Arrange(new Rect(size));
                Assert.False(model.IsPhotoViewerVisible);
                Assert.Equal(new PixelSize((int)size.Width, (int)size.Height), fixture.Cache.PhotoViewerViewport);
                var host = root.Children.OfType<LazyControlHost>().Single(host => host.ControlType == typeof(PhotoViewerView));
                Assert.Null(host.Content);
            }
        }
        finally { view.DataContext = null; await Stop(loader); }
    }

    [Fact]
    public async Task RealPreloader_WarmsViewerBitmapAfterDetailedWorkCachedOriginalBytes_AndRepeatsAfterResize()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        var photo = new AlbumPhotoViewModel("album", "photo", "photo.jpg", "https://example.invalid/photo", "https://example.invalid/thumb");
        using var loader = new AlbumImageListLoader(fixture.Cache, fixture.Client);
        try
        {
            await fixture.Cache.WarmDetailedThumbnailAsync("album", "photo", "photo-full.jpg", photo.DownloadUrl, fixture.Client,
                AlbumImageCacheReadMode.Eager, AlbumImageCacheReadMode.Eager, default);
            loader.SetPhotos([photo], 2);
            loader.UpdateViewport([photo]);
            await PumpUntil(() => CachedViewerWidth(fixture.Cache) == 300);
            var requests = fixture.Handler.Requests;
            fixture.Cache.SetPhotoViewerViewport(new PixelSize(150, 300));
            loader.InvalidatePhotoViewerBitmaps(2);
            await PumpUntil(() => CachedViewerWidth(fixture.Cache) == 200);
            Assert.Equal(requests, fixture.Handler.Requests);
        }
        finally { await Stop(loader); photo.ReleaseCachedImage(); }
    }

    [Fact]
    public async Task Warmup_CachesSmallBitmap_AndResizeAllowsWarmupAtNewSize()
    {
        using var fixture = new CacheFixture();
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        Assert.True(await fixture.Cache.WarmPhotoViewerBitmapAsync("album", "photo-full.jpg", "https://example.invalid/photo",
            fixture.Client, AlbumImageCacheReadMode.Lazy, 0, 0, default));
        using var warmed = await fixture.Load();
        using var same = await fixture.Load();
        Assert.Same(warmed.Bitmap, same.Bitmap);
        Assert.Equal(new PixelSize(300, 150), warmed.Bitmap.PixelSize);
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(150, 300));
        Assert.True(await fixture.Cache.WarmPhotoViewerBitmapAsync("album", "photo-full.jpg", "https://example.invalid/photo",
            fixture.Client, AlbumImageCacheReadMode.Lazy, 0, 0, default));
        using var resized = await fixture.Load();
        Assert.Equal(new PixelSize(200, 100), resized.Bitmap.PixelSize);
        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Fact]
    public void NonScalingCodec_UsesOneOriginalSizeBuffer_AndCancellationLeavesSourceOpen()
    {
        using var source = new MemoryStream(Image(800, 400, format: SKEncodedImageFormat.Png));
        var decoded = PhotoImageDecoder.DecodeViewer(source, new PixelSize(100, 100), 0, false, default);
        using var bitmap = decoded.Bitmap;
        Assert.Equal(new PixelSize(800, 400), bitmap.PixelSize);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        source.Position = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => PhotoImageDecoder.DecodeViewer(source, new PixelSize(100, 100), 0, false, cancellation.Token));
        Assert.True(source.CanRead);
    }

    [Fact]
    public async Task Preloading_SkipsPixelDecodingWhenTheNativeBitmapCannotFitTheBudget()
    {
        var bytes = Image(800, 400);
        var scan = Enumerable.Range(0, bytes.Length - 1).First(index => bytes[index] == 0xff && bytes[index + 1] == 0xda);
        // This includes a readable JPEG header but no scan data. A pixel decode would
        // fail; budget-constrained preloading should retain the bytes without decoding.
        var headerOnly = bytes[..(scan + 2 + (bytes[scan + 2] << 8) + bytes[scan + 3])];
        using var fixture = new CacheFixture(headerOnly);
        fixture.Cache.SetPhotoViewerViewport(new PixelSize(300, 300));
        fixture.Cache.Limits = fixture.Cache.Limits with { OriginalImageBitmapMemoryBytes = 1 };
        Assert.True(await fixture.Cache.WarmPhotoViewerBitmapAsync("album", "photo-full.jpg", "https://example.invalid/photo",
            fixture.Client, AlbumImageCacheReadMode.Lazy, 0, 0, default));
        Assert.Equal(0, CachedViewerWidth(fixture.Cache));
        Assert.Equal(1, fixture.Handler.Requests);
    }

    private static byte[] Image(int width, int height, int orientation = 1, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var pixels = new SKBitmap(width, height);
        pixels.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(pixels);
        using var data = image.Encode(format, 90);
        var bytes = data.ToArray();
        if (orientation == 1) return bytes;
        var exif = ExifImageFixture.Jpeg(orientation).AsSpan(2, 36).ToArray();
        return bytes.Take(2).Concat(exif).Concat(bytes.Skip(2)).ToArray();
    }

    private static int CachedViewerWidth(ImageCacheService cache)
    {
        object?[] args = ["album", "photo-full.jpg", AlbumImageCacheKind.OriginalImage, AlbumImageCacheReadMode.Lookup, null, 1];
        if (!(bool)typeof(ImageCacheService).GetMethod("TryGetBitmapCache", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cache, args)!) return 0;
        using var lease = (AlbumImageBitmapLease)args[4]!;
        return lease.Bitmap.PixelSize.Width;
    }

    private static MainViewModel Model(CacheFixture fixture, AlbumImageListLoader loader)
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Set(model, "_isLoadingLocalUserSettings", true);
        Set(model, "_imageCache", fixture.Cache);
        Set(model, "_imageHttpClient", fixture.Client);
        Set(model, "_albumImageListLoader", loader);
        Set(model, "_maximumParallelism", 2);
        Set(model, "_visibleAlbumPhotoViewport", new HashSet<AlbumPhotoViewModel>());
        foreach (var property in typeof(MainViewModel).GetProperties().Where(property => property.PropertyType.IsGenericType &&
                     property.PropertyType.GetGenericTypeDefinition() == typeof(ObservableCollection<>)))
        {
            var field = typeof(MainViewModel).GetField($"<{property.Name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            field?.SetValue(model, Activator.CreateInstance(property.PropertyType));
        }
        return model;
    }

    private static object? Field(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void Call(object target, string name) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null);
    private static void ApplyImage(MainViewModel model, AlbumImageBitmapLease? lease) =>
        typeof(MainViewModel).GetMethod("SetPhotoViewerImageLease", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, [lease]);
    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        Assert.True(condition(), "Viewer work did not finish.");
    }
    private static async Task Stop(AlbumImageListLoader loader)
    {
        var stopped = loader.ClearAndWaitAsync();
        await PumpUntil(() => stopped.IsCompleted);
        await stopped;
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _callbacks = new();
        public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state)
        {
            _callbacks.Enqueue((callback, state));
            Posted.TrySetResult();
        }
        public void Run()
        {
            while (_callbacks.TryDequeue(out var item)) item.Callback(item.State);
        }
    }

    private sealed class CacheFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "picshare-viewer-resolution", Guid.NewGuid().ToString("N"));
        public ImageCacheService Cache { get; }
        public BytesHandler Handler { get; }
        public HttpClient Client { get; }
        public CacheFixture(byte[]? bytes = null)
        {
            Cache = new ImageCacheService(_root);
            Handler = new BytesHandler(bytes ?? Image(800, 400));
            Client = new HttpClient(Handler);
        }
        public Task<AlbumImageBitmapLease> Load(string album = "album", int rotation = 0, bool full = false) =>
            Cache.LoadPhotoViewerBitmapAsync(album, "photo-full.jpg", "https://example.invalid/photo", Client,
                AlbumImageCacheReadMode.Eager, 2, rotation, default, full);
        public void Dispose()
        {
            Cache.SetPhotoViewerViewport(default);
            Client.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
    }

    private sealed class BytesHandler(byte[] bytes) : HttpMessageHandler
    {
        public byte[] Bytes { get; } = bytes;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) });
        }
    }
}
