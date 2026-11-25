namespace Picshare.Services;

public sealed record AiPhotoOrientation(string PhotoId, int ClockwiseDegrees);

/// <summary>Reports the displayed image's clockwise orientation from upright, not the corrective rotation.</summary>
public interface IAiOrientationDetector
{
    Task<IReadOnlyList<AiPhotoOrientation>> DetectOrientationsAsync(
        IReadOnlyList<AiPhoto> photos, string additionalPrompt, CancellationToken cancellationToken);
}

public sealed record AiRotationCandidate(string PhotoId, int RotationDegrees, bool HasKnownOrientation);
public sealed record AiRotationProgress(int Batch, int BatchCount, int CompletedImages, int TotalImages);
