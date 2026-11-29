using System.Text;

namespace Albuminator.Tests;

internal static class ExifPhotoFixture
{
    public static void AddTo(string path, int? orientation = null, string? timestamp = null,
        string? offset = null, string? subseconds = null, double? latitude = null, double? longitude = null,
        string? latitudeRef = "N", string? longitudeRef = "E", bool zeroDenominator = false)
    {
        using var tiff = new MemoryStream();
        using var writer = new BinaryWriter(tiff, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("II"));
        writer.Write((ushort)42);
        writer.Write(0u); // IFD0 offset, patched after writing the child directories.
        var root = new List<Entry>();
        if (orientation.HasValue) root.Add(new Entry(0x112, 3, 1, BitConverter.GetBytes((ushort)orientation.Value)));

        var exif = new List<Entry>();
        if (timestamp is not null) exif.Add(Ascii(0x9003, timestamp));
        if (offset is not null) exif.Add(Ascii(0x9011, offset));
        if (subseconds is not null) exif.Add(Ascii(0x9291, subseconds));
        if (exif.Count > 0) root.Add(new Entry(0x8769, 4, 1, BitConverter.GetBytes(WriteIfd(exif))));

        var gps = new List<Entry>();
        if (latitude.HasValue) gps.Add(Coordinate(2, latitude.Value));
        if (longitude.HasValue) gps.Add(Coordinate(4, longitude.Value));
        if (latitudeRef is not null) gps.Add(Ascii(1, latitudeRef));
        if (longitudeRef is not null) gps.Add(Ascii(3, longitudeRef));
        if (gps.Count > 0) root.Add(new Entry(0x8825, 4, 1, BitConverter.GetBytes(WriteIfd(gps))));

        var rootOffset = WriteIfd(root);
        tiff.Position = 4;
        writer.Write(rootOffset);
        var original = File.ReadAllBytes(path);
        using var output = File.Create(path);
        using var jpeg = new BinaryWriter(output);
        jpeg.Write(original, 0, 2); // SOI
        jpeg.Write((byte)0xff);
        jpeg.Write((byte)0xe1); // APP1
        var length = checked((ushort)(2 + 6 + tiff.Length));
        jpeg.Write((byte)(length >> 8));
        jpeg.Write((byte)length);
        jpeg.Write(Encoding.ASCII.GetBytes("Exif\0\0"));
        jpeg.Write(tiff.ToArray());
        jpeg.Write(original, 2, original.Length - 2);

        uint WriteIfd(List<Entry> entries)
        {
            entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
            var start = checked((uint)tiff.Position);
            var dataOffset = start + 2 + (uint)entries.Count * 12 + 4;
            writer.Write((ushort)entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.Tag);
                writer.Write(entry.Type);
                writer.Write(entry.Count);
                if (entry.Data.Length <= 4)
                {
                    writer.Write(entry.Data);
                    writer.Write(new byte[4 - entry.Data.Length]);
                }
                else
                {
                    writer.Write(dataOffset);
                    dataOffset += (uint)entry.Data.Length;
                }
            }
            writer.Write(0u); // No next IFD.
            foreach (var entry in entries.Where(entry => entry.Data.Length > 4)) writer.Write(entry.Data);
            return start;
        }

        Entry Coordinate(ushort tag, double value)
        {
            var degrees = (uint)value;
            var minutes = (uint)((value - degrees) * 60);
            var seconds = (uint)Math.Round(((value - degrees) * 60 - minutes) * 60 * 10000);
            using var data = new MemoryStream();
            using var rationals = new BinaryWriter(data);
            rationals.Write(degrees);
            rationals.Write(zeroDenominator ? 0u : 1u);
            rationals.Write(minutes);
            rationals.Write(1u);
            rationals.Write(seconds);
            rationals.Write(10000u);
            return new Entry(tag, 5, 3, data.ToArray());
        }
    }

    private static Entry Ascii(ushort tag, string value)
    {
        var data = Encoding.ASCII.GetBytes(value + "\0");
        return new Entry(tag, 2, (uint)data.Length, data);
    }

    private sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Data);
}
