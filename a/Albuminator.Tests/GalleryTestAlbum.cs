using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Models;

namespace Albuminator.Tests;

internal static class GalleryTestAlbum
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Create(TestDirectory directory, int count = 5, int groupSize = 3, bool images = false)
    {
        var album = Path.Combine(directory.Path, "Album"); Directory.CreateDirectory(Path.Combine(album, "img"));
        var pictures = Enumerable.Range(0, count).Select(index => new AnalyzedPicture($"p{index}", $"img/{count - index:D4}.jpg",
            $"Title {index}", $"Scene {index}", "", "Report", 0, Timestamp: $"2026-01-01T00:00:{index % 60:D2}")).ToArray();
        var groups = groupSize > 1 ? new[] { new VerifiedDuplicateGroup(pictures.Take(groupSize).Select(photo => photo.Id).ToArray(), "p0") } : [];
        var selection = new BestPictureSelectionResult("complete", groups.Select(group => new BestPictureChoice(group.PictureIds, group.PictureIds[^1])).ToArray());
        var ranking = new List<RankedAlbumItem>();
        if (groups.Length > 0) ranking.Add(new("group", $"p{groupSize - 1}", groups[0].PictureIds, count - groupSize, 0));
        ranking.AddRange(pictures.Skip(groups.Length == 0 ? 0 : groupSize).Select((photo, index) => new RankedAlbumItem("s-" + photo.Id, photo.Id, [photo.Id], index, index + 1)));
        var root = JsonSerializer.SerializeToNode(new
        {
            pictures, duplicateCandidateGroups = new[] { new { pictureIds = pictures.Select(photo => photo.Id).ToArray(), description = "Historical candidates" } },
            duplicateVerification = new DuplicateVerificationResult("complete", groups, pictures.Skip(groupSize).Select(photo => photo.Id).ToArray(), [], null),
            bestPictureSelection = selection,
            globalRanking = new GlobalRankingResult("complete", 6, "maxRounds", ranking.ToArray()),
            categoryNormalization = new { status = "complete", categories = new[] { new NormalizedCategory("temple", "mainSubject", "Temple", "Temple"),
                new NormalizedCategory("sunny", "conditions", "Sunny", "Sunshine") } },
            aiSpending = new { projectTotalUsd = 1.23m }, futureField = "Keep me"
        }, Json)!;
        foreach (var node in root["pictures"]!.AsArray())
        {
            var index = int.Parse(node!["id"]!.GetValue<string>()[1..]);
            node["categoryIds"] = JsonSerializer.SerializeToNode(new Dictionary<string, string[]>
            { ["mainSubject"] = index % 2 == 0 ? ["temple"] : [], ["conditions"] = index % 3 == 0 ? ["sunny"] : [] }, Json);
        }
        File.WriteAllText(Path.Combine(album, "manifest.json"), root.ToJsonString(Json));
        if (images) foreach (var photo in pictures) directory.CreateImage(Path.Combine("Album", photo.OriginalPath), 160, 80);
        return album;
    }
    public static JsonObject Manifest(string album) => JsonNode.Parse(File.ReadAllBytes(Path.Combine(album, "manifest.json")))!.AsObject();
}
