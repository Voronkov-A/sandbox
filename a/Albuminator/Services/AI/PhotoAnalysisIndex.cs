using System.Text;
using System.Text.Json;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

internal sealed class PhotoAnalysisIndex : IAsyncDisposable
{
    private readonly FileStream _stream;
    private readonly Dictionary<string, (long Offset, int Length)> _offsets;
    public string[] Ids => _offsets.Keys.ToArray();
    private PhotoAnalysisIndex(FileStream stream, Dictionary<string, (long, int)> offsets) { _stream = stream; _offsets = offsets; }
    public static async Task<PhotoAnalysisIndex> OpenAsync(string path, CancellationToken token)
    {
        var offsets = new Dictionary<string, (long, int)>(StringComparer.Ordinal);
        long offset = 0;
        using var reader = new StreamReader(path, Encoding.UTF8);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, CheckpointStore.JsonOptions) ?? throw new InvalidDataException("A picture analysis is missing.");
            var length = Encoding.UTF8.GetByteCount(line);
            if (!offsets.TryAdd(picture.Id, (offset, length))) throw new InvalidDataException("Picture IDs must be unique.");
            offset += length + 1;
        }
        return new PhotoAnalysisIndex(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, true), offsets);
    }
    public async Task<AnalyzedPicture> ReadAsync(string id, CancellationToken token)
    {
        var reference = _offsets[id]; var bytes = new byte[reference.Length]; _stream.Position = reference.Offset;
        await _stream.ReadExactlyAsync(bytes, token);
        return JsonSerializer.Deserialize<AnalyzedPicture>(bytes, CheckpointStore.JsonOptions) ?? throw new InvalidDataException("A picture analysis is missing.");
    }
    public ValueTask DisposeAsync() => _stream.DisposeAsync();
}
