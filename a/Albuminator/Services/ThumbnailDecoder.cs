using SkiaSharp;

namespace Albuminator.Services;

public static class ThumbnailDecoder
{
    public const int MaximumSide = 128;

    public static byte[] Create(string path, CancellationToken cancellationToken, int maximumSide = MaximumSide, int relativeRotation = 0)
    {
        if (maximumSide < 1 || relativeRotation is not (0 or 90 or 180 or 270)) throw new ArgumentOutOfRangeException();
        cancellationToken.ThrowIfCancellationRequested();
        using var source = File.OpenRead(path);
        using var managed = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(managed) ?? throw new IOException("This picture format could not be read.");
        var info = codec.Info;
        // JPEG codecs can decode directly to a native reduced size; never cache the original.
        var scale = Math.Min(1f, (float)maximumSide / Math.Max(info.Width, info.Height));
        var size = codec.GetScaledDimensions(scale);
        // Native JPEG sizes are discrete. Round up before the final resize so a
        // portrait isn't accidentally left smaller than the requested preview.
        while (Math.Max(size.Width, size.Height) < Math.Min(maximumSide, Math.Max(info.Width, info.Height)) && scale < 1)
        {
            scale = Math.Min(1, scale + 0.125f);
            size = codec.GetScaledDimensions(scale);
        }
        using var decoded = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height))
            ?? throw new IOException("This picture could not be decoded.");
        cancellationToken.ThrowIfCancellationRequested();

        var origin = codec.EncodedOrigin;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? decoded.Height : decoded.Width;
        var height = swap ? decoded.Width : decoded.Height;
        var normalizedWidth = width;
        var normalizedHeight = height;
        if (relativeRotation is 90 or 270) (width, height) = (height, width);
        var ratio = Math.Min(1d, (double)maximumSide / Math.Max(width, height));
        using var surface = SKSurface.Create(new SKImageInfo(
            Math.Max(1, (int)Math.Round(width * ratio)), Math.Max(1, (int)Math.Round(height * ratio))))
            ?? throw new IOException("A thumbnail could not be allocated.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)ratio);
        ApplyOrientation(canvas, relativeRotation switch { 90 => SKEncodedOrigin.RightTop, 180 => SKEncodedOrigin.BottomRight,
            270 => SKEncodedOrigin.LeftBottom, _ => SKEncodedOrigin.TopLeft }, normalizedWidth, normalizedHeight);
        ApplyOrientation(canvas, origin, decoded.Width, decoded.Height);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        canvas.DrawBitmap(decoded, 0, 0, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        cancellationToken.ThrowIfCancellationRequested();
        return data.ToArray();
    }

    internal static void ApplyOrientation(SKCanvas canvas, SKEncodedOrigin origin, int width, int height)
    {
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(width, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(width, height); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, height); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(height, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(height, width); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, width); canvas.RotateDegrees(270); break;
        }
    }
}
