using Albuminator.Models;
namespace Albuminator.Services;

public interface ICategoryNormalizer
{
    Task<CategoryNormalizationResult> NormalizeAsync(string analysesPath, string workingDirectory,
        IProgress<string>? progress, CancellationToken cancellationToken);
}
