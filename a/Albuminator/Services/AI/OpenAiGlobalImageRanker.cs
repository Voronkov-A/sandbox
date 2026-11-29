using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

internal sealed record RankingState(int Round, string[] Order, Dictionary<string, decimal> Points, Dictionary<string, int> Meetings,
    int StableCount = 0, string? StopReason = null);

public sealed class OpenAiGlobalImageRanker : IGlobalImageRanker
{
    private readonly string _model;
    private readonly GlobalRankingSettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly AlbumProcessContext? _context;
    public OpenAiGlobalImageRanker(OpenAiSettings ai, GlobalRankingSettings settings, IAiBatchClient client, TimeSpan? poll = null, AlbumProcessContext? context = null)
    {
        ai.Validate(); settings.Validate(); _model = ai.Model; _settings = settings; _context = context;
        _runner = new AiBatchRunner(client, poll, context?.Checkpoint.Configuration?.Processing.MaxBatchBytes ?? 16_000_000,
            context?.Checkpoint.Configuration?.Processing.MaxBatchRequests ?? 100, sequential: true);
    }

    public async Task<GlobalRankingResult> RankAsync(string analysesPath, BestPictureSelectionResult selection, CategoryNormalizationResult categories,
        string workingDirectory, IProgress<string>? progress, CancellationToken token)
    {
        _context?.Report("Preparing global image ranking", 91);
        await using var analyses = await PhotoAnalysisIndex.OpenAsync(analysesPath, token);
        var items = CreateItems(analyses.Ids, selection);
        if (items.Length < 2) return new GlobalRankingResult("complete", 0, "fewerThanTwoItems", items.Select(item => item with { TournamentRank = 0, VarietyRank = 0 }).ToArray());
        var store = _context?.Store ?? new CheckpointStore(workingDirectory);
        var savedItems = await store.ReadAsync<RankedAlbumItem[]>("ranking/items.json", token);
        if (savedItems is null) await store.WriteAsync("ranking/items.json", items, token);
        else if (JsonSerializer.Serialize(savedItems) != JsonSerializer.Serialize(items)) throw new InvalidDataException("Ranking checkpoint membership or group winners changed.");
        var byId = items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var state = await store.ReadAsync<RankingState>("ranking/state.json", token);
        if (state is null)
        {
            var order = items.Select(item => item.Id).ToArray();
            new Random(_context?.RandomSeed ?? Random.Shared.Next()).Shuffle(order);
            state = new RankingState(0, order, items.ToDictionary(item => item.Id, _ => 0m, StringComparer.Ordinal), new(StringComparer.Ordinal));
            await store.WriteAsync("ranking/state.json", state, token);
        }
        var ids = byId.Keys.ToHashSet(StringComparer.Ordinal);
        if (state.Order.Length != ids.Count || !state.Order.ToHashSet(StringComparer.Ordinal).SetEquals(ids) ||
            !state.Points.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(ids) || state.Round < 0 || state.Round > _settings.MaxRounds)
            throw new InvalidDataException("Invalid saved tournament state.");
        var directory = Path.GetDirectoryName(analysesPath)!;
        var album = _context?.AlbumDirectory ?? (Path.GetFileName(directory) == "process" ? Path.GetDirectoryName(directory)! : directory);
        while (state.StopReason is null && state.Round < _settings.MaxRounds)
        {
            token.ThrowIfCancellationRequested();
            var round = state.Round;
            var planName = $"ranking/round-{round}/plan.json";
            var plan = await store.ReadAsync<string[][]>(planName, token);
            if (plan is null)
            {
                plan = Schedule(state, _settings, (_context?.RandomSeed ?? 1729) ^ round * 7919);
                await store.WriteAsync(planName, plan, token);
            }
            if (plan.Any(batch => batch.Length < 2 || batch.Length > _settings.BatchSize) || plan.Sum(batch => batch.Length) != ids.Count ||
                !plan.SelectMany(batch => batch).ToHashSet(StringComparer.Ordinal).SetEquals(ids)) throw new InvalidDataException("Invalid tournament round plan.");
            var pending = plan.Select((batch, index) => (Id: $"ranking-{round}-{index}", Batch: batch, Index: index)).ToDictionary(value => value.Id, StringComparer.Ordinal);
            var results = new Dictionary<string, string[]>(StringComparer.Ordinal);
            await foreach (var response in _runner.RunAsync(Requests(), workingDirectory, $"Global ranking round {round + 1}", progress, token,
                response => GlobalRankingRequest.Parse(response.Text, pending[response.Id].Batch.ToHashSet(StringComparer.Ordinal))))
            {
                var order = GlobalRankingRequest.Parse(response.Text, pending[response.Id].Batch.ToHashSet(StringComparer.Ordinal));
                await store.WriteAsync($"ranking/round-{round}/result-{pending[response.Id].Index}.json", order, token);
                results.Add(response.Id, order);
                _context?.Report($"Global ranking round {round + 1}: {results.Count:N0} of {plan.Length:N0} comparisons saved",
                    91 + 6d * (round + (double)results.Count / plan.Length) / _settings.MaxRounds);
            }
            var points = new Dictionary<string, decimal>(state.Points, StringComparer.Ordinal);
            var meetings = new Dictionary<string, int>(state.Meetings, StringComparer.Ordinal);
            foreach (var entry in pending.Values)
            {
                var order = results[entry.Id];
                for (var index = 0; index < order.Length; index++)
                {
                    // Full batches receive N-1,...,0 points; smaller batches get the same range.
                    points[order[index]] += (decimal)(_settings.BatchSize - 1) * (order.Length - 1 - index) / (order.Length - 1);
                    for (var other = index + 1; other < order.Length; other++)
                    { var pair = Pair(order[index], order[other]); meetings[pair] = meetings.GetValueOrDefault(pair) + 1; }
                }
            }
            var previous = state.Order.Select((id, index) => (id, index)).ToDictionary(value => value.id, value => value.index, StringComparer.Ordinal);
            var next = state.Order.OrderByDescending(id => points[id]).ThenBy(id => previous[id]).ToArray();
            var k = Math.Min(_settings.TopK, ids.Count);
            var overlap = (double)next.Take(k).Count(id => state.Order.Take(k).Contains(id)) / k;
            var movements = next.Select((id, index) => Math.Abs(index - previous[id])).Order().ToArray();
            var median = (movements[(movements.Length - 1) / 2] + movements[movements.Length / 2]) / 2d;
            var stable = overlap >= _settings.TopOverlapThreshold && median <= ids.Count * _settings.MaxMedianMovementFraction ? state.StableCount + 1 : 0;
            var completed = round + 1;
            var reason = plan.Length == 1 ? "singleComparison" : completed >= _settings.MinRounds && stable >= _settings.StableRounds ? "stable" :
                completed == _settings.MaxRounds ? "maxRounds" : null;
            state = new RankingState(completed, next, points, meetings, stable, reason);
            // Commit points only after the entire round. Replaying an interrupted round cannot add points twice.
            await store.WriteAsync("ranking/state.json", state, token);

            async IAsyncEnumerable<AiBatchRequest> Requests()
            {
                foreach (var entry in pending.Values)
                {
                    var inputs = new List<BestPictureInput>();
                    foreach (var id in entry.Batch)
                    {
                        var item = byId[id]; var picture = await analyses.ReadAsync(item.PictureId, token);
                        inputs.Add(new BestPictureInput(picture with { Id = id }, Path.IsPathRooted(picture.OriginalPath) ? picture.OriginalPath : Path.Combine(album, picture.OriginalPath)));
                    }
                    yield return GlobalRankingRequest.Create(entry.Id, _model, inputs, _settings, token);
                }
            }
        }
        var ranked = state.Order.Select((id, index) => byId[id] with { TournamentRank = index }).ToArray();
        var varied = Diversify(ranked, categories, _settings, token);
        var varietyRanks = varied.Select((id, index) => (id, index)).ToDictionary(value => value.id, value => value.index, StringComparer.Ordinal);
        return new GlobalRankingResult("complete", state.Round, state.StopReason ?? "maxRounds", ranked.Select(item => item with { VarietyRank = varietyRanks[item.Id] }).ToArray());
    }

    public static RankedAlbumItem[] CreateItems(IReadOnlyList<string> pictureIds, BestPictureSelectionResult selection)
    {
        var known = pictureIds.ToHashSet(StringComparer.Ordinal);
        if (known.Count != pictureIds.Count) throw new InvalidDataException("Ranking picture IDs must be unique.");
        var grouped = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<RankedAlbumItem>();
        for (var index = 0; index < selection.Groups.Length; index++)
        {
            var group = selection.Groups[index];
            if (group.PictureIds.Length < 2 || !group.PictureIds.Contains(group.BestPictureId) || group.PictureIds.Any(id => !known.Contains(id) || !grouped.Add(id)))
                throw new InvalidDataException("Ranking requires known disjoint duplicate groups and valid winners.");
            result.Add(new RankedAlbumItem($"group-{index}", group.BestPictureId, group.PictureIds, -1, -1));
        }
        result.AddRange(pictureIds.Where(id => !grouped.Contains(id)).Select(id => new RankedAlbumItem("single-" + id, id, [id], -1, -1)));
        return result.ToArray();
    }

    public static string[] Diversify(IReadOnlyList<RankedAlbumItem> ranked, CategoryNormalizationResult categories, GlobalRankingSettings settings, CancellationToken token = default)
    {
        var assignments = categories.Pictures.ToDictionary(picture => picture.PictureId, StringComparer.Ordinal);
        var weights = new[] { settings.MainSubjectPenalty, settings.SceneTypePenalty, settings.VisualCharacterPenalty, settings.ConditionsPenalty };
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var remaining = ranked.OrderBy(item => item.TournamentRank).ToList();
        var output = new List<string>();
        var window = (int)Math.Ceiling(ranked.Count * settings.MaxPromotionFraction);
        while (remaining.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var minimumRank = remaining[0].TournamentRank;
            var best = remaining.TakeWhile(item => item.TournamentRank <= minimumRank + window)
                .MaxBy(item => Utility(item))!;
            output.Add(best.Id); remaining.Remove(best);
            if (assignments.TryGetValue(best.PictureId, out var assigned))
                foreach (var category in assigned.CategoryIds.Values.SelectMany(ids => ids).Distinct(StringComparer.Ordinal)) counts[category] = counts.GetValueOrDefault(category) + 1;
        }
        return output.ToArray();

        double Utility(RankedAlbumItem item)
        {
            var utility = 1 - (double)item.TournamentRank / Math.Max(1, ranked.Count - 1);
            if (!assignments.TryGetValue(item.PictureId, out var assigned)) return utility;
            for (var index = 0; index < PhotoDimensions.Names.Length; index++)
            {
                if (!assigned.CategoryIds.TryGetValue(PhotoDimensions.Names[index], out var ids) || ids.Length == 0) continue;
                var count = ids.Max(id => counts.GetValueOrDefault(id));
                utility -= weights[index] * count / (count + 1d);
            }
            return utility;
        }
    }

    private static string[][] Schedule(RankingState state, GlobalRankingSettings settings, int seed)
    {
        var random = new Random(seed);
        var window = settings.BatchSize * settings.WindowBatches;
        var candidates = state.Round == 0 ? state.Order.ToArray() : state.Order.Select((id, index) => (id, rank: index + random.Next(-window, window + 1)))
            .OrderBy(value => value.rank).Select(value => value.id).ToArray();
        if (state.Round == 0) random.Shuffle(candidates);
        var result = new List<string[]>();
        foreach (var section in Sections(candidates, window))
        {
            string[][]? best = null; var minimumRepeats = long.MaxValue;
            for (var attempt = 0; attempt < settings.PairingAttempts; attempt++)
            {
                var shuffled = section.ToArray(); random.Shuffle(shuffled);
                var plan = Sections(shuffled, settings.BatchSize).ToArray();
                long repeats = 0;
                foreach (var batch in plan)
                    for (var index = 0; index < batch.Length; index++) for (var other = index + 1; other < batch.Length; other++)
                        repeats += state.Meetings.GetValueOrDefault(Pair(batch[index], batch[other]));
                if (repeats < minimumRepeats) { minimumRepeats = repeats; best = plan; }
            }
            result.AddRange(best!);
        }
        return result.ToArray();
    }

    private static IEnumerable<string[]> Sections(string[] items, int maximum)
    {
        var groups = (items.Length + maximum - 1) / maximum;
        var offset = 0;
        for (var index = 0; index < groups; index++)
        { var count = items.Length / groups + (index < items.Length % groups ? 1 : 0); yield return items[offset..(offset + count)]; offset += count; }
    }
    private static string Pair(string a, string b) => string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;
}
