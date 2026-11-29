using System.Text;
using Albuminator.Services;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class ThumbnailOrientationTests
{
    [Theory]
    [InlineData(1, "RGBY")]
    [InlineData(2, "GRYB")]
    [InlineData(3, "YBGR")]
    [InlineData(4, "BYRG")]
    [InlineData(5, "RBGY")]
    [InlineData(6, "BRYG")]
    [InlineData(7, "YGBR")]
    [InlineData(8, "GYRB")]
    public void AppliesAllExifOrientationsToTheThumbnailPixels(int orientation, string expectedCorners)
    {
        using var directory = new TestDirectory();
        var path = System.IO.Path.Combine(directory.Path, "oriented.jpg");
        using var source = new SKBitmap(80, 40);
        using (var canvas = new SKCanvas(source))
        using (var paint = new SKPaint())
        {
            var colors = new[] { SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow };
            for (var i = 0; i < 4; i++)
            {
                paint.Color = colors[i];
                canvas.DrawRect(i % 2 * 40, i / 2 * 20, 40, 20, paint);
            }
        }
        using var image = SKImage.FromBitmap(source);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        using (var output = File.Create(path))
        using (var writer = new BinaryWriter(output))
        {
            var bytes = jpeg.ToArray();
            writer.Write(bytes, 0, 2); // SOI
            writer.Write(new byte[] { 0xff, 0xe1, 0, 34 }); // APP1, 32 bytes plus segment length
            writer.Write(Encoding.ASCII.GetBytes("Exif\0\0II"));
            writer.Write((ushort)42);
            writer.Write(8u); // first IFD
            writer.Write((ushort)1); // one entry
            writer.Write((ushort)0x112); // orientation
            writer.Write((ushort)3); // SHORT
            writer.Write(1u);
            writer.Write((ushort)orientation);
            writer.Write((ushort)0);
            writer.Write(0u); // no next IFD
            writer.Write(bytes, 2, bytes.Length - 2);
        }

        using var thumbnail = SKBitmap.Decode(ThumbnailDecoder.Create(path, default));
        Assert.Equal(orientation >= 5 ? 40 : 80, thumbnail.Width);
        Assert.Equal(orientation >= 5 ? 80 : 40, thumbnail.Height);
        var corners = new[]
        {
            thumbnail.GetPixel(5, 5), thumbnail.GetPixel(thumbnail.Width - 6, 5),
            thumbnail.GetPixel(5, thumbnail.Height - 6), thumbnail.GetPixel(thumbnail.Width - 6, thumbnail.Height - 6)
        };
        Assert.Equal(expectedCorners, new string(corners.Select(IdentifyColor).ToArray()));
        foreach (var rotation in new[] { 90, 180, 270 })
        {
            using var corrected = SKBitmap.Decode(ThumbnailDecoder.Create(path, default, 384, rotation));
            var expected = rotation switch
            {
                90 => new string([expectedCorners[2], expectedCorners[0], expectedCorners[3], expectedCorners[1]]),
                180 => new string([expectedCorners[3], expectedCorners[2], expectedCorners[1], expectedCorners[0]]),
                _ => new string([expectedCorners[1], expectedCorners[3], expectedCorners[0], expectedCorners[2]])
            };
            var actual = new[] { corrected.GetPixel(5, 5), corrected.GetPixel(corrected.Width - 6, 5),
                corrected.GetPixel(5, corrected.Height - 6), corrected.GetPixel(corrected.Width - 6, corrected.Height - 6) };
            Assert.Equal(expected, new string(actual.Select(IdentifyColor).ToArray()));
        }
    }

    private static char IdentifyColor(SKColor color)
    {
        if (color.Red > 180 && color.Green > 180 && color.Blue < 80) return 'Y';
        if (color.Red > 180 && color.Green < 80 && color.Blue < 80) return 'R';
        if (color.Green > 180 && color.Red < 80 && color.Blue < 80) return 'G';
        if (color.Blue > 180 && color.Red < 80 && color.Green < 80) return 'B';
        throw new Xunit.Sdk.XunitException($"Unexpected corner color: {color}");
    }
}
