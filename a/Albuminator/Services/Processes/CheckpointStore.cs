using System.Text.Json;

namespace Albuminator.Services.Processes;

public sealed class CheckpointStore
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public string DirectoryPath { get; }

    public CheckpointStore(string directory) => DirectoryPath = Path.GetFullPath(directory);

    public string PathFor(string name)
    {
        var path = Path.GetFullPath(Path.Combine(DirectoryPath, name));
        if (!path.StartsWith(DirectoryPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("A checkpoint path is outside the process directory.");
        return path;
    }

    public async Task<T?> ReadAsync<T>(string name, CancellationToken cancellationToken = default)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return File.Exists(path + ".previous")
            ? await ReadFileAsync<T>(path + ".previous", cancellationToken) : default;
        try { return await ReadFileAsync<T>(path, cancellationToken); }
        catch (JsonException) when (File.Exists(path + ".previous"))
        { return await ReadFileAsync<T>(path + ".previous", cancellationToken); }
    }

    public async Task WriteAsync<T>(string name, T value, CancellationToken cancellationToken = default)
    {
        var path = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output, value, JsonOptions, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Copy(path, path + ".previous", overwrite: true);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static async Task<T?> ReadFileAsync<T>(string path, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await JsonSerializer.DeserializeAsync<T>(input, JsonOptions, cancellationToken);
    }
}
