using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Albuminator.Services;

public sealed record ViewerImage(Bitmap Bitmap, PixelSize OriginalSize, int Orientation) : IDisposable
{
    public void Dispose() => Bitmap.Dispose();
}

public static class ViewerImageDecoder
{
    private static readonly SemaphoreSlim Workers = new(2);
    public static async Task<ViewerImage> LoadAsync(string path, PixelSize viewport, int rotation, bool fullSize, CancellationToken token)
    {
        await Workers.WaitAsync(token);
        try { return await Task.Run(() => Decode(path, viewport, rotation, fullSize, token), token); }
        finally { Workers.Release(); }
    }
    public static ViewerImage Decode(string path, PixelSize viewport, int rotation, bool fullSize, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var source = File.OpenRead(path);
        using var input = new SKManagedStream(source, false);
        using var codec = SKCodec.Create(input) ?? throw new IOException("The picture could not be decoded.");
        var original = new PixelSize(codec.Info.Width, codec.Info.Height);
        var swap = ViewerGeometry.DisplayMatrix((int)codec.EncodedOrigin, rotation).M11 == 0;
        var width = swap ? original.Height : original.Width;
        var height = swap ? original.Width : original.Height;
        var scale = fullSize ? 1d : Math.Min(1d, Math.Min((double)Math.Max(1, viewport.Width) / width, (double)Math.Max(1, viewport.Height) / height));
        var size = codec.GetScaledDimensions((float)scale);
        if (size.Width < original.Width * scale || size.Height < original.Height * scale)
        {
            size = codec.GetScaledDimensions(1);
            for (var eighth = 1; eighth <= 8; eighth++)
            {
                var candidate = codec.GetScaledDimensions(eighth / 8f);
                if (candidate.Width >= original.Width * scale && candidate.Height >= original.Height * scale) { size = candidate; break; }
            }
        }
        var bitmap = new WriteableBitmap(new PixelSize(size.Width, size.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using (var pixels = bitmap.Lock())
                if (codec.GetPixels(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), pixels.Address, pixels.RowBytes, SKCodecOptions.Default) != SKCodecResult.Success)
                    throw new IOException("The picture could not be decoded.");
            token.ThrowIfCancellationRequested();
            return new ViewerImage(bitmap, original, (int)codec.EncodedOrigin);
        }
        catch { bitmap.Dispose(); throw; }
    }
}

public static class ViewerGeometry
{
    public static Matrix DisplayMatrix(int orientation, int rotation)
    {
        var exif = orientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0), 3 => new Matrix(-1, 0, 0, -1, 0, 0),
            4 => new Matrix(1, 0, 0, -1, 0, 0), 5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0), 7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0), _ => Matrix.Identity
        };
        return exif * (rotation switch
        {
            90 => new Matrix(0, 1, -1, 0, 0, 0), 180 => new Matrix(-1, 0, 0, -1, 0, 0),
            270 => new Matrix(0, -1, 1, 0, 0, 0), _ => Matrix.Identity
        });
    }
    public static Vector AnchoredPan(Vector pan, Point anchor, Size viewport, double oldZoom, double newZoom)
    {
        var point = anchor - new Point(viewport.Width / 2, viewport.Height / 2);
        return point - (point - pan) * (newZoom / oldZoom);
    }
    public static Vector ClampPan(Vector pan, Size viewport, Size fitted, double zoom) => new(
        Math.Clamp(pan.X, -Math.Max(0, (fitted.Width * zoom - viewport.Width) / 2), Math.Max(0, (fitted.Width * zoom - viewport.Width) / 2)),
        Math.Clamp(pan.Y, -Math.Max(0, (fitted.Height * zoom - viewport.Height) / 2), Math.Max(0, (fitted.Height * zoom - viewport.Height) / 2)));
    public static int Swipe(Vector delta) => delta.Length < 6 || Math.Abs(delta.X) < Math.Abs(delta.Y) ? 0 : delta.X < 0 ? 1 : -1;
}
