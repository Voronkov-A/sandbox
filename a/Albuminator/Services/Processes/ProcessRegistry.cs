namespace Albuminator.Services.Processes;

public sealed class ProcessRegistry(string path)
{
    private readonly CheckpointStore _store = new(Path.GetDirectoryName(Path.GetFullPath(path))!);
    private readonly string _name = Path.GetFileName(path);
    public static ProcessRegistry ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Albuminator", "pending-process.json"));
    public Task<string?> ReadAsync(CancellationToken token = default) => _store.ReadAsync<string>(_name, token);
    public Task SetAsync(string albumDirectory) => _store.WriteAsync(_name, Path.GetFullPath(albumDirectory));
    public async Task ClearAsync(string albumDirectory)
    {
        if (await ReadAsync() != Path.GetFullPath(albumDirectory)) return;
        await _store.WriteAsync<string?>(_name, null);
    }
}
