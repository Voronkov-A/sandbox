namespace Picshare.Services;

/// <summary>Persists orientation before grouping; when skipping is enabled, retries can reuse those orientations.</summary>
public sealed class AiPreparedDuplicateWorkflow(IAiOrientationDetector orientationDetector, IAiDuplicateDetector duplicateDetector,
    AiDuplicateOptions options, AiDuplicateDiagnostics? diagnostics = null)
{
    public async Task<IReadOnlyList<IReadOnlyList<string>>> FindDuplicatesAsync(
        IReadOnlyList<AiDuplicateCandidate> candidates, IReadOnlyList<AiRotationCandidate> orientations,
        Func<string, int, CancellationToken, Task<byte[]>> loadImage,
        Func<IReadOnlyDictionary<string, int>, CancellationToken, Task> persistRotations,
        string additionalPrompt, Action<AiRotationProgress>? orientationProgress,
        Action<AiDuplicateProgress>? duplicateProgress, CancellationToken cancellationToken)
    {
        if (candidates.Any(candidate => candidate.PhotoIds.Count == 0))
            throw new ArgumentException("Duplicate candidates must contain photos.", nameof(candidates));
        var fixedCandidates = candidates.Select(candidate => candidate with
        {
            BestPhotoId = candidate.PhotoIds.Contains(candidate.BestPhotoId, StringComparer.Ordinal)
                ? candidate.BestPhotoId : candidate.PhotoIds[0]
        }).ToList();
        if (!fixedCandidates.Select(candidate => candidate.BestPhotoId!).ToHashSet(StringComparer.Ordinal)
            .SetEquals(orientations.Select(candidate => candidate.PhotoId)))
            throw new ArgumentException("Orientation inputs must match the duplicate-group representatives.", nameof(orientations));
        var rotations = await Task.Run(() => new AiPhotoOrientationWorkflow(orientationDetector, options, diagnostics)
            .FindRotationsAsync(orientations, loadImage, "", orientationProgress, cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        // Deliberately retain the caller's context for the persistence/UI callback.
        if (rotations.Count > 0) await persistRotations(rotations, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() => new AiDuplicateDetectionWorkflow(duplicateDetector, options, diagnostics: diagnostics)
            .FindDuplicatesAsync(fixedCandidates, loadImage, additionalPrompt, duplicateProgress, cancellationToken), cancellationToken);
    }
}
