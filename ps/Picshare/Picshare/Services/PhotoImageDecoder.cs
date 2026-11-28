using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Picshare.Services;

/// <summary>Reads orientation for unchanged original pixels and normalizes small derived images.</summary>
public static class PhotoImageDecoder
{
    /// <summary>Decodes directly into the final Avalonia pixel buffer at a native codec size.</summary>
    public static (Bitmap Bitmap, int ExifOrientation, PixelSize OriginalPixelSize) DecodeViewer(
        Stream source, PixelSize viewport, int rotationDegrees, bool stretchToFit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var input = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(input) ?? throw new InvalidOperationException("The photo could not be decoded.");
        return DecodeViewer(codec, viewport, rotationDegrees, stretchToFit, cancellationToken);
    }

    internal static PixelSize GetViewerDecodeSize(SKCodec codec, PixelSize viewport, int rotationDegrees, bool stretchToFit)
    {
        var original = new PixelSize(codec.Info.Width, codec.Info.Height);
        var swapsAxes = PhotoDisplayTransform.SwapsAxes((int)codec.EncodedOrigin, rotationDegrees);
        var width = swapsAxes ? original.Height : original.Width;
        var height = swapsAxes ? original.Width : original.Height;
        var scale = viewport.Width > 0 && viewport.Height > 0
            ? Math.Min(1d, stretchToFit
                ? Math.Max((double)viewport.Width / width, (double)viewport.Height / height)
                : Math.Min((double)viewport.Width / width, (double)viewport.Height / height))
            : 1d;
        var dimensions = codec.GetScaledDimensions((float)scale);
        // GetScaledDimensions chooses the nearest scale. Select the next native size if
        // that would undersample the fitted image. JPEG offers eighth-size increments.
        if (dimensions.Width < original.Width * scale || dimensions.Height < original.Height * scale)
        {
            dimensions = codec.GetScaledDimensions(1);
            for (var eighth = 1; eighth <= 8; eighth++)
            {
                var candidate = codec.GetScaledDimensions(eighth / 8f);
                if (candidate.Width >= original.Width * scale && candidate.Height >= original.Height * scale)
                {
                    dimensions = candidate;
                    break;
                }
            }
        }
        return new PixelSize(dimensions.Width, dimensions.Height);
    }

    internal static (Bitmap Bitmap, int ExifOrientation, PixelSize OriginalPixelSize) DecodeViewer(
        SKCodec codec, PixelSize viewport, int rotationDegrees, bool stretchToFit, CancellationToken cancellationToken)
    {
        var dimensions = GetViewerDecodeSize(codec, viewport, rotationDegrees, stretchToFit);
        cancellationToken.ThrowIfCancellationRequested();
        var bitmap = new WriteableBitmap(new PixelSize(dimensions.Width, dimensions.Height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using (var pixels = bitmap.Lock())
            {
                var info = new SKImageInfo(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                if (codec.GetPixels(info, pixels.Address, pixels.RowBytes, SKCodecOptions.Default) != SKCodecResult.Success)
                    throw new InvalidOperationException("The photo could not be decoded.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return (bitmap, (int)codec.EncodedOrigin, new PixelSize(codec.Info.Width, codec.Info.Height));
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Reads only orientation metadata ourselves; Avalonia decodes the original pixels without an intermediate raster.</summary>
    public static (Bitmap Bitmap, int ExifOrientation) DecodeOriginal(Stream source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = source.Position;
        int orientation;
        using (var input = new SKManagedStream(source, disposeManagedStream: false))
        using (var codec = SKCodec.Create(input) ?? throw new InvalidOperationException("The photo could not be decoded."))
            orientation = (int)codec.EncodedOrigin;
        source.Position = start;
        cancellationToken.ThrowIfCancellationRequested();
        var bitmap = new Bitmap(source);
        if (cancellationToken.IsCancellationRequested)
        {
            bitmap.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }
        return (bitmap, orientation);
    }

    public static Bitmap DecodeForDisplay(Stream source, int maxPixelWidth, int maxPixelHeight, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var input = new SKManagedStream(source, disposeManagedStream: false);
        using var codec = SKCodec.Create(input)
            ?? throw new InvalidOperationException("The photo could not be decoded.");
        using var pixels = Decode(codec, maxPixelWidth, maxPixelHeight, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        // Avalonia copies these pixels; neither an encoded EXIF tag nor the temporary Skia bitmap is retained.
        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.GetPixels(),
            new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.RowBytes);
    }

    internal static SKBitmap Decode(SKCodec codec, int maxPixelWidth, int maxPixelHeight, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (width, height) = GetOrientedSize(codec.Info.Width, codec.Info.Height, codec.EncodedOrigin);
        var scale = Math.Min(1d, Math.Min((double)Math.Max(1, maxPixelWidth) / width, (double)Math.Max(1, maxPixelHeight) / height));
        var targetWidth = Math.Max(1, (int)Math.Round(width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(height * scale));
        var dimensions = codec.GetScaledDimensions((float)scale);
        var decoded = SKBitmap.Decode(codec, new SKImageInfo(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("The photo could not be decoded.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (codec.EncodedOrigin == SKEncodedOrigin.TopLeft && decoded.Width == targetWidth && decoded.Height == targetHeight)
            {
                var result = decoded;
                decoded = null; // Transfer ownership without allocating a second full-size raster.
                return result;
            }
            var oriented = GetOrientedSize(decoded.Width, decoded.Height, codec.EncodedOrigin);
            var output = new SKBitmap(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            try
            {
                using var canvas = new SKCanvas(output);
                canvas.Clear(SKColors.Transparent);
                canvas.Scale((float)targetWidth / oriented.Width, (float)targetHeight / oriented.Height);
                ApplyExifOrientation(canvas, decoded.Width, decoded.Height, codec.EncodedOrigin);
                using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
                canvas.DrawBitmap(decoded, 0, 0, paint);
                cancellationToken.ThrowIfCancellationRequested();
                return output;
            }
            catch { output.Dispose(); throw; }
        }
        finally { decoded?.Dispose(); }
    }

    internal static (int Width, int Height) GetOrientedSize(int width, int height, SKEncodedOrigin origin) =>
        origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom
            ? (height, width) : (width, height);

    internal static void ApplyExifOrientation(SKCanvas canvas, int width, int height, SKEncodedOrigin origin)
    {
        var orientation = origin switch
        {
            SKEncodedOrigin.TopRight => Matrix(-1, 0, width, 0, 1, 0),
            SKEncodedOrigin.BottomRight => Matrix(-1, 0, width, 0, -1, height),
            SKEncodedOrigin.BottomLeft => Matrix(1, 0, 0, 0, -1, height),
            SKEncodedOrigin.LeftTop => Matrix(0, 1, 0, 1, 0, 0),
            SKEncodedOrigin.RightTop => Matrix(0, -1, height, 1, 0, 0),
            SKEncodedOrigin.RightBottom => Matrix(0, -1, height, -1, 0, width),
            SKEncodedOrigin.LeftBottom => Matrix(0, 1, 0, -1, 0, width),
            _ => SKMatrix.Identity
        };
        canvas.Concat(ref orientation);
    }

    private static SKMatrix Matrix(float xx, float xy, float x, float yx, float yy, float y) => new()
    {
        ScaleX = xx, SkewX = xy, TransX = x, SkewY = yx, ScaleY = yy, TransY = y, Persp2 = 1
    };
}
