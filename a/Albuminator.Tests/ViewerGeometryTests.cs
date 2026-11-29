using Albuminator.Services;
using Avalonia;
using Avalonia.Headless.XUnit;

namespace Albuminator.Tests;

public sealed class ViewerGeometryTests
{
    [Theory]
    [InlineData(1, 1, 1)] [InlineData(2, -1, 1)] [InlineData(3, -1, -1)] [InlineData(4, 1, -1)]
    [InlineData(5, 1, 1)] [InlineData(6, -1, 1)] [InlineData(7, -1, -1)] [InlineData(8, 1, -1)]
    public void DisplayTransformIncludesEveryExifReflectionAndRelativeRotation(int orientation, int x, int y)
    {
        var source = new Point(1, 1);
        var oriented = source.Transform(ViewerGeometry.DisplayMatrix(orientation, 0));
        Assert.Equal(new Point(x, y), oriented);
        var rotated = source.Transform(ViewerGeometry.DisplayMatrix(orientation, 90));
        Assert.Equal(new Point(-y, x), rotated);
        var twice = source.Transform(ViewerGeometry.DisplayMatrix(orientation, 180));
        Assert.Equal(new Point(-x, -y), twice);
    }
    [Fact]
    public void ZoomKeepsPointerAnchorAndClampsPanToVisibleImage()
    {
        var viewport = new Size(800, 600);
        Assert.Equal(new Vector(-200, -100), ViewerGeometry.AnchoredPan(default, new Point(600, 400), viewport, 1, 2));
        Assert.Equal(new Vector(400, -100), ViewerGeometry.ClampPan(new Vector(1000, -1000), viewport, new Size(800, 400), 2));
        Assert.Equal(default, ViewerGeometry.ClampPan(new Vector(20, 30), viewport, new Size(800, 400), 1));
        Assert.Equal(0, ViewerGeometry.Swipe(new Vector(5, 0)));
        Assert.Equal(1, ViewerGeometry.Swipe(new Vector(-8, -8)));
        Assert.Equal(-1, ViewerGeometry.Swipe(new Vector(8, 8)));
        Assert.Equal(0, ViewerGeometry.Swipe(new Vector(8, 9)));
    }
    [AvaloniaFact]
    public void NativeViewerDecodeRespectsFittedOrientationAndFullResolutionIsExplicit()
    {
        using var directory = new TestDirectory(); var path = directory.CreateImage(width: 3200, height: 1600);
        using var fit = ViewerImageDecoder.Decode(path, new PixelSize(800, 600), 0, false, default);
        Assert.Equal(new PixelSize(800, 400), fit.Bitmap.PixelSize); Assert.Equal(new PixelSize(3200, 1600), fit.OriginalSize);
        using var portrait = ViewerImageDecoder.Decode(path, new PixelSize(800, 600), 90, false, default);
        Assert.InRange(portrait.Bitmap.PixelSize.Width, 600, 800);
        using var full = ViewerImageDecoder.Decode(path, new PixelSize(800, 600), 0, true, default);
        Assert.Equal(new PixelSize(3200, 1600), full.Bitmap.PixelSize);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ViewerImageDecoder.Decode(path, default, 0, true, canceled.Token));
    }
}
