namespace Albuminator.Services.AI;

public interface IAiResultCheckpoint
{
    IAsyncEnumerable<string> ReadValidatedOutputLinesAsync(string fileId, Action<string> validate, CancellationToken cancellationToken);
}
