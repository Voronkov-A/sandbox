using System.Runtime.CompilerServices;
using Albuminator.Models;
using Albuminator.Services;

namespace Albuminator.Tests;

internal sealed class FakeDuplicateCandidateFinder(
    IReadOnlyList<DuplicateCandidateGroup>? groups = null,
    Func<string, string, CancellationToken, Task>? beforeYield = null) : IDuplicateCandidateFinder
{
    public async IAsyncEnumerable<DuplicateCandidateGroup> FindAsync(string analysesPath, string workingDirectory,
        IProgress<string>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (beforeYield is not null) await beforeYield(analysesPath, workingDirectory, cancellationToken);
        foreach (var group in groups ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return group;
        }
    }
}
