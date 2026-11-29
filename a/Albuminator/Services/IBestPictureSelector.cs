using Albuminator.Models;

namespace Albuminator.Services;

public interface IBestPictureSelector
{
    Task<BestPictureSelectionResult> SelectAsync(string analysesPath, DuplicateVerificationResult verification,
        string workingDirectory, IProgress<string>? progress, CancellationToken cancellationToken);
}
