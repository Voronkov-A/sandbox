namespace Albuminator.Models;

public sealed record GalleryPhoto(AnalyzedPicture Analysis, string Path, string ImageId,
    IReadOnlyDictionary<string, string[]> Categories)
{
    public string Id => Analysis.Id;
    public string Title => Analysis.Title;
}

public sealed record GalleryItem(string Id, GalleryPhoto[] Photos, int TournamentRank, int VarietyRank)
{
    public GalleryPhoto Best => Photos[0];
    public int DuplicateCount => Photos.Length - 1;
}

public enum GallerySort { Variety, Quality, ImageId, CaptureTime }
public sealed record CategoryOption(string? Id, string Label)
{
    public override string ToString() => Label;
}
