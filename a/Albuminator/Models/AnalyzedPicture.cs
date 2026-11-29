namespace Albuminator.Models;

public sealed record AnalyzedPicture(
    string Id,
    string OriginalPath,
    string Title,
    string Description,
    string InterestingDetails,
    string PhotographyAnalysis,
    int RelativeRotation,
    int OriginalRotation = 0,
    bool OriginalMirrored = false,
    PhotoLocation? Location = null,
    string? Timestamp = null,
    PhotoDimensions? Dimensions = null,
    string? ImageId = null);
