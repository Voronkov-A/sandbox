using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

public sealed class OpenAiDuplicateCandidateFinder : IDuplicateCandidateFinder
{
    private readonly string _model;
    private readonly DuplicateDiscoverySettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly Random _random;
    private readonly AlbumProcessContext? _context;

    public OpenAiDuplicateCandidateFinder(OpenAiSettings openAi, DuplicateDiscoverySettings settings,
        IAiBatchClient? client = null, TimeSpan? pollInterval = null, Random? random = null, AlbumProcessContext? context = null)
    {
        openAi.Validate();
        settings.Validate();
        _model = openAi.Model;
        _settings = settings;
        _context = context;
        _runner = new AiBatchRunner(client ?? new OpenAiBatchClient(openAi.ApiKey), pollInterval,
            context?.Checkpoint.Configuration?.Processing.MaxBatchBytes ?? 100_000_000,
            context?.Checkpoint.Configuration?.Processing.MaxBatchRequests ?? 1000, sequential: context is not null);
        _random = random ?? (context is null ? Random.Shared : new Random(context.RandomSeed));
    }

    public async IAsyncEnumerable<DuplicateCandidateGroup> FindAsync(string analysesPath, string workingDirectory,
        IProgress<string>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Only offsets, capture metadata and membership stay in memory. Original descriptions and
        // group summaries live on disk; at most one request's descriptions are loaded at a time.
        var items = new List<CandidateItem>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        long offset = 0;
        using (var reader = new StreamReader(analysesPath, Encoding.UTF8))
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, DuplicateDiscoveryRequest.JsonOptions)
                    ?? throw new InvalidDataException("A saved picture analysis could not be read.");
                if (string.IsNullOrEmpty(picture.Id) || !ids.Add(picture.Id))
                    throw new InvalidDataException("Saved picture analyses must have unique identifiers.");
                var length = Encoding.UTF8.GetByteCount(line);
                var reference = new PictureReference(picture.Id, new TextReference(offset, length), picture.Timestamp, picture.Location);
                items.Add(new CandidateItem(reference, [picture.Id], null));
                offset += length + 1; // This private JSONL snapshot uses UTF-8, no BOM, and LF separators.
            }
        }
        if (items.Count < 2) yield break;

        var normalization = _context is null ? null : await _context.Store.ReadAsync<CategoryNormalizationResult>(
            "category-normalization.json", cancellationToken);
        var definitions = normalization?.Categories.ToDictionary(category => category.Id, StringComparer.Ordinal);
        var categories = normalization?.Pictures.ToDictionary(picture => picture.PictureId,
            picture => picture.CategoryIds.ToDictionary(pair => pair.Key,
                pair => pair.Value.Where(id => definitions!.ContainsKey(id)).Select(id => definitions![id].Label).ToArray()),
            StringComparer.Ordinal);

        var summariesPath = Path.Combine(workingDirectory, $"duplicate-summaries-{Guid.NewGuid():N}.jsonl");
        try
        {
            await using var originals = new FileStream(analysesPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1, useAsync: true);
            await using var summaries = new FileStream(summariesPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, useAsync: true);
            var lowProgress = 0;
            for (var iteration = 1; iteration <= _settings.MaxIterations && items.Count > 1; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items = OrderItems(items, iteration);
                var inputCount = items.Count;
                var pending = new Dictionary<string, CandidateItem[]>(StringComparer.Ordinal);
                var next = new List<CandidateItem>();
                var phase = $"Duplicate discovery iteration {iteration} ({(iteration == 1 ? "time" : iteration == 2 ? "location" : "random")})";
                progress?.Report($"{phase}: preparing {inputCount:N0} items…");
                _context?.Report($"{phase}: {inputCount:N0} items", 45 + 20d * (iteration - 1) / _settings.MaxIterations);

                await foreach (var response in _runner.RunAsync(PrepareAsync(), workingDirectory, phase, progress, cancellationToken,
                    response => DuplicateDiscoveryRequest.ParseResult(response.Text,
                        pending[response.Id].Select(item => item.Representative.Id).ToHashSet(StringComparer.Ordinal))))
                {
                    var input = pending[response.Id].ToDictionary(item => item.Representative.Id, StringComparer.Ordinal);
                    var groups = DuplicateDiscoveryRequest.ParseResult(response.Text, input.Keys.ToHashSet(StringComparer.Ordinal));
                    var merged = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var group in groups)
                    {
                        var members = group.ItemIds.SelectMany(id => input[id].PictureIds).ToArray();
                        var summary = await AppendAsync(summaries, group.Description, cancellationToken);
                        next.Add(new CandidateItem(input[group.RepresentativeId].Representative, members, summary));
                        merged.UnionWith(group.ItemIds);
                    }
                    next.AddRange(input.Values.Where(item => !merged.Contains(item.Representative.Id)));
                    pending.Remove(response.Id);
                }
                items = next;
                var ratio = (double)items.Count / inputCount;
                lowProgress = ratio < _settings.ReductionThreshold ? 0 : lowProgress + 1;
                progress?.Report($"{phase}: {inputCount:N0} → {items.Count:N0} items; output/input ratio {ratio.ToString("0.000", CultureInfo.InvariantCulture)}.");
                if (iteration >= _settings.MinIterations && lowProgress >= _settings.LowProgressIterations) break;

                async IAsyncEnumerable<AiBatchRequest> PrepareAsync()
                {
                    var batch = new List<CandidateItem>();
                    var content = new List<DuplicateDiscoveryInput>();
                    var requestIndex = 0;
                    var requestId = $"duplicates-{iteration}-{requestIndex}";
                    var size = DuplicateDiscoveryRequest.CreateLine(requestId, _model, []).Length + 64;
                    foreach (var item in items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var picture = await ReadAsync<AnalyzedPicture>(originals, item.Representative.Text, cancellationToken);
                        var summary = item.Summary is { } summaryReference
                            ? await ReadAsync<string>(summaries, summaryReference, cancellationToken) : null;
                        var entry = new DuplicateDiscoveryInput(item.Representative.Id, item.PictureIds.Length,
                            picture.Description, summary, item.Representative.Timestamp, item.Representative.Location,
                            categories?.GetValueOrDefault(picture.Id));
                        // Doubling the encoded entry size bounds the extra JSON-string escaping in input_text.
                        var entrySize = 2 * JsonSerializer.SerializeToUtf8Bytes(entry, DuplicateDiscoveryRequest.JsonOptions).Length + 2;
                        if (batch.Count > 0 && (batch.Count >= _settings.BatchSize || size + entrySize > _settings.MaxRequestBytes))
                        {
                            if (batch.Count == 1) next.Add(batch[0]);
                            else
                            {
                                pending.Add(requestId, batch.ToArray());
                                yield return CreateRequest(requestId, content);
                            }
                            batch.Clear();
                            content.Clear();
                            requestId = $"duplicates-{iteration}-{++requestIndex}";
                            size = DuplicateDiscoveryRequest.CreateLine(requestId, _model, []).Length + 64;
                        }
                        if (size + entrySize > _settings.MaxRequestBytes)
                            throw new PhotoAnalysisException("A picture description exceeds the duplicate request limit. Increase duplicateDiscovery.maxRequestBytes.");
                        batch.Add(item);
                        content.Add(entry);
                        size += entrySize;
                    }
                    if (batch.Count == 1) next.Add(batch[0]);
                    else if (batch.Count > 1)
                    {
                        pending.Add(requestId, batch.ToArray());
                        yield return CreateRequest(requestId, content);
                    }
                }
            }
            progress?.Report($"Duplicate discovery complete: {items.Count(item => item.PictureIds.Length > 1):N0} candidate groups. Image verification is pending.");
            foreach (var item in items.Where(item => item.PictureIds.Length > 1).OrderBy(item => item.Representative.Id, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new DuplicateCandidateGroup(item.PictureIds, item.Representative.Id,
                    await ReadAsync<string>(summaries, item.Summary!.Value, cancellationToken));
            }
        }
        finally
        {
            if (File.Exists(summariesPath)) File.Delete(summariesPath);
        }
    }

    private AiBatchRequest CreateRequest(string id, IReadOnlyList<DuplicateDiscoveryInput> input)
    {
        var json = DuplicateDiscoveryRequest.CreateLine(id, _model, input, _settings.MaxOutputTokens);
        if (json.Length > _settings.MaxRequestBytes) throw new PhotoAnalysisException("A duplicate discovery request exceeds its configured size limit.");
        return new AiBatchRequest(id, json);
    }

    private List<CandidateItem> OrderItems(List<CandidateItem> items, int iteration)
    {
        if (iteration == 1) return items.OrderBy(item => TimeKey(item.Representative.Timestamp))
            .ThenBy(item => item.Representative.Id, StringComparer.Ordinal).ToList();
        if (iteration == 2) return items.OrderBy(item => item.Representative.Location is null)
            .ThenBy(item => item.Representative.Location?.Latitude)
            .ThenBy(item => item.Representative.Location?.Longitude)
            .ThenBy(item => TimeKey(item.Representative.Timestamp))
            .ThenBy(item => item.Representative.Id, StringComparer.Ordinal).ToList();
        var shuffled = items.OrderBy(item => item.Representative.Id, StringComparer.Ordinal).ToArray();
        _random.Shuffle(shuffled);
        return shuffled.ToList();
    }

    private static (int Kind, long Ticks) TimeKey(string? timestamp)
    {
        if (timestamp is null) return (2, 0);
        var hasOffset = timestamp.EndsWith('Z') || (timestamp.Length >= 6 && timestamp[^6] is '+' or '-' && timestamp[^3] == ':');
        if (hasOffset && DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            return (0, instant.UtcTicks);
        if (DateTime.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return (1, local.Ticks);
        return (2, 0);
    }

    private static async Task<T> ReadAsync<T>(FileStream source, TextReference reference, CancellationToken cancellationToken)
    {
        source.Position = reference.Offset;
        var bytes = new byte[reference.Length];
        await source.ReadExactlyAsync(bytes, cancellationToken);
        return JsonSerializer.Deserialize<T>(bytes, DuplicateDiscoveryRequest.JsonOptions)
            ?? throw new InvalidDataException("A saved duplicate discovery input could not be read.");
    }

    private static async Task<TextReference> AppendAsync(FileStream output, string value, CancellationToken cancellationToken)
    {
        output.Position = output.Length;
        var offset = output.Position;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        await output.WriteAsync(bytes, cancellationToken);
        await output.WriteAsync("\n"u8.ToArray(), cancellationToken);
        return new TextReference(offset, bytes.Length);
    }

    private readonly record struct TextReference(long Offset, int Length);
    private sealed record PictureReference(string Id, TextReference Text, string? Timestamp, PhotoLocation? Location);
    private sealed record CandidateItem(PictureReference Representative, string[] PictureIds, TextReference? Summary);
}
