using Albuminator.Models;
using SkiaSharp;

namespace Albuminator.Services.AI;

public sealed record PreparedPhoto(byte[] JpegBytes, PhotoMetadata Metadata)
{
    public bool HasOrientationMetadata => Metadata.HasOrientationMetadata;
}

public static class AiPhotoImageEncoder
{
    public static PreparedPhoto Encode(string path, int maximumSide, CancellationToken cancellationToken, int relativeRotation = 0)
    {
        if (relativeRotation is not (0 or 90 or 180 or 270)) throw new ArgumentOutOfRangeException(nameof(relativeRotation));
        cancellationToken.ThrowIfCancellationRequested();
        using var source = File.OpenRead(path);
        var metadata = PhotoMetadataReader.Read(source);
        metadata = metadata with { Timestamp = metadata.Timestamp ?? PhotoMetadataReader.ModifiedTimestamp(path) };
        source.Position = 0;

        using var input = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException("A selected picture could not be decoded.");
        var info = codec.Info;
        var scale = Math.Min(1f, (float)maximumSide / Math.Max(info.Width, info.Height));
        var size = codec.GetScaledDimensions(scale);
        while (Math.Max(size.Width, size.Height) < Math.Min(maximumSide, Math.Max(info.Width, info.Height)) && scale < 1)
        {
            scale = Math.Min(1, scale + 0.125f);
            size = codec.GetScaledDimensions(scale);
        }
        using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height))
            ?? throw new InvalidDataException("A selected picture could not be decoded.");
        cancellationToken.ThrowIfCancellationRequested();
        var swap = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var originalWidth = swap ? info.Height : info.Width;
        var originalHeight = swap ? info.Width : info.Height;
        var relativeSwap = relativeRotation is 90 or 270;
        if (relativeSwap) (originalWidth, originalHeight) = (originalHeight, originalWidth);
        var outputScale = (double)maximumSide / Math.Max(originalWidth, originalHeight);
        var width = Math.Max(1, (int)Math.Round(originalWidth * outputScale));
        var height = Math.Max(1, (int)Math.Round(originalHeight * outputScale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height))
            ?? throw new InvalidDataException("An AI input image could not be allocated.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        var normalizedWidth = swap ? bitmap.Height : bitmap.Width;
        var normalizedHeight = swap ? bitmap.Width : bitmap.Height;
        canvas.Scale((float)width / (relativeSwap ? normalizedHeight : normalizedWidth),
            (float)height / (relativeSwap ? normalizedWidth : normalizedHeight));
        var relativeOrigin = relativeRotation switch
        {
            90 => SKEncodedOrigin.RightTop, 180 => SKEncodedOrigin.BottomRight,
            270 => SKEncodedOrigin.LeftBottom, _ => SKEncodedOrigin.TopLeft
        };
        ThumbnailDecoder.ApplyOrientation(canvas, relativeOrigin, normalizedWidth, normalizedHeight);
        ThumbnailDecoder.ApplyOrientation(canvas, codec.EncodedOrigin, bitmap.Width, bitmap.Height);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        canvas.DrawBitmap(bitmap, 0, 0, paint);
        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 85)
            ?? throw new InvalidDataException("An AI input image could not be encoded.");
        cancellationToken.ThrowIfCancellationRequested();
        return new PreparedPhoto(encoded.ToArray(), metadata);
    }
}
