using Albuminator.Models;

namespace Albuminator.Services;

public interface IDuplicateGroupVerifier
{
    Task<DuplicateVerificationResult> VerifyAsync(string analysesPath, string candidatesPath, string workingDirectory,
        IProgress<string>? progress, CancellationToken cancellationToken);
}
