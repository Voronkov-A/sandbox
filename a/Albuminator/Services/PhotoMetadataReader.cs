using System.Globalization;
using Albuminator.Models;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Albuminator.Services;

public static class PhotoMetadataReader
{
    public static string? ModifiedTimestamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? file.LastWriteTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture) : null;
    }

    public static PhotoMetadata Read(Stream source)
    {
        IReadOnlyList<MetadataExtractor.Directory> directories;
        try { directories = ImageMetadataReader.ReadMetadata(source); }
        catch (ImageProcessingException) { return new PhotoMetadata(); }

        var orientation = 0;
        foreach (var directory in directories.OfType<ExifIfd0Directory>())
        {
            if (directory.TryGetInt32(ExifDirectoryBase.TagOrientation, out var value) && value is >= 1 and <= 8)
            {
                orientation = value;
                break;
            }
        }

        // A horizontal reflection followed by this clockwise rotation reproduces EXIF orientation.
        var rotation = orientation switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 };
        var mirrored = orientation is 2 or 4 or 5 or 7;
        var timestamp = directories.OfType<ExifSubIfdDirectory>()
            .Select(ReadTimestamp).FirstOrDefault(value => value is not null);
        PhotoLocation? location = null;
        foreach (var gps in directories.OfType<GpsDirectory>())
        {
            if (gps.GetString(GpsDirectory.TagLatitudeRef) is not ("N" or "S") ||
                gps.GetString(GpsDirectory.TagLongitudeRef) is not ("E" or "W")) continue;
            if (gps.TryGetGeoLocation(out var point) && double.IsFinite(point.Latitude) && double.IsFinite(point.Longitude) &&
                point.Latitude is >= -90 and <= 90 && point.Longitude is >= -180 and <= 180)
            {
                location = new PhotoLocation(point.Latitude, point.Longitude);
                break;
            }
        }
        return new PhotoMetadata(timestamp, location, rotation, mirrored, orientation != 0);
    }

    private static string? ReadTimestamp(ExifSubIfdDirectory directory)
    {
        if (!DateTime.TryParseExact(directory.GetString(ExifDirectoryBase.TagDateTimeOriginal)?.Trim(),
                "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;

        var timestamp = date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var offset = directory.GetString(ExifDirectoryBase.TagTimeZoneOriginal)?.Trim();
        var hasOffset = DateTimeOffset.TryParseExact(timestamp + offset, "yyyy-MM-dd'T'HH:mm:sszzz",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        var fraction = directory.GetString(ExifDirectoryBase.TagSubsecondTimeOriginal)?.Trim();
        if (!string.IsNullOrEmpty(fraction) && fraction.All(char.IsAsciiDigit))
            timestamp += "." + fraction[..Math.Min(7, fraction.Length)];

        // A camera time without an offset is deliberately left unspecified, never interpreted in the host timezone.
        return timestamp + (hasOffset ? offset : "");
    }
}
