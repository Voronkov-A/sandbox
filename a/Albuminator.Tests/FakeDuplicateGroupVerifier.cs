using Albuminator.Models;
using Albuminator.Services;

namespace Albuminator.Tests;

internal sealed class FakeDuplicateGroupVerifier(
    DuplicateVerificationResult? result = null,
    Func<string, string, string, CancellationToken, Task>? beforeReturn = null) : IDuplicateGroupVerifier
{
    public async Task<DuplicateVerificationResult> VerifyAsync(string analysesPath, string candidatesPath,
        string workingDirectory, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (beforeReturn is not null) await beforeReturn(analysesPath, candidatesPath, workingDirectory, cancellationToken);
        return result ?? DuplicateVerificationResult.Empty;
    }
}
