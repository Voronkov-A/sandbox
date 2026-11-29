namespace Albuminator.Models;

public sealed record BestPictureChoice(string[] PictureIds, string BestPictureId);

public sealed record BestPictureSelectionResult(string Status, BestPictureChoice[] Groups)
{
    public static BestPictureSelectionResult Empty { get; } = new("complete", []);
}
