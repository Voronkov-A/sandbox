using Albuminator.Models;

namespace Albuminator.Services;

public interface IPhotoAnalyzer
{
    IAsyncEnumerable<AnalyzedPicture> AnalyzeAsync(IReadOnlyList<Picture> pictures, string workingDirectory,
        IProgress<string>? progress, CancellationToken cancellationToken);
}

public class PhotoAnalysisException(string message) : Exception(message);

