using Albuminator.Models;
using Albuminator.Services.AI;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Albuminator.Tests;

public sealed class PhotoMetadataTests
{
    [Theory]
    [InlineData("+09:00", "123456", "2026-11-28T06:15:30.123456+09:00")]
    [InlineData("-03:30", null, "2026-11-28T06:15:30-03:30")]
    [InlineData("+00:00", null, "2026-11-28T06:15:30+00:00")]
    [InlineData(null, null, "2026-11-28T06:15:30")]
    [InlineData("invalid", "bad", "2026-11-28T06:15:30")]
    [InlineData("+25:00", null, "2026-11-28T06:15:30")]
    public void PreservesCaptureTimeAndOnlyUsesAnExplicitValidOffset(string? offset, string? subseconds, string expected)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, timestamp: "2026:11:28 06:15:30", offset: offset, subseconds: subseconds);
        var original = File.ReadAllBytes(path);
        var prepared = AiPhotoImageEncoder.Encode(path, 768, default);
        Assert.Equal(expected, prepared.Metadata.Timestamp);
        Assert.Equal(original, File.ReadAllBytes(path));
        AssertCaptureMetadataRemoved(prepared);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0000:00:00 00:00:00")]
    [InlineData("2026:02:30 06:15:30")]
    [InlineData("not a timestamp")]
    public void MissingOrInvalidCaptureTimeFallsBackToFileModificationTime(string? timestamp)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, timestamp: timestamp, offset: "+09:00");
        File.SetLastWriteTimeUtc(path, new DateTime(2021, 4, 5, 6, 7, 8, DateTimeKind.Utc));
        Assert.Equal("2021-04-05T06:07:08.0000000Z", AiPhotoImageEncoder.Encode(path, 768, default).Metadata.Timestamp);
    }

    [Theory]
    [InlineData("N", "E", 35.5, 138.75)]
    [InlineData("S", "W", -35.5, -138.75)]
    [InlineData("N", "W", 35.5, -138.75)]
    public void CoordinatesHaveTheCorrectHemisphereAndMetadataIsRemoved(string latitudeRef, string longitudeRef,
        double expectedLatitude, double expectedLongitude)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, latitude: 35.5, longitude: 138.75, latitudeRef: latitudeRef, longitudeRef: longitudeRef);
        var original = File.ReadAllBytes(path);
        var prepared = AiPhotoImageEncoder.Encode(path, 768, default);
        Assert.Equal(new PhotoLocation(expectedLatitude, expectedLongitude), prepared.Metadata.Location);
        Assert.Equal(original, File.ReadAllBytes(path));
        AssertCaptureMetadataRemoved(prepared);
    }

    [Fact]
    public void ZeroCoordinatesAreAValidLocation()
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, latitude: 0, longitude: 0);
        Assert.Equal(new PhotoLocation(0, 0), AiPhotoImageEncoder.Encode(path, 768, default).Metadata.Location);
    }

    [Theory]
    [InlineData(null, 138d, "N", "E", false)]
    [InlineData(35d, null, "N", "E", false)]
    [InlineData(35d, 138d, null, "E", false)]
    [InlineData(35d, 138d, "N", "invalid", false)]
    [InlineData(91d, 138d, "N", "E", false)]
    [InlineData(35d, 181d, "N", "E", false)]
    [InlineData(35d, 138d, "N", "E", true)]
    public void IncompleteOrInvalidGpsIsNullAndDoesNotDiscardValidCaptureTime(double? latitude, double? longitude,
        string? latitudeRef, string? longitudeRef, bool zeroDenominator)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, timestamp: "2026:11:28 06:15:30", latitude: latitude, longitude: longitude,
            latitudeRef: latitudeRef, longitudeRef: longitudeRef, zeroDenominator: zeroDenominator);
        var metadata = AiPhotoImageEncoder.Encode(path, 768, default).Metadata;
        Assert.Null(metadata.Location);
        Assert.Equal("2026-11-28T06:15:30", metadata.Timestamp);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void InvalidOrientationDefaultsToZeroAndDoesNotDiscardOtherMetadata(int orientation)
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        ExifPhotoFixture.AddTo(path, orientation, timestamp: "2026:11:28 06:15:30", latitude: 35, longitude: 138);
        var prepared = AiPhotoImageEncoder.Encode(path, 768, default);
        Assert.False(prepared.HasOrientationMetadata);
        Assert.Equal(0, prepared.Metadata.OriginalRotation);
        Assert.False(prepared.Metadata.OriginalMirrored);
        Assert.Equal("2026-11-28T06:15:30", prepared.Metadata.Timestamp);
        Assert.Equal(new PhotoLocation(35, 138), prepared.Metadata.Location);
    }

    private static void AssertCaptureMetadataRemoved(PreparedPhoto prepared)
    {
        using var source = new MemoryStream(prepared.JpegBytes);
        var directories = ImageMetadataReader.ReadMetadata(source);
        Assert.Empty(directories.OfType<ExifSubIfdDirectory>());
        Assert.Empty(directories.OfType<GpsDirectory>());
    }
}
