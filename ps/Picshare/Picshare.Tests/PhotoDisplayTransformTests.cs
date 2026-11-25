using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class PhotoDisplayTransformTests
{
    static PhotoDisplayTransformTests() => TestRenderingPlatform.EnsureInitialized();

    [Theory]
    [MemberData(nameof(AiPhotoImageEncoderTests.ExifAndUserRotations), MemberType = typeof(AiPhotoImageEncoderTests))]
    public void OriginalPixelsAndControlTransform_DisplayExifThenUserRotation(int orientation, int rotation)
    {
        using var source = new MemoryStream(ExifImageFixture.Jpeg(orientation == 0 ? null : orientation));
        var (bitmap, exif) = PhotoImageDecoder.DecodeOriginal(source, default);
        using (bitmap)
        using (var displayed = ExifDisplayTests.ReadDisplayedPixels(bitmap, exif, rotation))
        {
            Assert.Equal(new PixelSize(80, 40), bitmap.PixelSize);
            ExifImageFixture.AssertCorners(displayed, orientation, rotation);
            Assert.True(source.CanRead);
        }
    }

    [Fact]
    public void OriginalDecoder_LeavesStreamsOpen_AndSupportsCancellation()
    {
        using var source = new MemoryStream([1, 2, 3]);
        Assert.Throws<InvalidOperationException>(() => PhotoImageDecoder.DecodeOriginal(source, default));
        Assert.True(source.CanRead);
        using var image = new MemoryStream(ExifImageFixture.Jpeg(6));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PhotoImageDecoder.DecodeOriginal(image, cancellation.Token));
        Assert.True(image.CanRead);
    }

    [Theory]
    [InlineData(6, 0, 600, 300, -500, 300)]
    [InlineData(6, 90, 400, 200, -400, 100)]
    [InlineData(5, 0, 600, 300, -500, 300)]
    [InlineData(2, 90, 600, 300, -500, 300)]
    public void Viewer_FitsAndPansUsingExifAndUserRotation(int exif, int rotation, double width, double height, double panX, double panY)
    {
        using var source = new MemoryStream(ExifImageFixture.Jpeg(exif));
        var (bitmap, orientation) = PhotoImageDecoder.DecodeOriginal(source, default);
        var lease = (AlbumImageBitmapLease)Activator.CreateInstance(typeof(AlbumImageBitmapLease), BindingFlags.NonPublic | BindingFlags.Instance,
            null, [bitmap, (Action)bitmap.Dispose, orientation], null)!;
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var setter = typeof(MainViewModel).GetMethod("SetPhotoViewerImageLease", BindingFlags.Instance | BindingFlags.NonPublic)!;
        setter.Invoke(model, [lease]);
        model.PhotoViewerRotationDegrees = rotation;
        var viewer = new PhotoViewerView { DataContext = model, Width = 400, Height = 600 };
        try
        {
            viewer.Measure(new Size(400, 600));
            viewer.Arrange(new Rect(0, 0, 400, 600));
            var scroll = viewer.FindControl<ScrollViewer>("PhotoViewerScrollViewer")!;
            scroll.Measure(new Size(400, 600));
            scroll.Arrange(new Rect(0, 0, 400, 600));
            typeof(PhotoViewerView).GetMethod("ResetPhotoViewerZoom", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewer, null);
            var image = viewer.FindControl<Image>("PhotoViewerImageControl")!;
            Assert.Equal(width, image.Width, 5);
            Assert.Equal(height, image.Height, 5);
            Assert.Equal(PhotoDisplayTransform.GetMatrix(exif, rotation), image.RenderTransform!.Value);
            typeof(PhotoViewerView).GetField("_photoViewerZoom", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewer, 2d);
            var origin = (Point)typeof(PhotoViewerView).GetMethod("ClampPhotoViewerImageOrigin", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(viewer, [new Point(-10000, 10000)])!;
            Assert.Equal(new Point(panX, panY), origin);
        }
        finally { viewer.DataContext = null; setter.Invoke(model, [null]); }
    }

    [Fact]
    public async Task Viewer_SwitchesBetweenRawOriginalAndNormalizedFallback_AndNotifiesOnUserRotation()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-exif-viewer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.jpg");
        await File.WriteAllBytesAsync(source, ExifImageFixture.Jpeg(6));
        var cache = new ImageCacheService(root);
        using var client = new HttpClient();
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var set = typeof(MainViewModel).GetMethod("SetPhotoViewerImageLease", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var events = new List<string?>();
        model.PropertyChanged += (_, args) => events.Add(args.PropertyName);
        try
        {
            var original = await cache.LoadOriginalBitmapAsync("album", "photo-full.jpg", source, client, default);
            set.Invoke(model, [original]);
            Assert.True(model.PhotoViewerImageSwapsAxes);
            Assert.Equal(PhotoDisplayTransform.GetMatrix(6, 0), model.PhotoViewerImageTransform.Value);
            model.PhotoViewerRotationDegrees = 90;
            Assert.False(model.PhotoViewerImageSwapsAxes);
            Assert.Equal(PhotoDisplayTransform.GetMatrix(6, 90), model.PhotoViewerImageTransform.Value);
            Assert.Contains(nameof(MainViewModel.PhotoViewerImageTransform), events);
            Assert.Contains(nameof(MainViewModel.PhotoViewerImageSwapsAxes), events);
            var fallback = await cache.LoadDetailedThumbnailBitmapAsync("album", "photo", "photo-full.jpg", source, client,
                AlbumImageCacheReadMode.Eager, AlbumImageCacheReadMode.Eager, default);
            set.Invoke(model, [fallback.Bitmap]);
            Assert.True(model.PhotoViewerImageSwapsAxes);
            Assert.Equal(PhotoDisplayTransform.GetMatrix(1, 90), model.PhotoViewerImageTransform.Value);
            set.Invoke(model, [null]);
            model.PhotoViewerRotationDegrees = 0;
            Assert.False(model.PhotoViewerImageSwapsAxes);
            Assert.Equal(Matrix.Identity, model.PhotoViewerImageTransform.Value);
        }
        finally
        {
            set.Invoke(model, [null]);
            await cache.ClearAlbumAsync("album");
            Directory.Delete(root, recursive: true);
        }
    }
}
