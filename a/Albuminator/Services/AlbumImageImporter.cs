using System.Globalization;
using Albuminator.Services.Processes;

namespace Albuminator.Services;

public sealed record ImageImportItem(SourceSnapshot Source, string FileName);
public sealed record ImageImportPlan(ImageImportItem[] Images);

public static class AlbumImageImporter
{
    public static string? ValidatePrefix(string prefix) =>
        AlbumCreator.ValidateName(prefix + "200001010000000000.MP.jpeg") is { } error ? "Invalid image prefix. " + error : null;

    public static async Task CopyAsync(AlbumProcessContext context, CancellationToken cancellationToken)
    {
        var imagesDirectory = Path.Combine(context.AlbumDirectory, "img");
        Directory.CreateDirectory(imagesDirectory);
        if ((File.GetAttributes(imagesDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The album image directory cannot be a directory link.");
        if (context.Checkpoint.ImagesCopied)
        {
            foreach (var image in context.Checkpoint.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.Equals(Path.GetDirectoryName(image.Path), imagesDirectory,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new InvalidDataException("A saved album image path is outside the image directory.");
                CheckUnchanged(image, "An album image changed or disappeared. Restore it before resuming.", rejectLinks: true);
            }
            context.Report("Album images ready", 10, context.Checkpoint.Sources.Select(image => image.Path).ToArray());
            return;
        }

        await context.SaveStateAsync("copy", "running", cancellationToken);
        var plan = await context.Store.ReadAsync<ImageImportPlan>("copy-plan.json", cancellationToken);
        if (plan is null)
        {
            var entries = new List<ImportSource>();
            foreach (var source in context.Checkpoint.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                context.Report($"Reading image metadata: {entries.Count + 1:N0} of {context.Checkpoint.Sources.Length:N0}",
                    2d * entries.Count / Math.Max(1, context.Checkpoint.Sources.Length));
                CheckUnchanged(source, "A source picture changed or disappeared before copying. Restore it before resuming.");
                using var input = File.OpenRead(source.Path);
                var metadata = PhotoMetadataReader.Read(input);
                var modified = source.LastWriteUtc?.ToLocalTime();
                entries.Add(new ImportSource(source, WallClock(metadata.Timestamp), modified));
            }
            // Version 1 may already contain results keyed by the original selection index.
            if (context.Checkpoint.Version >= 2) entries.Sort(Compare);
            var counters = new Dictionary<string, int>(StringComparer.Ordinal);
            DateTime? previous = null;
            plan = new ImageImportPlan(entries.Select(entry =>
            {
                var timestamp = entry.MetadataTimestamp ?? entry.ModifiedAt ?? previous ?? DateTime.UnixEpoch;
                previous = timestamp;
                var second = timestamp.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                var index = counters.GetValueOrDefault(second);
                if (index > 9999) throw new IOException("More than 10,000 pictures share one timestamp; a four-digit filename index cannot represent them.");
                counters[second] = index + 1;
                var name = context.Checkpoint.ImagePrefix + second + index.ToString("D4", CultureInfo.InvariantCulture) + Extension(entry.Source.Path);
                if (AlbumCreator.ValidateName(name) is { } error) throw new IOException("An album image name is invalid. " + error);
                return new ImageImportItem(entry.Source, name);
            }).ToArray());
            await context.Store.WriteAsync("copy-plan.json", plan, cancellationToken);
        }

        var copied = new List<SourceSnapshot>();
        foreach (var item in plan.Images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.FileName != Path.GetFileName(item.FileName) || AlbumCreator.ValidateName(item.FileName) is not null)
                throw new InvalidDataException("The saved image-copy plan contains an invalid filename.");
            var destination = Path.Combine(imagesDirectory, item.FileName);
            var receiptName = $"copies/picture-{copied.Count}.json";
            var receipt = await context.Store.ReadAsync<SourceSnapshot>(receiptName, cancellationToken);
            if (File.Exists(destination))
            {
                if (receipt is null || receipt.Path != destination)
                    throw new IOException("An unexpected file exists in the album image directory. It has not been overwritten.");
                CheckUnchanged(receipt, "A copied album image changed. Restore it before resuming.", rejectLinks: true);
                copied.Add(receipt);
            }
            else
            {
                CheckUnchanged(item.Source, "A picture still waiting to be copied changed or disappeared. Restore it before resuming.");
                var temporary = context.Store.PathFor($"copy-image-{copied.Count}.tmp");
                try
                {
                    await using (var input = new FileStream(item.Source.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
                        FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024,
                        FileOptions.Asynchronous | FileOptions.WriteThrough))
                    {
                        await input.CopyToAsync(output, cancellationToken);
                        await output.FlushAsync(cancellationToken);
                        output.Flush(true);
                    }
                    CheckUnchanged(item.Source, "A source picture changed while being copied. Restore it before resuming.");
                    if (item.Source.LastWriteUtc is { } modified) File.SetLastWriteTimeUtc(temporary, modified);
                    var file = new FileInfo(temporary);
                    receipt = new SourceSnapshot(destination, file.Length, file.LastWriteTimeUtc);
                    // Commit the receipt before the rename, so even a crash between these steps is recoverable.
                    await context.Store.WriteAsync(receiptName, receipt, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    File.Move(temporary, destination);
                    copied.Add(receipt);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            context.Report($"Copying images: {copied.Count:N0} of {plan.Images.Length:N0} saved", 2 + 8d * copied.Count / Math.Max(1, plan.Images.Length));
        }
        await context.SaveCopiedImagesAsync(copied.ToArray(), cancellationToken);
        context.Report("All images copied; preparing AI analysis", 10, copied.Select(image => image.Path).ToArray());
    }

    private static void CheckUnchanged(SourceSnapshot snapshot, string message, bool rejectLinks = false)
    {
        var file = new FileInfo(snapshot.Path);
        if (!file.Exists || snapshot.Length is { } length && file.Length != length ||
            snapshot.LastWriteUtc is { } modified && file.LastWriteTimeUtc != modified ||
            rejectLinks && file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException(message);
    }

    private static int Compare(ImportSource left, ImportSource right)
    {
        var leftTime = left.MetadataTimestamp ?? left.ModifiedAt;
        var rightTime = right.MetadataTimestamp ?? right.ModifiedAt;
        if (leftTime is { } l && rightTime is { } r)
        {
            var comparison = l.CompareTo(r);
            if (comparison != 0) return comparison;
        }
        var name = Path.GetFileName(left.Source.Path).CompareTo(Path.GetFileName(right.Source.Path));
        return name != 0 ? name : left.Source.Path.CompareTo(right.Source.Path);
    }

    private static DateTime? WallClock(string? timestamp)
    {
        if (timestamp is null || timestamp.Length < 19) return null;
        // Preserve the camera's recorded wall clock for names, including when an offset is known.
        var clock = timestamp.Length > 19 && timestamp[19] == '.' ? timestamp[..Math.Min(timestamp.Length, 27)] : timestamp[..19];
        clock = clock.TrimEnd('Z');
        var offset = clock.IndexOfAny(['+', '-'], 19);
        if (offset >= 0) clock = clock[..offset];
        return DateTime.TryParse(clock, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;
    }

    private static string Extension(string path)
    {
        var extension = Path.GetExtension(path);
        var stem = Path.GetFileNameWithoutExtension(path);
        return stem.EndsWith(".MP", StringComparison.OrdinalIgnoreCase) ? stem[^3..] + extension : extension;
    }

    private sealed record ImportSource(SourceSnapshot Source, DateTime? MetadataTimestamp, DateTime? ModifiedAt);
}
