using System.Runtime.CompilerServices;
using Albuminator.Models;
using Albuminator.Services;

namespace Albuminator.Tests;

// Never loads application settings or constructs a network-backed client.
internal sealed class FakePhotoAnalyzer(Func<int, string, CancellationToken, Task>? beforeYield = null) : IPhotoAnalyzer
{
    public async IAsyncEnumerable<AnalyzedPicture> AnalyzeAsync(IReadOnlyList<Picture> pictures, string workingDirectory,
        IProgress<string>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var index = 0; index < pictures.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (beforeYield is not null) await beforeYield(index, workingDirectory, cancellationToken);
            progress?.Report($"Mock analysis: {index + 1} of {pictures.Count}");
            yield return new AnalyzedPicture($"picture-{index}", pictures[index].Path, $"Mock title {index}", $"Mock description {index}", "", "Mock photography analysis", 0);
        }
    }
}
