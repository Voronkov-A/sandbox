using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

internal sealed record DimensionNormalizationState(int Iteration, CategoryInput[] Items, int LowProgress = 0, bool Complete = false, bool Global = false);
internal sealed record CategoryNormalizationCheckpoint(DimensionNormalizationState[] Dimensions);

public sealed class OpenAiCategoryNormalizer : ICategoryNormalizer
{
    private readonly string _model;
    private readonly CategoryNormalizationSettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly AlbumProcessContext? _context;

    public OpenAiCategoryNormalizer(OpenAiSettings ai, CategoryNormalizationSettings settings, IAiBatchClient client, TimeSpan? poll = null, AlbumProcessContext? context = null)
    {
        ai.Validate(); settings.Validate(); _model = ai.Model; _settings = settings; _context = context;
        _runner = new AiBatchRunner(client, poll, context?.Checkpoint.Configuration?.Processing.MaxBatchBytes ?? 16_000_000,
            context?.Checkpoint.Configuration?.Processing.MaxBatchRequests ?? 100, sequential: true);
    }

    public async Task<CategoryNormalizationResult> NormalizeAsync(string analysesPath, string workingDirectory, IProgress<string>? progress, CancellationToken token)
    {
        var store = _context?.Store ?? new CheckpointStore(workingDirectory);
        _context?.Report("Normalizing dimension categories", 35);
        await BackfillAsync();
        var photos = new List<(string Id, PhotoDimensions Dimensions)>();
        using (var reader = new StreamReader(analysesPath))
            while (await reader.ReadLineAsync(token) is { } line)
            {
                var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, CheckpointStore.JsonOptions)!;
                var dimensions = picture.Dimensions ?? await store.ReadAsync<PhotoDimensions>($"dimensions/{picture.Id}.json", token)
                    ?? throw new InvalidDataException("Saved picture dimensions are missing.");
                photos.Add((picture.Id, dimensions));
            }
        if (photos.Select(photo => photo.Id).Distinct().Count() != photos.Count) throw new InvalidDataException("Picture IDs must be unique.");
        var assignments = photos.ToDictionary(photo => photo.Id, photo => new PhotoCategoryAssignment(photo.Id, photo.Dimensions,
            PhotoDimensions.Names.ToDictionary(name => name, _ => Array.Empty<string>())), StringComparer.Ordinal);
        var originsByDimension = new List<Dictionary<string, string>>();
        var initialStates = new List<DimensionNormalizationState>();
        for (var dimensionIndex = 0; dimensionIndex < PhotoDimensions.Names.Length; dimensionIndex++)
        {
            var dimension = PhotoDimensions.Names[dimensionIndex];
            var origins = new Dictionary<string, string>(StringComparer.Ordinal);
            var initial = new List<CategoryInput>();
            for (var index = 0; index < photos.Count; index++)
            {
                var values = photos[index].Dimensions.Values(dimension);
                for (var valueIndex = 0; valueIndex < values.Length; valueIndex++)
                {
                    var id = $"value-{index}-{dimensionIndex}-{valueIndex}";
                    origins.Add(id, photos[index].Id);
                    initial.Add(new CategoryInput(id, values[valueIndex], "", [], [id]));
                }
            }
            originsByDimension.Add(origins);
            initialStates.Add(new DimensionNormalizationState(0, initial.ToArray(), Complete: initial.Count == 0, Global: initial.Count == 0));
        }
        var checkpoint = await store.ReadAsync<CategoryNormalizationCheckpoint>("categories/state.json", token);
        if (checkpoint is null)
        {
            checkpoint = new CategoryNormalizationCheckpoint(initialStates.ToArray());
            await store.WriteAsync("categories/state.json", checkpoint, token);
        }
        if (checkpoint.Dimensions.Length != PhotoDimensions.Names.Length) throw new InvalidDataException("Invalid category checkpoint dimensions.");
        while (checkpoint.Dimensions.Any(state => !state.Complete))
        {
            var pending = new Dictionary<string, (int DimensionIndex, int Index, CategoryInput[] Inputs, AiBatchRequest Request)>(StringComparer.Ordinal);
            for (var dimensionIndex = 0; dimensionIndex < PhotoDimensions.Names.Length; dimensionIndex++)
            {
                var state = checkpoint.Dimensions[dimensionIndex];
                if (state.Complete) continue;
                var dimension = PhotoDimensions.Names[dimensionIndex];
                token.ThrowIfCancellationRequested();
                var ordered = state.Items.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
                new Random((_context?.RandomSeed ?? 1729) ^ dimensionIndex * 397 ^ state.Iteration * 7919).Shuffle(ordered);
                foreach (var batch in Pack(ordered, dimension, state.Iteration > 0, state.Iteration))
                    pending.Add(batch.Request.Id, (dimensionIndex, batch.Index, batch.Inputs, batch.Request));
            }
            var next = new Dictionary<string, CategoryInput[]>(StringComparer.Ordinal);
            // All independent dimensions share the wave. Commit its dimension states together so
            // a restart retains exactly the original request composition, even after partial results.
            await foreach (var response in _runner.RunAsync(Requests(), workingDirectory, "Normalizing dimension categories", progress, token,
                response => CategoryNormalizationRequest.Parse(response.Text, pending[response.Id].Inputs.Select(item => item.Id).ToHashSet(StringComparer.Ordinal),
                    checkpoint.Dimensions[pending[response.Id].DimensionIndex].Iteration > 0)))
            {
                var batch = pending[response.Id];
                var dimension = PhotoDimensions.Names[batch.DimensionIndex];
                var state = checkpoint.Dimensions[batch.DimensionIndex];
                var reconcile = state.Iteration > 0;
                var inputs = batch.Inputs.ToDictionary(item => item.Id, StringComparer.Ordinal);
                var proposed = CategoryNormalizationRequest.Parse(response.Text, inputs.Keys.ToHashSet(StringComparer.Ordinal), reconcile);
                var output = new List<CategoryInput>();
                var merged = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; index < proposed.Length; index++)
                {
                    var group = proposed[index];
                    var members = group.ItemIds.Select(id => inputs[id]).ToArray();
                    var examples = members.SelectMany(member => new[] { member.Label }.Concat(member.Examples)).Take(_settings.ExamplesPerCategory).ToArray();
                    output.Add(new CategoryInput($"category-{dimension}-{state.Iteration}-{batch.Index}-{index}", group.Label, group.Definition,
                        examples, members.SelectMany(member => member.ValueIds).Distinct(StringComparer.Ordinal).ToArray()));
                    merged.UnionWith(group.ItemIds);
                }
                if (reconcile) output.AddRange(inputs.Values.Where(item => !merged.Contains(item.Id)));
                next.Add(response.Id, output.ToArray());
                _context?.Report($"Normalizing categories: {next.Count:N0} of {pending.Count:N0} batches saved", 40);
            }
            var nextStates = checkpoint.Dimensions.ToArray();
            for (var dimensionIndex = 0; dimensionIndex < nextStates.Length; dimensionIndex++)
            {
                var state = checkpoint.Dimensions[dimensionIndex];
                if (state.Complete) continue;
                var dimension = PhotoDimensions.Names[dimensionIndex];
                var batches = pending.Values.Where(batch => batch.DimensionIndex == dimensionIndex).ToArray();
                var items = batches.SelectMany(batch => next[batch.Request.Id]).ToArray();
                var low = (double)items.Length / Math.Max(1, state.Items.Length) < _settings.ReductionThreshold ? 0 : state.LowProgress + 1;
                var iteration = state.Iteration + 1;
                var global = batches.Length == 1;
                var fitsGlobal = Pack(items, dimension, true, iteration).Take(2).Count() <= 1;
                var stop = global || items.Length == 0 || iteration >= _settings.MaxIterations ||
                    !fitsGlobal && iteration >= _settings.MinIterations && low >= _settings.LowProgressIterations;
                nextStates[dimensionIndex] = new DimensionNormalizationState(iteration, items, low, stop, global || items.Length == 0);
            }
            checkpoint = new CategoryNormalizationCheckpoint(nextStates);
            await store.WriteAsync("categories/state.json", checkpoint, token);

            async IAsyncEnumerable<AiBatchRequest> Requests()
            { foreach (var batch in pending.Values) { yield return batch.Request; await Task.CompletedTask; } }
        }
        var categories = new List<NormalizedCategory>();
        var allGlobal = checkpoint.Dimensions.All(state => state.Global);
        for (var dimensionIndex = 0; dimensionIndex < checkpoint.Dimensions.Length; dimensionIndex++)
        {
            var state = checkpoint.Dimensions[dimensionIndex];
            var dimension = PhotoDimensions.Names[dimensionIndex];
            var origins = originsByDimension[dimensionIndex];
            if (!state.Items.SelectMany(item => item.ValueIds).ToHashSet(StringComparer.Ordinal).SetEquals(origins.Keys))
                throw new InvalidDataException("A category checkpoint omitted or invented dimension values.");
            var photoCategories = photos.ToDictionary(photo => photo.Id, _ => new List<string>(), StringComparer.Ordinal);
            foreach (var item in state.Items)
            {
                categories.Add(new NormalizedCategory(item.Id, dimension, item.Label, item.Definition));
                foreach (var valueId in item.ValueIds)
                {
                    if (!origins.TryGetValue(valueId, out var photoId)) throw new InvalidDataException("A category checkpoint refers to an unknown dimension value.");
                    photoCategories[photoId].Add(item.Id);
                }
            }
            foreach (var photo in photos) assignments[photo.Id].CategoryIds[dimension] = photoCategories[photo.Id].Distinct(StringComparer.Ordinal).ToArray();
        }
        return new CategoryNormalizationResult(allGlobal ? "complete" : "partial", categories.ToArray(), photos.Select(photo => assignments[photo.Id]).ToArray(),
            allGlobal ? null : "Category normalization reached a configured iteration/low-progress limit before global reconciliation.");

        async Task BackfillAsync()
        {
            var pending = new Dictionary<string, string[]>(StringComparer.Ordinal);
            await foreach (var response in _runner.RunAsync(ExtractRequests(), workingDirectory, "Extracting dimensions from saved descriptions", progress, token,
                response => CategoryNormalizationRequest.ParseExtraction(response.Text, pending[response.Id].ToHashSet(StringComparer.Ordinal))))
                foreach (var pair in CategoryNormalizationRequest.ParseExtraction(response.Text, pending[response.Id].ToHashSet(StringComparer.Ordinal)))
                    await store.WriteAsync($"dimensions/{pair.Key}.json", pair.Value, token);

            async IAsyncEnumerable<AiBatchRequest> ExtractRequests()
            {
                using var reader = new StreamReader(analysesPath);
                var batch = new List<AnalyzedPicture>();
                var number = 0;
                var bytes = 0;
                while (await reader.ReadLineAsync(token) is { } line)
                {
                    var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, CheckpointStore.JsonOptions)!;
                    if (picture.Dimensions is not null) continue;
                    // Keep the same legacy request composition after restart, including already saved outputs.
                    var size = System.Text.Encoding.UTF8.GetByteCount(picture.Description) * 2 + 512;
                    if (batch.Count > 0 && (batch.Count >= _settings.ExtractionBatchSize || bytes + size > _settings.MaxRequestBytes / 2))
                    { yield return Prepare(); batch.Clear(); bytes = 0; }
                    batch.Add(picture); bytes += size;
                }
                if (batch.Count > 0) yield return Prepare();
                AiBatchRequest Prepare()
                {
                    var request = CategoryNormalizationRequest.Extract($"dimensions-{number++}", _model, batch, _settings.MaxOutputTokens);
                    if (!Fits(request, batch.Count)) throw new PhotoAnalysisException("A dimension extraction request exceeds categoryNormalization limits.");
                    pending.Add(request.Id, batch.Select(picture => picture.Id).ToArray()); return request;
                }
            }
        }
    }

    private IEnumerable<(int Index, CategoryInput[] Inputs, AiBatchRequest Request)> Pack(CategoryInput[] items, string dimension, bool reconcile, int iteration)
    {
        var index = 0;
        var current = new List<CategoryInput>();
        var approximateBytes = 0;
        foreach (var item in items)
        {
            var size = JsonSerializer.SerializeToUtf8Bytes(new { id = item.Id, label = item.Label, definition = item.Definition, examples = item.Examples }).Length * 2 + 128;
            if (current.Count > 0 && (current.Count >= _settings.BatchSize || approximateBytes + size > _settings.MaxRequestBytes * 3L ||
                (current.Count + 1L) * _settings.EstimatedOutputTokensPerItem + 1024 > _settings.MaxOutputTokens))
            {
                foreach (var packed in Finish(current.ToArray())) yield return packed;
                current.Clear(); approximateBytes = 0;
            }
            current.Add(item); approximateBytes += size;
        }
        if (current.Count > 0) foreach (var packed in Finish(current.ToArray())) yield return packed;

        IEnumerable<(int Index, CategoryInput[] Inputs, AiBatchRequest Request)> Finish(CategoryInput[] batch)
        {
            var request = CategoryNormalizationRequest.Create($"categories-{dimension}-{iteration}-{index}", _model, dimension, reconcile, batch, _settings);
            if (!Fits(request, batch.Length))
            {
                if (batch.Length == 1) throw new PhotoAnalysisException("A category input exceeds categoryNormalization token/byte limits.");
                foreach (var half in batch.Chunk((batch.Length + 1) / 2)) foreach (var part in Finish(half)) yield return part;
            }
            else { yield return (index++, batch, request); }
        }
    }

    private bool Fits(AiBatchRequest request, int count)
    {
        if (request.Json.Length > _settings.MaxRequestBytes || (long)count * _settings.EstimatedOutputTokensPerItem + 1024 > _settings.MaxOutputTokens) return false;
        using var document = JsonDocument.Parse(request.Json);
        var body = document.RootElement.GetProperty("body");
        // The model sees decoded text, not the JSON transport's escaped quotes/backslashes.
        var bytes = System.Text.Encoding.UTF8.GetByteCount(body.GetProperty("instructions").GetString()!) +
            System.Text.Encoding.UTF8.GetByteCount(body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!) +
            System.Text.Encoding.UTF8.GetByteCount(body.GetProperty("text").GetRawText());
        return bytes / 3 + 1024 <= _settings.MaxInputTokens;
    }
}
