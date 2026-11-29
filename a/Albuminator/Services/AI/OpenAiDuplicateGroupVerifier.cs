using System.Runtime.CompilerServices;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

public sealed class OpenAiDuplicateGroupVerifier : IDuplicateGroupVerifier
{
    private readonly string _model;
    private readonly DuplicateVerificationSettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly Random _random;
    private readonly AlbumProcessContext? _context;

    public OpenAiDuplicateGroupVerifier(OpenAiSettings openAi, DuplicateVerificationSettings settings,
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

    public async Task<DuplicateVerificationResult> VerifyAsync(string analysesPath, string candidatesPath,
        string workingDirectory, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var pictures = new Dictionary<string, VerificationPicture>(StringComparer.Ordinal);
        using (var reader = new StreamReader(analysesPath))
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                var picture = JsonSerializer.Deserialize<AnalyzedPicture>(line, DuplicateDiscoveryRequest.JsonOptions)
                    ?? throw new InvalidDataException("A saved picture analysis could not be read.");
                var analysesDirectory = Path.GetDirectoryName(analysesPath)!;
                var albumDirectory = _context?.AlbumDirectory ?? (Path.GetFileName(analysesDirectory) == "process"
                    ? Path.GetDirectoryName(analysesDirectory)! : analysesDirectory);
                var path = Path.IsPathRooted(picture.OriginalPath) ? picture.OriginalPath : Path.Combine(albumDirectory, picture.OriginalPath);
                pictures.Add(picture.Id, new VerificationPicture(picture.Id, path, picture.RelativeRotation, picture.Timestamp, picture.Location));
            }
        }
        var candidates = new List<string[]>();
        var unresolved = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = new StreamReader(candidatesPath))
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                var group = JsonSerializer.Deserialize<DuplicateCandidateGroup>(line, DuplicateDiscoveryRequest.JsonOptions)
                    ?? throw new InvalidDataException("A saved candidate group could not be read.");
                if (group.PictureIds.Length < 2 || !group.PictureIds.Contains(group.RepresentativePictureId) ||
                    group.PictureIds.Any(id => !pictures.ContainsKey(id) || !unresolved.Add(id)))
                    throw new InvalidDataException("Candidate groups must contain known, disjoint picture identifiers.");
                candidates.Add(group.PictureIds);
            }
        }
        var verified = new List<VerifiedDuplicateGroup>();
        var singletons = new List<string>();
        var status = "complete";
        string? reason = null;
        var requestCount = 0;
        var imageCount = 0;
        var requestSequence = 0;
        var operationId = _context?.OperationId ?? Guid.NewGuid().ToString("N");

        for (var groupIndex = 0; groupIndex < candidates.Count; groupIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stable = new List<Cluster>();
            var complete = true;
            try
            {
                progress?.Report($"Verifying candidate group {groupIndex + 1:N0} of {candidates.Count:N0} ({candidates[groupIndex].Length:N0} pictures)…");
                _context?.Report($"Verifying group {groupIndex + 1:N0} of {candidates.Count:N0}", 65 + 15d * groupIndex / candidates.Count);
                await PartitionAsync(candidates[groupIndex], stable);
                if (candidates[groupIndex].Length > _settings.BatchSize)
                {
                    for (var repair = 0; repair < _settings.MaxRepairIterations; repair++)
                    {
                        var proposed = stable.ToList();
                        var lastRatio = 1d;
                        for (var iteration = 1; iteration <= _settings.MaxMergeIterations && proposed.Count > 1; iteration++)
                        {
                            var allComparedTogether = proposed.Count <= _settings.BatchSize;
                            var shuffled = proposed.OrderBy(cluster => cluster.RepresentativeId, StringComparer.Ordinal).ToArray();
                            _random.Shuffle(shuffled);
                            var next = new List<Cluster>();
                            var pending = new Dictionary<string, Cluster[]>(StringComparer.Ordinal);
                            await foreach (var response in _runner.RunAsync(MergeRequests(), workingDirectory,
                                "Comparing duplicate representatives", progress, cancellationToken,
                                response => DuplicateVerificationRequest.ParsePartition(response.Text,
                                    pending[response.Id].Select(cluster => cluster.RepresentativeId).ToHashSet(StringComparer.Ordinal))))
                            {
                                var inputs = pending[response.Id].ToDictionary(cluster => cluster.RepresentativeId, StringComparer.Ordinal);
                                var partition = DuplicateVerificationRequest.ParsePartition(response.Text, inputs.Keys.ToHashSet(StringComparer.Ordinal));
                                foreach (var group in partition.Groups)
                                    next.Add(new Cluster(group.PictureIds.SelectMany(id => inputs[id].PictureIds).ToArray(),
                                        group.RepresentativePictureId, NeedsValidation: true));
                                next.AddRange(partition.SingletonIds.Concat(partition.UncertainIds).Select(id => inputs[id]));
                                pending.Remove(response.Id);
                            }
                            lastRatio = (double)next.Count / proposed.Count;
                            proposed = next;
                            if (allComparedTogether) break;
                            if (iteration >= _settings.MinMergeIterations && lastRatio >= _settings.ReductionThreshold) break;
                            if (iteration == _settings.MaxMergeIterations && proposed.Count > 1 && lastRatio < _settings.ReductionThreshold)
                            {
                                complete = false;
                                status = "iteration_limit";
                                reason = "Representative comparison reached duplicateVerification.maxMergeIterations.";
                            }

                            async IAsyncEnumerable<AiBatchRequest> MergeRequests()
                            {
                                foreach (var batch in shuffled.Chunk(_settings.BatchSize))
                                {
                                    if (batch.Length == 1) { next.Add(batch[0]); continue; }
                                    var request = Create(batch.Select(cluster => cluster.RepresentativeId).ToArray());
                                    pending.Add(request.Id, batch);
                                    yield return request;
                                    await Task.CompletedTask;
                                }
                            }
                        }

                        var regrouped = false;
                        foreach (var proposal in proposed.Where(cluster => cluster.NeedsValidation).OrderBy(cluster => cluster.RepresentativeId, StringComparer.Ordinal))
                        {
                            // Keep the previous directly checked fragments until every replacement is valid.
                            // A budget stop halfway through cannot promote an unchecked merge.
                            var matching = new List<string> { proposal.RepresentativeId };
                            var rejected = new List<string>();
                            var uncertain = new List<string>();
                            var pending = new Dictionary<string, string[]>(StringComparer.Ordinal);
                            await foreach (var response in _runner.RunAsync(ValidationRequests(), workingDirectory,
                                "Checking duplicate group members", progress, cancellationToken,
                                response => DuplicateVerificationRequest.ParseValidation(response.Text, pending[response.Id].ToHashSet(StringComparer.Ordinal))))
                            {
                                var result = DuplicateVerificationRequest.ParseValidation(response.Text,
                                    pending[response.Id].ToHashSet(StringComparer.Ordinal));
                                matching.AddRange(result.MatchingIds);
                                rejected.AddRange(result.RejectedIds);
                                uncertain.AddRange(result.UncertainIds);
                                pending.Remove(response.Id);
                            }
                            var replacement = new List<Cluster> { new(matching.ToArray(), proposal.RepresentativeId) };
                            await PartitionAsync(rejected.Concat(uncertain).ToArray(), replacement);
                            regrouped |= rejected.Count + uncertain.Count > _settings.BatchSize;
                            var members = proposal.PictureIds.ToHashSet(StringComparer.Ordinal);
                            stable.RemoveAll(cluster => members.Contains(cluster.RepresentativeId));
                            stable.AddRange(replacement);

                            async IAsyncEnumerable<AiBatchRequest> ValidationRequests()
                            {
                                foreach (var batch in proposal.PictureIds.Where(id => id != proposal.RepresentativeId).Chunk(_settings.BatchSize - 1))
                                {
                                    var request = Create([proposal.RepresentativeId, .. batch], proposal.RepresentativeId);
                                    pending.Add(request.Id, batch);
                                    yield return request;
                                    await Task.CompletedTask;
                                }
                            }
                        }
                        if (!regrouped) break;
                        if (repair + 1 == _settings.MaxRepairIterations)
                        {
                            complete = false;
                            status = "iteration_limit";
                            reason = "Regrouping rejected members reached duplicateVerification.maxRepairIterations.";
                        }
                    }
                }
            }
            catch (VerificationLimitException ex)
            {
                complete = false;
                status = ex.Status;
                reason = ex.Message;
            }
            foreach (var cluster in stable)
            {
                if (cluster.Uncertain || cluster.PictureIds.Length == 1 && !complete) continue;
                if (cluster.PictureIds.Length > 1) verified.Add(new VerifiedDuplicateGroup(cluster.PictureIds, cluster.RepresentativeId));
                else singletons.Add(cluster.RepresentativeId);
                unresolved.ExceptWith(cluster.PictureIds);
            }
            if (status is "request_limit" or "image_limit") break;
        }
        progress?.Report($"Image verification: {verified.Count:N0} duplicate groups; {unresolved.Count:N0} pictures unresolved.");
        return new DuplicateVerificationResult(status, verified.ToArray(), singletons.ToArray(), unresolved.Order(StringComparer.Ordinal).ToArray(), reason);

        AiBatchRequest Create(string[] ids, string? anchorId = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requestCount >= _settings.MaxRequests)
                throw new VerificationLimitException("request_limit", "Image verification reached duplicateVerification.maxRequests.");
            if (ids.Length > _settings.MaxImageInputs - imageCount)
                throw new VerificationLimitException("image_limit", "Image verification reached duplicateVerification.maxImageInputs, including repeated representatives.");
            requestCount++;
            imageCount += ids.Length;
            return DuplicateVerificationRequest.Create($"verify-{operationId}-{requestSequence++}", _model,
                ids.Select(id => pictures[id]).ToArray(), _settings, cancellationToken, anchorId);
        }

        async Task PartitionAsync(string[] ids, List<Cluster> destination)
        {
            var pending = new Dictionary<string, string[]>(StringComparer.Ordinal);
            await foreach (var response in _runner.RunAsync(Requests(), workingDirectory, "Partitioning candidate images", progress, cancellationToken,
                response => DuplicateVerificationRequest.ParsePartition(response.Text, pending[response.Id].ToHashSet(StringComparer.Ordinal))))
            {
                var partition = DuplicateVerificationRequest.ParsePartition(response.Text, pending[response.Id].ToHashSet(StringComparer.Ordinal));
                destination.AddRange(partition.Groups.Select(group => new Cluster(group.PictureIds, group.RepresentativePictureId)));
                destination.AddRange(partition.SingletonIds.Select(id => new Cluster([id], id)));
                destination.AddRange(partition.UncertainIds.Select(id => new Cluster([id], id, Uncertain: true)));
                pending.Remove(response.Id);
            }

            async IAsyncEnumerable<AiBatchRequest> Requests()
            {
                foreach (var batch in ids.Chunk(_settings.BatchSize))
                {
                    if (batch.Length == 1) { destination.Add(new Cluster(batch, batch[0])); continue; }
                    var request = Create(batch);
                    pending.Add(request.Id, batch);
                    yield return request;
                    await Task.CompletedTask;
                }
            }
        }
    }

    private sealed record Cluster(string[] PictureIds, string RepresentativeId, bool NeedsValidation = false, bool Uncertain = false);
    private sealed class VerificationLimitException(string status, string message) : Exception(message)
    {
        public string Status { get; } = status;
    }
}
