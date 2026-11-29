using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

internal sealed record SelectionGroupState(string[] Order, int ComparedCount = 0, string? BestPictureId = null);
internal sealed record SelectionComparison(int GroupIndex, int StartingCount, int NextCount, string[] PictureIds);
internal sealed record SelectionWave(int Index, SelectionComparison[] Comparisons, bool Complete = false);

public sealed class OpenAiBestPictureSelector : IBestPictureSelector
{
    private readonly string _model;
    private readonly BestPictureSelectionSettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly AlbumProcessContext? _context;

    public OpenAiBestPictureSelector(OpenAiSettings openAi, BestPictureSelectionSettings settings,
        IAiBatchClient client, TimeSpan? pollInterval = null, AlbumProcessContext? context = null)
    {
        openAi.Validate(); settings.Validate();
        _model = openAi.Model; _settings = settings; _context = context;
        _runner = new AiBatchRunner(client, pollInterval,
            context?.Checkpoint.Configuration?.Processing.MaxBatchBytes ?? 16_000_000,
            context?.Checkpoint.Configuration?.Processing.MaxBatchRequests ?? 100, sequential: true);
    }

    public async Task<BestPictureSelectionResult> SelectAsync(string analysesPath, DuplicateVerificationResult verification,
        string workingDirectory, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (verification.Groups.Length == 0) return BestPictureSelectionResult.Empty;
        var store = _context?.Store ?? new CheckpointStore(workingDirectory);
        var offsets = new Dictionary<string, (long Offset, int Length)>(StringComparer.Ordinal);
        using (var reader = new StreamReader(analysesPath, Encoding.UTF8))
        {
            long offset = 0;
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, CheckpointStore.JsonOptions)
                    ?? throw new InvalidDataException("A saved picture analysis is missing.");
                var length = Encoding.UTF8.GetByteCount(line);
                if (!offsets.TryAdd(picture.Id, (offset, length))) throw new InvalidDataException("Picture analysis IDs must be unique.");
                offset += length + 1; // The private analysis snapshot is UTF-8 without a BOM, with LF separators.
            }
        }
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in verification.Groups)
            if (group.PictureIds.Length < 2 || group.PictureIds.Any(id => !offsets.ContainsKey(id) || !claimed.Add(id)))
                throw new InvalidDataException("Best-picture selection requires known, disjoint verified duplicate groups.");

        var states = new SelectionGroupState[verification.Groups.Length];
        for (var index = 0; index < states.Length; index++)
        {
            var group = verification.Groups[index];
            var state = await store.ReadAsync<SelectionGroupState>(GroupName(index), cancellationToken);
            if (state is null)
            {
                var order = group.PictureIds.Order(StringComparer.Ordinal).ToArray();
                var random = _context is null ? Random.Shared : new Random(_context.RandomSeed ^ index * 397);
                random.Shuffle(order);
                state = new SelectionGroupState(order);
                await store.WriteAsync(GroupName(index), state, cancellationToken);
            }
            if (!state.Order.Order(StringComparer.Ordinal).SequenceEqual(group.PictureIds.Order(StringComparer.Ordinal)) ||
                state.ComparedCount < 0 || state.ComparedCount > state.Order.Length ||
                (state.ComparedCount == 0 ? state.BestPictureId is not null :
                    state.BestPictureId is null || !state.Order.Take(state.ComparedCount).Contains(state.BestPictureId)))
                throw new InvalidDataException("A saved best-picture group checkpoint is inconsistent with its verified members.");
            states[index] = state;
        }
        var analysesDirectory = Path.GetDirectoryName(analysesPath)!;
        var album = _context?.AlbumDirectory ?? (Path.GetFileName(analysesDirectory) == "process" ? Path.GetDirectoryName(analysesDirectory)! : analysesDirectory);
        await using var analyses = new FileStream(analysesPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1, useAsync: true);
        var wave = await store.ReadAsync<SelectionWave>("selection/wave.json", cancellationToken);
        Report();
        while (states.Any(state => state.ComparedCount < state.Order.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (wave is null || wave.Complete)
            {
                var comparisons = new List<SelectionComparison>();
                for (var index = 0; index < states.Length; index++)
                {
                    var state = states[index];
                    if (state.ComparedCount == state.Order.Length) continue;
                    var next = state.Order.Skip(state.ComparedCount).Take(_settings.BatchSize - (state.BestPictureId is null ? 0 : 1)).ToArray();
                    var inputs = state.BestPictureId is { } winner ? new[] { winner }.Concat(next).ToArray() : next;
                    comparisons.Add(new SelectionComparison(index, state.ComparedCount, state.ComparedCount + next.Length, inputs));
                }
                wave = new SelectionWave((wave?.Index ?? -1) + 1, comparisons.ToArray());
                // Preserve the WHOLE wave before submission. On restart its original request composition
                // is replayed, including already checkpointed winners, so pending jobs are not resubmitted.
                await store.WriteAsync("selection/wave.json", wave, cancellationToken);
            }
            var pending = new Dictionary<string, SelectionComparison>(StringComparer.Ordinal);
            foreach (var comparison in wave.Comparisons)
            {
                if (comparison.GroupIndex < 0 || comparison.GroupIndex >= states.Length) throw InvalidWave();
                ValidateComparison(comparison, states[comparison.GroupIndex]);
                var id = $"best-{comparison.GroupIndex}-{comparison.StartingCount}";
                if (!pending.TryAdd(id, comparison)) throw InvalidWave();
            }
            await foreach (var response in _runner.RunAsync(Requests(), workingDirectory, "Choosing best duplicate pictures", progress, cancellationToken,
                response => BestPictureSelectionRequest.ParseResult(response.Text, pending[response.Id].PictureIds.ToHashSet(StringComparer.Ordinal))))
            {
                var comparison = pending[response.Id];
                var winner = BestPictureSelectionRequest.ParseResult(response.Text, comparison.PictureIds.ToHashSet(StringComparer.Ordinal));
                var state = states[comparison.GroupIndex];
                if (state.ComparedCount == comparison.StartingCount)
                {
                    state = state with { ComparedCount = comparison.NextCount, BestPictureId = winner };
                    await store.WriteAsync(GroupName(comparison.GroupIndex), state, cancellationToken);
                    states[comparison.GroupIndex] = state;
                }
                else if (state.BestPictureId != winner) throw InvalidWave();
                Report();
            }
            wave = wave with { Complete = true };
            await store.WriteAsync("selection/wave.json", wave, cancellationToken);

            async IAsyncEnumerable<AiBatchRequest> Requests()
            {
                foreach (var pair in pending)
                {
                    var inputs = new List<BestPictureInput>();
                    foreach (var id in pair.Value.PictureIds)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var reference = offsets[id];
                        var bytes = new byte[reference.Length];
                        analyses.Position = reference.Offset;
                        await analyses.ReadExactlyAsync(bytes, cancellationToken);
                        var picture = JsonSerializer.Deserialize<AnalyzedPicture>(bytes, CheckpointStore.JsonOptions)
                            ?? throw new InvalidDataException("A saved picture analysis is missing.");
                        var path = Path.IsPathRooted(picture.OriginalPath) ? picture.OriginalPath : Path.Combine(album, picture.OriginalPath);
                        inputs.Add(new BestPictureInput(picture, path));
                    }
                    yield return BestPictureSelectionRequest.Create(pair.Key, _model, inputs, _settings, cancellationToken);
                }
            }
        }
        return new BestPictureSelectionResult("complete", verification.Groups.Select((group, index) =>
            new BestPictureChoice(group.PictureIds, states[index].BestPictureId!)).ToArray());

        void Report()
        {
            var checkedCount = states.Sum(state => state.ComparedCount);
            var count = states.Sum(state => state.Order.Length);
            var message = $"Best-picture selection: {states.Count(state => state.ComparedCount == state.Order.Length):N0} of {states.Length:N0} groups; {checkedCount:N0} of {count:N0} pictures compared";
            progress?.Report(message);
            _context?.Report(message, 80 + 10d * checkedCount / count);
        }
    }

    private void ValidateComparison(SelectionComparison comparison, SelectionGroupState state)
    {
        var newCount = comparison.NextCount - comparison.StartingCount;
        var incumbentCount = comparison.StartingCount > 0 ? 1 : 0;
        if (newCount < 1 || comparison.StartingCount < 0 || comparison.NextCount > state.Order.Length ||
            comparison.PictureIds.Length != newCount + incumbentCount || comparison.PictureIds.Length < 2 || comparison.PictureIds.Length > _settings.BatchSize)
            throw InvalidWave();
        if (state.ComparedCount != comparison.StartingCount && state.ComparedCount != comparison.NextCount) throw InvalidWave();
        if (!comparison.PictureIds.Skip(incumbentCount).SequenceEqual(state.Order.Skip(comparison.StartingCount).Take(newCount))) throw InvalidWave();
        if (incumbentCount == 0) return;
        var incumbent = comparison.PictureIds[0];
        if (!state.Order.Take(comparison.StartingCount).Contains(incumbent) ||
            state.ComparedCount == comparison.StartingCount && state.BestPictureId != incumbent)
            throw InvalidWave();
    }

    private static string GroupName(int index) => $"selection/groups/{index}.json";
    private static InvalidDataException InvalidWave() => new("The saved best-picture comparison wave is inconsistent with its group checkpoints.");
}
