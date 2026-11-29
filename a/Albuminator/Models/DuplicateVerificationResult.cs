namespace Albuminator.Models;

public sealed record VerifiedDuplicateGroup(string[] PictureIds, string RepresentativePictureId);

public sealed record DuplicateVerificationResult(string Status, VerifiedDuplicateGroup[] Groups,
    string[] SingletonPictureIds, string[] UnresolvedPictureIds, string? StopReason)
{
    public static DuplicateVerificationResult Empty { get; } = new("complete", [], [], [], null);
}
