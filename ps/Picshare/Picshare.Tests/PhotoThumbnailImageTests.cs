using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;
using SkiaSharp;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class PhotoThumbnailImageTests
{
    static PhotoThumbnailImageTests() => TestRenderingPlatform.EnsureInitialized();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExifRotationAndUserRotation_HaveIdenticalThumbnailGeometry(bool stretch)
    {
        using var exifStream = new MemoryStream(ExifImageFixture.Jpeg(6));
        using var normalized = PhotoImageDecoder.DecodeForDisplay(exifStream, 512, 512, default);
        using var rawStream = new MemoryStream(ExifImageFixture.Jpeg(null));
        using var raw = new Bitmap(rawStream);
        using var fromExif = Render(normalized, Matrix.Identity, stretch);
        using var fromUser = Render(raw, PhotoDisplayTransform.GetMatrix(1, 90), stretch);
        Assert.Equal(stretch ? new PixelRect(0, 0, 120, 80) : new PixelRect(40, 0, 40, 80), ContentBounds(fromExif));
        Assert.Equal(ContentBounds(fromExif), ContentBounds(fromUser));
        for (var y = 10; y < 80; y += 20)
        for (var x = 10; x < 120; x += 20)
        {
            var first = fromExif.GetPixel(x, y);
            var second = fromUser.GetPixel(x, y);
            Assert.InRange(Math.Abs(first.Red - second.Red), 0, 8);
            Assert.InRange(Math.Abs(first.Green - second.Green), 0, 8);
            Assert.InRange(Math.Abs(first.Blue - second.Blue), 0, 8);
        }
    }

    [Theory]
    [MemberData(nameof(AiPhotoImageEncoderTests.ExifAndUserRotations), MemberType = typeof(AiPhotoImageEncoderTests))]
    public void FillAndFit_UseFinalOrientedAspectWithoutCropping(int exif, int rotation)
    {
        using var stream = new MemoryStream(ExifImageFixture.Jpeg(exif == 0 ? null : exif));
        var (bitmap, orientation) = PhotoImageDecoder.DecodeOriginal(stream, default);
        using (bitmap)
        using (var fill = Render(bitmap, PhotoDisplayTransform.GetMatrix(orientation, rotation), true))
        using (var fit = Render(bitmap, PhotoDisplayTransform.GetMatrix(orientation, rotation), false))
        {
            Assert.Equal(new PixelRect(0, 0, 120, 80), ContentBounds(fill));
            var swap = (exif >= 5) != (rotation is 90 or 270);
            var bounds = ContentBounds(fit);
            Assert.Equal(swap ? new PixelRect(40, 0, 40, 80) : new PixelRect(0, 10, 120, 60), bounds);
            using var visibleFill = Crop(fill, new PixelRect(0, 0, 120, 80));
            using var visibleFit = Crop(fit, bounds);
            ExifImageFixture.AssertCorners(visibleFill, exif, rotation);
            ExifImageFixture.AssertCorners(visibleFit, exif, rotation);
        }
    }

    [Fact]
    public void PreferenceIsInheritedAndUpdatesPooledControlsWithoutRebinding()
    {
        var row = new AlbumPhotoRowViewModel("Uncommitted", [new AlbumPhotoViewModel("album", "photo", "photo.jpg", "", "")]);
        var presenter = new AlbumPhotoRowPresenter();
        presenter.Bind(row);
        var root = new Border { Child = presenter };
        var image = presenter.GetVisualDescendants().OfType<PhotoThumbnailImage>().Single();
        Assert.False(image.StretchThumbnailToFit);
        PhotoThumbnailImage.SetStretchThumbnailToFit(root, true);
        Assert.True(image.StretchThumbnailToFit);
        PhotoThumbnailImage.SetStretchThumbnailToFit(root, false);
        Assert.False(image.StretchThumbnailToFit);
        presenter.Unbind();
    }

    [Fact]
    public void SettingsCheckbox_BindsBothWays_AndViewerThumbnailInheritsTheChoice()
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        typeof(MainViewModel).GetField("_isLoadingLocalUserSettings", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, true);
        model.StretchThumbnailToFit = true;
        var settings = new SettingsView { DataContext = model };
        var checkbox = settings.FindControl<CheckBox>("StretchThumbnailToFitCheckBox")!;
        var viewer = new PhotoViewerView { DataContext = model };
        Assert.True(checkbox.IsChecked);
        Assert.True(PhotoThumbnailImage.GetStretchThumbnailToFit(viewer));
        checkbox.IsChecked = false;
        Assert.False(model.StretchThumbnailToFit);
        Assert.False(PhotoThumbnailImage.GetStretchThumbnailToFit(viewer));
        model.StretchThumbnailToFit = true;
        Assert.True(checkbox.IsChecked);
        settings.DataContext = null;
        viewer.DataContext = null;
    }

    private static SKBitmap Render(Bitmap bitmap, Matrix orientation, bool stretch)
    {
        var control = new PhotoThumbnailImage { Source = bitmap, Orientation = new MatrixTransform(orientation), StretchThumbnailToFit = stretch };
        var root = new Border { Background = Brushes.Black, Child = control, Width = 120, Height = 80 };
        root.Measure(new Size(120, 80));
        root.Arrange(new Rect(0, 0, 120, 80));
        using var target = new RenderTargetBitmap(new PixelSize(120, 80), new Vector(96, 96));
        target.Render(root);
        return ExifDisplayTests.ReadPixels(target);
    }

    private static PixelRect ContentBounds(SKBitmap bitmap)
    {
        var left = bitmap.Width; var top = bitmap.Height; var right = 0; var bottom = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red < 20 && pixel.Green < 20 && pixel.Blue < 20) continue;
            left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
        }
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static SKBitmap Crop(SKBitmap source, PixelRect bounds)
    {
        var result = new SKBitmap(bounds.Width, bounds.Height);
        using var canvas = new SKCanvas(result);
        canvas.DrawBitmap(source, -bounds.X, -bounds.Y);
        return result;
    }
}
