using SkiaSharp;

namespace Picshare.Tests;

internal static class ExifImageFixture
{
    public static byte[] Jpeg(int? orientation)
    {
        using var bitmap = new SKBitmap(80, 40);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint())
        {
            SKColor[] colors = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow];
            for (var index = 0; index < colors.Length; index++)
            {
                paint.Color = colors[index];
                canvas.DrawRect(index % 2 * 40, index / 2 * 20, 40, 20, paint);
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = encoded.ToArray();
        if (orientation is null) return jpeg;
        // APP1: Exif, little-endian TIFF header, one SHORT orientation tag.
        byte[] exif = [0xff, 0xe1, 0, 34, 69, 120, 105, 102, 0, 0, 73, 73, 42, 0, 8, 0, 0, 0,
            1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
        return jpeg.Take(2).Concat(exif).Concat(jpeg.Skip(2)).ToArray();
    }

    public static void AssertCorners(SKBitmap bitmap, int orientation, int customRotation = 0)
    {
        // Expected displayed quadrants, independently enumerated for all eight EXIF orientations.
        var order = orientation switch
        {
            2 => new[] { 1, 0, 3, 2 }, 3 => [3, 2, 1, 0], 4 => [2, 3, 0, 1],
            5 => [0, 2, 1, 3], 6 => [2, 0, 3, 1], 7 => [3, 1, 2, 0], 8 => [1, 3, 0, 2],
            _ => [0, 1, 2, 3]
        };
        for (var angle = 0; angle < customRotation; angle += 90)
            order = [order[2], order[0], order[3], order[1]];
        SKColor[] colors = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow];
        for (var index = 0; index < 4; index++)
        {
            var actual = bitmap.GetPixel(bitmap.Width * (index % 2 == 0 ? 1 : 3) / 4,
                bitmap.Height * (index / 2 == 0 ? 1 : 3) / 4);
            var expected = colors[order[index]];
            Assert.True(Math.Abs(actual.Red - expected.Red) < 45 && Math.Abs(actual.Green - expected.Green) < 45 &&
                Math.Abs(actual.Blue - expected.Blue) < 45, $"EXIF {orientation}, rotation {customRotation}, corner {index}: {actual}, expected {expected}");
        }
    }
}
