namespace Albuminator.Models;

public sealed record PhotoLocation(double Latitude, double Longitude);

public sealed record PhotoMetadata(
    string? Timestamp = null,
    PhotoLocation? Location = null,
    int OriginalRotation = 0,
    bool OriginalMirrored = false,
    bool HasOrientationMetadata = false);
