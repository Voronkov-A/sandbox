using Albuminator.Models;
namespace Albuminator.Services;

public interface IGlobalImageRanker
{
    Task<GlobalRankingResult> RankAsync(string analysesPath, BestPictureSelectionResult selection, CategoryNormalizationResult categories,
        string workingDirectory, IProgress<string>? progress, CancellationToken token);
}
