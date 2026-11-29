using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Models;

namespace Albuminator.Services;

// Keeps the complete manifest, including provider accounting and fields added by newer versions.
public sealed class AlbumGalleryStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private JsonObject _manifest;
    private string _hash;
    private readonly SemaphoreSlim _edits = new(1);
    public string DirectoryPath { get; }
    public GalleryItem[] Items { get; private set; } = [];
    public NormalizedCategory[] Categories { get; private set; } = [];

    private AlbumGalleryStore(string directory, JsonObject manifest, string hash)
    { DirectoryPath = directory; _manifest = manifest; _hash = hash; ReadItems(); }
    internal static AlbumGalleryStore Empty() => new("", new JsonObject { ["pictures"] = new JsonArray() }, "");

    public static Task<AlbumGalleryStore> OpenAsync(string directory, CancellationToken token = default) => Task.Run(() =>
    {
        directory = Path.GetFullPath(directory);
        CheckDirectory(directory);
        CheckFile(Path.Combine(directory, "manifest.json"));
        Recover(directory);
        token.ThrowIfCancellationRequested();
        var bytes = File.ReadAllBytes(Path.Combine(directory, "manifest.json"));
        var manifest = JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("The album manifest is invalid.");
        return new AlbumGalleryStore(directory, manifest, Hash(bytes));
    }, token);

    private void ReadItems()
    {
        var nodes = _manifest["pictures"] as JsonArray ?? throw new InvalidDataException("The album has no pictures.");
        var parsed = nodes.Select(ReadPicture).ToArray();
        if (parsed.Select(picture => picture.Id).Distinct(StringComparer.Ordinal).Count() != parsed.Length)
            throw new InvalidDataException("Picture identities must be unique.");
        var ordered = parsed.OrderBy(picture => Path.GetFileName(picture.OriginalPath), StringComparer.Ordinal).ToArray();
        var displayIds = ordered.Select((picture, index) => (picture.Id, Display: index.ToString("D4", CultureInfo.InvariantCulture)))
            .ToDictionary(pair => pair.Id, pair => pair.Display, StringComparer.Ordinal);
        var photos = new Dictionary<string, GalleryPhoto>(StringComparer.Ordinal);
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index]!;
            var picture = parsed[index];
            // The filename order is authoritative, including for manifests written before imageId existed.
            var categories = node!["categoryIds"]?.Deserialize<Dictionary<string, string[]>>(Json) ?? [];
            if (categories.Values.Any(value => value is null)) throw new InvalidDataException("A picture category assignment is invalid.");
            if (!photos.TryAdd(picture.Id, new GalleryPhoto(picture, ResolvePhotoPath(picture.OriginalPath), displayIds[picture.Id], categories)))
                throw new InvalidDataException("Picture identities must be unique.");
        }
        Categories = _manifest["categoryNormalization"]?["categories"]?.Deserialize<NormalizedCategory[]>(Json) ?? [];
        var ranking = _manifest["globalRanking"]?.Deserialize<GlobalRankingResult>(Json);
        var selections = _manifest["bestPictureSelection"]?.Deserialize<BestPictureSelectionResult>(Json);
        var verified = _manifest["duplicateVerification"]?.Deserialize<DuplicateVerificationResult>(Json);
        if (ranking is not null && (ranking.Items is null || ranking.Items.Any(item => item is null || item.PictureIds is null)) ||
            selections is not null && (selections.Groups is null || selections.Groups.Any(group => group is null || group.PictureIds is null)) ||
            verified is not null && (verified.Groups is null || verified.SingletonPictureIds is null || verified.UnresolvedPictureIds is null || verified.Groups.Any(group => group is null || group.PictureIds is null)))
            throw new InvalidDataException("Album group or ranking records are invalid.");
        var choices = selections?.Groups ?? [];
        var groups = verified?.Groups.Select(group => (Members: group.PictureIds,
            Best: choices.FirstOrDefault(choice => choice.PictureIds.ToHashSet().SetEquals(group.PictureIds))?.BestPictureId
                ?? group.RepresentativePictureId)).ToArray() ?? [];
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<GalleryItem>();
        foreach (var group in groups.Where(group => group.Members.Length > 1))
        {
            if (!group.Members.Contains(group.Best) || group.Members.Any(id => !photos.ContainsKey(id) || !claimed.Add(id)))
                throw new InvalidDataException("Duplicate groups have invalid or overlapping membership.");
            var rank = ranking?.Items.FirstOrDefault(item => item.PictureIds.ToHashSet().SetEquals(group.Members));
            items.Add(new GalleryItem(rank?.Id ?? "group-" + group.Best,
                group.Members.OrderBy(id => id == group.Best ? 0 : 1).ThenBy(id => photos[id].ImageId, StringComparer.Ordinal).Select(id => photos[id]).ToArray(),
                rank?.TournamentRank ?? int.MaxValue, rank?.VarietyRank ?? int.MaxValue));
        }
        foreach (var photo in photos.Values.Where(photo => !claimed.Contains(photo.Id)))
        {
            var rank = ranking?.Items.FirstOrDefault(item => item.PictureIds.Length == 1 && item.PictureId == photo.Id);
            items.Add(new GalleryItem(rank?.Id ?? "single-" + photo.Id, [photo], rank?.TournamentRank ?? int.MaxValue, rank?.VarietyRank ?? int.MaxValue));
        }
        Items = items.OrderBy(item => item.VarietyRank).ThenBy(item => item.Best.ImageId, StringComparer.Ordinal).ToArray();
    }

    private static AnalyzedPicture ReadPicture(JsonNode? node)
    {
        var picture = node?.Deserialize<AnalyzedPicture>(Json);
        if (picture is null || string.IsNullOrWhiteSpace(picture.Id) || string.IsNullOrWhiteSpace(picture.OriginalPath) ||
            picture.RelativeRotation is not (0 or 90 or 180 or 270)) throw new InvalidDataException("A picture record is invalid.");
        return picture;
    }

    private string ResolvePhotoPath(string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("Album picture paths must be relative.");
        var path = Path.GetFullPath(Path.Combine(DirectoryPath, relative));
        var imageDirectory = Path.Combine(DirectoryPath, "img") + Path.DirectorySeparatorChar;
        if (!path.StartsWith(imageDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("An album picture is outside its img directory.");
        for (var current = Path.GetDirectoryName(path); current is not null && current.Length >= DirectoryPath.Length; current = Path.GetDirectoryName(current))
            CheckDirectory(current);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked album pictures cannot be opened.");
        return path;
    }

    public async Task EditGroupAsync(string pictureId, bool makeBest, CancellationToken token = default)
    {
        await _edits.WaitAsync(token);
        try
        {
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var original = Items.SingleOrDefault(item => item.Photos.Any(photo => photo.Id == pictureId))
                    ?? throw new InvalidDataException("The picture is no longer in this album.");
                if (original.Photos.Length < 2 || makeBest && original.Best.Id == pictureId) return;
                var updated = Items.ToList();
                var position = updated.IndexOf(original);
                GalleryItem? detached = null;
                if (makeBest)
                    updated[position] = original with { Photos = original.Photos.OrderBy(photo => photo.Id == pictureId ? 0 : 1).ToArray() };
                else
                {
                    var photo = original.Photos.Single(photo => photo.Id == pictureId);
                    var remaining = original.Photos.Where(photo => photo.Id != pictureId).ToArray();
                    updated[position] = original with { Photos = remaining };
                    detached = new GalleryItem("single-" + photo.Id, [photo], original.TournamentRank, original.VarietyRank);
                    updated.Insert(position + 1, detached);
                }
                var tournament = updated.OrderBy(item => item.TournamentRank).ToArray();
                var variety = updated.OrderBy(item => item.VarietyRank).ToArray();
                var next = (JsonObject)_manifest.DeepClone();
                var verification = next["duplicateVerification"]?.Deserialize<DuplicateVerificationResult>(Json) ?? DuplicateVerificationResult.Empty;
                var selection = next["bestPictureSelection"]?.Deserialize<BestPictureSelectionResult>(Json) ?? BestPictureSelectionResult.Empty;
                var groups = updated.Where(item => item.Photos.Length > 1).ToArray();
                next["duplicateVerification"] = JsonSerializer.SerializeToNode(verification with
                {
                    Groups = groups.Select(item =>
                    {
                        var memberIds = item.Photos.Select(photo => photo.Id).ToArray();
                        var previous = verification.Groups.FirstOrDefault(group => group.PictureIds.Contains(item.Best.Id));
                        var representative = previous is not null && memberIds.Contains(previous.RepresentativePictureId)
                            ? previous.RepresentativePictureId : item.Best.Id;
                        return new VerifiedDuplicateGroup(memberIds, representative);
                    }).ToArray(),
                    SingletonPictureIds = updated.Where(item => item.Photos.Length == 1 && !verification.UnresolvedPictureIds.Contains(item.Best.Id))
                        .Select(item => item.Best.Id).ToArray()
                }, Json);
                next["bestPictureSelection"] = JsonSerializer.SerializeToNode(selection with
                { Groups = groups.Select(item => new BestPictureChoice(item.Photos.Select(photo => photo.Id).ToArray(), item.Best.Id)).ToArray() }, Json);
                var ranking = next["globalRanking"]?.Deserialize<GlobalRankingResult>(Json) ?? new("not_run", 0, "Not ranked", []);
                next["globalRanking"] = JsonSerializer.SerializeToNode(ranking with { Items = updated.Select(item => new RankedAlbumItem(item.Id,
                    item.Best.Id, item.Photos.Select(photo => photo.Id).ToArray(), Array.IndexOf(tournament, item), Array.IndexOf(variety, item))).ToArray() }, Json);
                var imageIds = Items.SelectMany(item => item.Photos).ToDictionary(photo => photo.Id, photo => photo.ImageId, StringComparer.Ordinal);
                foreach (var node in next["pictures"]!.AsArray()) node!["imageId"] = imageIds[node["id"]!.GetValue<string>()];
                Commit(next, token);
                _manifest = next;
                ReadItems();
            }, token);
        }
        finally { _edits.Release(); }
    }

    private void Commit(JsonObject next, CancellationToken token)
    {
        var process = SafeProcessDirectory(DirectoryPath);
        using var editLock = new FileStream(Path.Combine(process, "gallery.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var path = Path.Combine(DirectoryPath, "manifest.json");
        CheckFile(path);
        if (Hash(File.ReadAllBytes(path)) != _hash) throw new IOException("The album changed in another window. Reopen it before editing duplicates.");
        var staged = Path.Combine(process, "gallery-edit.json");
        if (File.Exists(staged)) throw new IOException("An interrupted edit is saved. Reopen the album to recover it before making another edit.");
        token.ThrowIfCancellationRequested();
        WriteDurable(staged + ".tmp", JsonSerializer.SerializeToUtf8Bytes(new { before = _hash, manifest = next }, Json));
        File.Move(staged + ".tmp", staged, true);
        // Once the durable intent exists, finish the tiny atomic commit even if the view closes.
        FinishCommit(DirectoryPath, next);
        _hash = Hash(File.ReadAllBytes(path));
        File.Delete(staged);
    }

    private static void Recover(string directory)
    {
        var process = Path.Combine(directory, "process");
        if (!Directory.Exists(process)) return;
        CheckDirectory(process);
        var staged = Path.Combine(process, "gallery-edit.json");
        if (!File.Exists(staged)) return;
        CheckFile(staged);
        using var editLock = new FileStream(Path.Combine(process, "gallery.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var intent = JsonNode.Parse(File.ReadAllBytes(staged)) ?? throw new InvalidDataException("The saved album edit is invalid.");
        var manifest = intent["manifest"] as JsonObject ?? throw new InvalidDataException("The saved album edit is invalid.");
        var current = File.ReadAllBytes(Path.Combine(directory, "manifest.json"));
        if (Hash(current) == intent["before"]!.GetValue<string>()) FinishCommit(directory, manifest);
        else if (!JsonNode.DeepEquals(JsonNode.Parse(current), manifest)) throw new IOException("A saved album edit conflicts with external changes.");
        File.Delete(staged);
    }

    private static void FinishCommit(string directory, JsonObject manifest)
    {
        var temporary = Path.Combine(SafeProcessDirectory(directory), "gallery-manifest.tmp");
        WriteDurable(temporary, JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
        File.Move(temporary, Path.Combine(directory, "manifest.json"), true);
    }
    private static void WriteDurable(string path, byte[] bytes)
    {
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("A linked process file cannot be replaced.");
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        output.Write(bytes); output.Flush(true);
    }
    private static string SafeProcessDirectory(string directory)
    {
        CheckDirectory(directory);
        var process = Path.Combine(directory, "process");
        Directory.CreateDirectory(process); CheckDirectory(process); return process;
    }
    private static void CheckDirectory(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked album directories cannot be used.");
    }
    private static void CheckFile(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked album files cannot be used.");
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
