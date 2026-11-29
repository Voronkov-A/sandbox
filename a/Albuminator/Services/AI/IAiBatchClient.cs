namespace Albuminator.Services.AI;

public sealed record AiBatchJob(string Id, string Status, string? OutputFileId = null,
    string? ErrorFileId = null, int Completed = 0, int Failed = 0, string[]? ErrorCodes = null);

// Keep the SDK boundary small so all communication tests can use an in-memory fake.
public interface IAiBatchClient
{
    Task<int> CountInputTokensAsync(System.Text.Json.JsonElement body, CancellationToken cancellationToken);
    Task<string> UploadAsync(Stream jsonLines, CancellationToken cancellationToken);
    Task<AiBatchJob> CreateAsync(string inputFileId, CancellationToken cancellationToken);
    Task<AiBatchJob?> FindByInputFileAsync(string inputFileId, CancellationToken cancellationToken);
    Task<AiBatchJob> GetAsync(string batchId, CancellationToken cancellationToken);
    IAsyncEnumerable<string> ReadOutputLinesAsync(string fileId, CancellationToken cancellationToken);
    Task CancelAsync(string batchId, CancellationToken cancellationToken);
    Task DeleteFileAsync(string fileId, CancellationToken cancellationToken);
}
