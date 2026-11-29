using System.Text;
using Albuminator.Services.AI;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class AiPhotoImageEncoderTests
{
    [Theory]
    [InlineData(4000, 2000, 768, 768, 384)]
    [InlineData(200, 800, 768, 192, 768)]
    [InlineData(40, 20, 768, 768, 384)]
    [InlineData(800, 400, 512, 512, 256)]
    public void UsesConfiguredExactMaximumSideAndPreservesAspectRatio(int width, int height, int maximum, int expectedWidth, int expectedHeight)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage(width: width, height: height);
        var original = File.ReadAllBytes(path);
        var encoded = AiPhotoImageEncoder.Encode(path, maximum, default);
        using var bitmap = SKBitmap.Decode(encoded.JpegBytes);
        Assert.Equal(expectedWidth, bitmap.Width);
        Assert.Equal(expectedHeight, bitmap.Height);
        Assert.False(encoded.HasOrientationMetadata);
        Assert.Equal(0, encoded.Metadata.OriginalRotation);
        Assert.False(encoded.Metadata.OriginalMirrored);
        Assert.Equal(Albuminator.Services.PhotoMetadataReader.ModifiedTimestamp(path), encoded.Metadata.Timestamp);
        Assert.Null(encoded.Metadata.Location);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(1, "RGBY", 0, false, 0)]
    [InlineData(2, "GRYB", 0, true, 0)]
    [InlineData(3, "YBGR", 180, false, 0)]
    [InlineData(4, "BYRG", 180, true, 0)]
    [InlineData(5, "RBGY", 270, true, 0)]
    [InlineData(6, "BRYG", 90, false, 0)]
    [InlineData(7, "YGBR", 90, true, 0)]
    [InlineData(8, "GYRB", 270, false, 0)]
    [InlineData(6, "YBGR", 90, false, 90)]
    [InlineData(2, "RBGY", 0, true, 270)]
    public void AppliesAllExifRotationsAndMirrorsRemovesMetadataAndRecognizesAnUprightTag(int orientation, string expected,
        int originalRotation, bool originalMirrored, int relativeRotation)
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
            writer.Write(bytes, 0, 2);
            writer.Write(new byte[] { 0xff, 0xe1, 0, 34 });
            writer.Write(Encoding.ASCII.GetBytes("Exif\0\0II"));
            writer.Write((ushort)42);
            writer.Write(8u);
            writer.Write((ushort)1);
            writer.Write((ushort)0x112);
            writer.Write((ushort)3);
            writer.Write(1u);
            writer.Write((ushort)orientation);
            writer.Write((ushort)0);
            writer.Write(0u);
            writer.Write(bytes, 2, bytes.Length - 2);
        }
        var original = File.ReadAllBytes(path);
        var encoded = AiPhotoImageEncoder.Encode(path, 768, default, relativeRotation);
        Assert.True(encoded.HasOrientationMetadata);
        Assert.Equal(originalRotation, encoded.Metadata.OriginalRotation);
        Assert.Equal(originalMirrored, encoded.Metadata.OriginalMirrored);
        using var result = SKBitmap.Decode(encoded.JpegBytes);
        var swapAxes = (orientation >= 5) ^ (relativeRotation is 90 or 270);
        Assert.Equal(swapAxes ? 384 : 768, result.Width);
        Assert.Equal(swapAxes ? 768 : 384, result.Height);
        var colorsAtCorners = new[]
        {
            result.GetPixel(40, 40), result.GetPixel(result.Width - 41, 40),
            result.GetPixel(40, result.Height - 41), result.GetPixel(result.Width - 41, result.Height - 41)
        };
        var cornerIds = colorsAtCorners.Select(color => color.Red > 180 && color.Green > 180 ? 'Y' :
            color.Red > 180 ? 'R' : color.Green > 180 ? 'G' : 'B').ToArray();
        Assert.Equal(expected, new string(cornerIds));
        using var encodedStream = new MemoryStream(encoded.JpegBytes);
        Assert.DoesNotContain(ImageMetadataReader.ReadMetadata(encodedStream).OfType<ExifIfd0Directory>(),
            metadata => metadata.ContainsTag(ExifDirectoryBase.TagOrientation));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void CancellationAndCorruptInputDoNotModifySourceFiles()
    {
        using var directory = new TestDirectory();
        var path = System.IO.Path.Combine(directory.Path, "invalid.jpg");
        File.WriteAllText(path, "invalid image");
        Assert.Throws<InvalidDataException>(() => AiPhotoImageEncoder.Encode(path, 768, default));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AiPhotoImageEncoder.Encode(path, 768, cancellation.Token));
        Assert.Equal("invalid image", File.ReadAllText(path));
    }
}
