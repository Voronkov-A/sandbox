using Albuminator.Models;

namespace Albuminator.Services;

public interface IDuplicateCandidateFinder
{
    IAsyncEnumerable<DuplicateCandidateGroup> FindAsync(string analysesPath, string workingDirectory,
        IProgress<string>? progress, CancellationToken cancellationToken);
}
