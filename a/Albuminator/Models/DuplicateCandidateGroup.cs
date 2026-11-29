namespace Albuminator.Models;

public sealed record DuplicateCandidateGroup(
    string[] PictureIds,
    string RepresentativePictureId,
    string Description);
