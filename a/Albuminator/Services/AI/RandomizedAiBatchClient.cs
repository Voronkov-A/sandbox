using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

public sealed record AiPresentationMap(string OriginalRequestId, string? Format, Dictionary<string, string> OriginalIdsByWireId);

// Keep album identities/order behind the provider boundary. A saved random salt makes presentation
// repeatable after interruption without exposing a filename, sequence number or chronological order.
public sealed class RandomizedAiBatchClient(IAiBatchClient provider, CheckpointStore store) : IAiBatchClient
{
    private byte[]? _salt;

    public async Task<string> UploadAsync(Stream jsonLines, CancellationToken cancellationToken)
    {
        var salt = await SaltAsync(cancellationToken);
        var temporary = store.PathFor($"presentation/upload-{Guid.NewGuid():N}");
        var unsorted = temporary + ".unsorted";
        var ordered = temporary + ".jsonl";
        var entries = new List<(long Offset, int Length, string Rank)>();
        try
        {
            using var reader = new StreamReader(jsonLines, leaveOpen: true);
            await using (var spool = new FileStream(unsorted, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    var root = JsonNode.Parse(line)!.AsObject();
                    var originalId = root["custom_id"]!.GetValue<string>();
                    var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)));
                    var wireId = Hash(salt, "request|" + key)[..32];
                    root["custom_id"] = wireId;
                    var format = root["body"]?["text"]?["format"]?["name"]?.GetValue<string>();
                    var originals = new Dictionary<string, string>(StringComparer.Ordinal);
                    var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
                    string Alias(string id)
                    {
                        if (aliases.TryGetValue(id, out var alias)) return alias;
                        var nonce = 0;
                        do { alias = Hash(salt, $"item|{wireId}|{id}|{nonce++}")[..8]; }
                        while (originals.ContainsKey(alias));
                        originals.Add(alias, id); aliases.Add(id, alias);
                        return alias;
                    }
                    string Rank(string id) => Hash(salt, "item-order|" + wireId + "|" + id);
                    var content = root["body"]?["input"]?[0]?["content"]?.AsArray();
                    if (format is "duplicate_candidates" or "category_normalization" or "dimension_extraction" && content is not null)
                    {
                        var input = JsonNode.Parse(content[0]!["text"]!.GetValue<string>())!;
                        var items = input["items"]!.AsArray();
                        var shuffled = items.Select(item => item!.DeepClone()).OrderBy(item => Rank(item["id"]!.GetValue<string>()), StringComparer.Ordinal).ToArray();
                        items.Clear();
                        foreach (var item in shuffled)
                        { item["id"] = Alias(item["id"]!.GetValue<string>()); items.Add(item); }
                        content[0]!["text"] = input.ToJsonString();
                    }
                    else if (format is "image_partition" or "member_validation" or "best_picture_selection" or "global_ranking" && content is not null)
                    {
                        var header = JsonNode.Parse(content[0]!["text"]!.GetValue<string>())!;
                        var pairs = new List<(string Id, JsonNode Label, JsonNode Image)>();
                        for (var index = 1; index < content.Count; index += 2)
                        {
                            var label = JsonNode.Parse(content[index]!["text"]!.GetValue<string>())!;
                            var id = label["id"]!.GetValue<string>();
                            label["id"] = Alias(id);
                            pairs.Add((id, new JsonObject { ["type"] = "input_text", ["text"] = label.ToJsonString() }, content[index + 1]!.DeepClone()));
                        }
                        var candidates = header["candidateIds"]!.AsArray().Select(value => value!.GetValue<string>()).OrderBy(Rank, StringComparer.Ordinal);
                        header["candidateIds"] = new JsonArray(candidates.Select(id => (JsonNode?)JsonValue.Create(Alias(id))).ToArray());
                        if (header["anchorId"] is { } anchor) header["anchorId"] = Alias(anchor.GetValue<string>());
                        content.Clear();
                        content.Add(new JsonObject { ["type"] = "input_text", ["text"] = header.ToJsonString() });
                        foreach (var pair in pairs.OrderBy(pair => Rank(pair.Id), StringComparer.Ordinal))
                        { content.Add(pair.Label); content.Add(pair.Image); }
                    }
                    var mapName = $"presentation/requests/{wireId}.json";
                    if (!File.Exists(store.PathFor(mapName)))
                        await store.WriteAsync(mapName, new AiPresentationMap(originalId, format, originals), cancellationToken);
                    var bytes = Encoding.UTF8.GetBytes(root.ToJsonString() + "\n");
                    entries.Add((spool.Position, bytes.Length, Hash(salt, "request-order|" + wireId)));
                    await spool.WriteAsync(bytes, cancellationToken);
                }
            }
            await using (var input = File.OpenRead(unsorted))
            await using (var output = new FileStream(ordered, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
                try
                {
                    foreach (var entry in entries.OrderBy(entry => entry.Rank, StringComparer.Ordinal))
                    {
                        input.Position = entry.Offset;
                        var remaining = entry.Length;
                        while (remaining > 0)
                        {
                            var read = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken);
                            if (read == 0) throw new EndOfStreamException("An AI upload snapshot was incomplete.");
                            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                            remaining -= read;
                        }
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
            }
            await using var upload = File.OpenRead(ordered);
            return await provider.UploadAsync(upload, cancellationToken);
        }
        finally
        {
            if (File.Exists(unsorted)) File.Delete(unsorted);
            if (File.Exists(ordered)) File.Delete(ordered);
        }
    }

    public async IAsyncEnumerable<string> ReadOutputLinesAsync(string fileId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in provider.ReadOutputLinesAsync(fileId, cancellationToken))
        {
            JsonNode? root;
            string? wireId;
            try { root = JsonNode.Parse(line); wireId = root?["custom_id"]?.GetValue<string>(); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { root = null; wireId = null; }
            if (wireId is null || wireId.Length != 32 || !wireId.All(Uri.IsHexDigit)) { yield return line; continue; }
            var map = await store.ReadAsync<AiPresentationMap>($"presentation/requests/{wireId}.json", cancellationToken);
            if (map is null) { yield return line; continue; } // Already submitted jobs from older checkpoints retain their original IDs.
            root!["custom_id"] = map.OriginalRequestId;
            RestoreModelOutput(root, map);
            yield return root.ToJsonString();
        }
    }

    private static void RestoreModelOutput(JsonNode root, AiPresentationMap map)
    {
        if (map.Format is not ("duplicate_candidates" or "image_partition" or "member_validation" or "best_picture_selection" or "category_normalization" or "dimension_extraction" or "global_ranking")) return;
        try
        {
            var outputs = root["response"]?["body"]?["output"] as JsonArray;
            if (outputs is not null)
                foreach (var message in outputs)
                    if (message?["content"] is JsonArray parts)
                        foreach (var part in parts)
                            if (part?["type"]?.GetValue<string>() == "output_text" && part["text"] is JsonValue value && value.TryGetValue<string>(out var text))
                            {
                                try
                                {
                                    var result = JsonNode.Parse(text);
                                    part["text"] = RestoreIds(result, map.OriginalIdsByWireId) ? result!.ToJsonString() : "{}";
                                }
                                catch (JsonException) { } // The normal validator and bounded retry handle malformed model text.
                            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
    }

    private static bool RestoreIds(JsonNode? node, IReadOnlyDictionary<string, string> ids)
    {
        if (node is JsonArray array) return array.All(item => RestoreIds(item, ids));
        if (node is not JsonObject obj) return false;
        foreach (var property in obj.ToArray())
        {
            if (property.Key is "id" or "representativeId" or "representativePictureId" or "bestPictureId")
            {
                if (property.Value is not JsonValue value || !value.TryGetValue<string>(out var id) || !ids.TryGetValue(id, out var original)) return false;
                obj[property.Key] = original;
            }
            else if (property.Key is "itemIds" or "pictureIds" or "singletons" or "uncertain" or "matching" or "rejected" or "orderedIds")
            {
                if (property.Value is not JsonArray members) return false;
                for (var index = 0; index < members.Count; index++)
                {
                    if (members[index] is not JsonValue value || !value.TryGetValue<string>(out var id) || !ids.TryGetValue(id, out var original)) return false;
                    members[index] = original;
                }
            }
            else if (property.Key is "groups" or "categories" or "items" && !RestoreIds(property.Value, ids)) return false;
        }
        return true;
    }

    private async Task<byte[]> SaltAsync(CancellationToken cancellationToken)
    {
        if (_salt is not null) return _salt;
        var encoded = await store.ReadAsync<string>("presentation/salt.json", cancellationToken);
        if (encoded is null)
        {
            var requests = store.PathFor("presentation/requests");
            if (Directory.Exists(requests) && Directory.EnumerateFiles(requests, "*.json").Any())
                throw new InvalidDataException("The saved AI presentation salt is missing. Restore the checkpoint before resuming.");
            encoded = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await store.WriteAsync("presentation/salt.json", encoded, cancellationToken);
        }
        try { _salt = Convert.FromBase64String(encoded); }
        catch (FormatException) { throw new InvalidDataException("The saved AI presentation salt is invalid."); }
        if (_salt.Length != 32) throw new InvalidDataException("The saved AI presentation salt is invalid.");
        return _salt;
    }

    private static string Hash(byte[] salt, string text) => Convert.ToHexStringLower(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(text)));
    public Task<AiBatchJob> CreateAsync(string inputFileId, CancellationToken cancellationToken) => provider.CreateAsync(inputFileId, cancellationToken);
    public Task<AiBatchJob> GetAsync(string batchId, CancellationToken cancellationToken) => provider.GetAsync(batchId, cancellationToken);
    public Task<AiBatchJob?> FindByInputFileAsync(string inputFileId, CancellationToken cancellationToken) => provider.FindByInputFileAsync(inputFileId, cancellationToken);
    public Task CancelAsync(string batchId, CancellationToken cancellationToken) => provider.CancelAsync(batchId, cancellationToken);
    public Task DeleteFileAsync(string fileId, CancellationToken cancellationToken) => provider.DeleteFileAsync(fileId, cancellationToken);
    public Task<int> CountInputTokensAsync(JsonElement body, CancellationToken cancellationToken) => provider.CountInputTokensAsync(body, cancellationToken);
}
