namespace Picshare.Services;

public interface IAiBestPhotoSelector
{
    Task<string> SelectBestAsync(IReadOnlyList<AiPhoto> photos, IReadOnlyList<string> criteria,
        string additionalPrompt, CancellationToken cancellationToken);
}

public sealed record AiDuplicateResolutionGroup(string GroupId, IReadOnlyList<string> PhotoIds, string? BestPhotoId = null);
public sealed record AiResolvedDuplicateGroup(string GroupId, string BestPhotoId);
public sealed record AiDuplicateResolutionProgress(int Group, int GroupCount, int Batch, int CompletedBatches, int TotalBatches);

public sealed record AiPhotoSelectionCriterion(string Id, string Name, string Description)
{
    public const string CustomIdPrefix = "custom-";
    public const int MaximumNameLength = 80;
    public const int MaximumDescriptionLength = 600;
    public static IReadOnlyList<AiPhotoSelectionCriterion> All { get; } = Array.AsReadOnly<AiPhotoSelectionCriterion>([
        new("focus", "Focus and depth of field", "Important details are sharp enough; the focus plane and depth of field suit the subject."),
        new("motion", "Motion rendering", "Compare camera shake, subject movement, and whether frozen action or intentional motion blur works better."),
        new("exposure", "Exposure and tonal detail", "Compare subject readability, useful shadow and highlight detail, and contrast appropriate to the scene."),
        new("light", "Quality of light", "Compare light direction, softness, texture, dimensionality, and atmosphere."),
        new("color", "Color relationships", "Compare harmony, separation, distracting color casts, and appropriate saturation."),
        new("framing", "Framing and geometry", "Compare frame edges, awkward cropping, horizons, perspective, and accidental tangencies or overlaps."),
        new("balance", "Balance and visual flow", "Compare visual weight, leading lines, negative space, symmetry, rhythm, and patterns."),
        new("depth", "Depth and subject separation", "Compare foreground and background relationships, layers, and a clear visual hierarchy."),
        new("timing", "Timing and temporary details", "Compare positions of clouds, waves, leaves, animals, vehicles, people, or other changing elements."),
        new("distractions", "Distractions and obstructions", "Compare temporary clutter, bright peripheral objects, photobombers, and obscured important details."),
        new("impact", "Mood and overall impact", "Compare how convincingly each frame conveys the subject, atmosphere, or apparent photographic intent."),
        new("people", "People, when relevant", "Compare expressions, eyes, gestures, pose, and interaction of the important people; ignore unimportant background faces."),
        new("artifacts", "Artifacts and optical effects", "Assess visible red-eye, flare or ghosting, color fringing, moiré, banding, compression artifacts, excessive noise, sharpening halos, dust spots, and vignetting. Penalize effects only when they harm the image; preserve intentional or aesthetically helpful flare, grain, glow, or vignetting.")
    ]);

    public static bool IsValidCustom(AiPhotoSelectionCriterion? criterion) => criterion is not null &&
        criterion.Id is not null && criterion.Id.StartsWith(CustomIdPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(criterion.Id[CustomIdPrefix.Length..], "N", out _) &&
        !string.IsNullOrWhiteSpace(criterion.Name) && criterion.Name.Length <= MaximumNameLength &&
        !string.IsNullOrWhiteSpace(criterion.Description) && criterion.Description.Length <= MaximumDescriptionLength;

    public static IReadOnlyList<AiPhotoSelectionCriterion> Select(IReadOnlyList<string> ids,
        IReadOnlyList<AiPhotoSelectionCriterion>? customCriteria = null)
    {
        customCriteria ??= [];
        if (customCriteria.Any(item => !IsValidCustom(item)) ||
            customCriteria.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != customCriteria.Count)
            throw new ArgumentException("Invalid custom photo-selection criteria.", nameof(customCriteria));
        var catalog = All.Concat(customCriteria).ToArray();
        var selected = ids.ToHashSet(StringComparer.Ordinal);
        if (selected.Count != ids.Count || selected.Except(catalog.Select(item => item.Id), StringComparer.Ordinal).Any())
            throw new ArgumentException("Invalid photo-selection criteria.", nameof(ids));
        return catalog.Where(item => selected.Contains(item.Id)).ToArray();
    }
}
