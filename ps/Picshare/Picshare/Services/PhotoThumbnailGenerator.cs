using SkiaSharp;

namespace Picshare.Services;

public static class PhotoThumbnailGenerator
{
    public const int ThumbnailSize = 64;
    public const string ContentType = "image/jpeg";

    public static MemoryStream CreateJpegThumbnail(Stream source)
    {
        // SKCodec owns its input wrapper; the caller retains ownership of the photo stream.
        using var input = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(input)
            ?? throw new InvalidOperationException("The selected photo could not be decoded.");

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new InvalidOperationException("The selected photo has invalid dimensions.");
        }

        using var original = SKBitmap.Decode(codec)
            ?? throw new InvalidOperationException("The selected photo could not be decoded.");

        var (width, height) = PhotoImageDecoder.GetOrientedSize(original.Width, original.Height, codec.EncodedOrigin);
        var scale = (double)ThumbnailSize / Math.Max(width, height);
        var targetWidth = Math.Max(1, (int)Math.Round(width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        canvas.Scale((float)targetWidth / width, (float)targetHeight / height);
        PhotoImageDecoder.ApplyExifOrientation(canvas, original.Width, original.Height, codec.EncodedOrigin);
        using var paint = new SKPaint
        {
            FilterQuality = SKFilterQuality.Medium,
            IsAntialias = true
        };

        canvas.DrawBitmap(original, 0, 0, paint);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 82)
            ?? throw new InvalidOperationException("The selected photo thumbnail could not be encoded.");

        var thumbnail = new MemoryStream();
        data.SaveTo(thumbnail);
        thumbnail.Position = 0;
        return thumbnail;
    }

    public static (int Width, int Height) GetImageSize(Stream source)
    {
        using var input = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(input)
            ?? throw new InvalidOperationException("The selected photo could not be decoded.");

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new InvalidOperationException("The selected photo has invalid dimensions.");
        }

        return (info.Width, info.Height);
    }

}
