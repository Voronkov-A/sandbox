using System.Text.Json.Serialization;

namespace Albuminator.Models;

public sealed record PhotoDimensions([property: JsonPropertyName("mainSubject")] string[] MainSubject,
    [property: JsonPropertyName("sceneType")] string[] SceneType,
    [property: JsonPropertyName("visualCharacter")] string[] VisualCharacter,
    [property: JsonPropertyName("conditions")] string[] Conditions)
{
    public static readonly string[] Names = ["mainSubject", "sceneType", "visualCharacter", "conditions"];
    public static PhotoDimensions Empty { get; } = new([], [], [], []);
    public string[] Values(string dimension) => dimension switch
    {
        "mainSubject" => MainSubject, "sceneType" => SceneType, "visualCharacter" => VisualCharacter, "conditions" => Conditions,
        _ => throw new ArgumentException("Unknown dimension.", nameof(dimension))
    };
}

public sealed record NormalizedCategory(string Id, string Dimension, string Label, string Definition);
public sealed record PhotoCategoryAssignment(string PictureId, PhotoDimensions Dimensions, Dictionary<string, string[]> CategoryIds);
public sealed record CategoryNormalizationResult(string Status, NormalizedCategory[] Categories, PhotoCategoryAssignment[] Pictures, string? StopReason = null)
{
    public static CategoryNormalizationResult Empty { get; } = new("complete", [], []);
}
