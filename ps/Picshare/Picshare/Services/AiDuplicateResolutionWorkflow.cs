namespace Picshare.Services;

public sealed class AiDuplicateResolutionWorkflow(IAiBestPhotoSelector selector, AiDuplicateOptions options,
    AiDuplicateDiagnostics? diagnostics = null, Random? random = null, IReadOnlyList<AiPhotoSelectionCriterion>? customCriteria = null)
{
    public async Task<IReadOnlyList<AiResolvedDuplicateGroup>> ResolveAsync(IReadOnlyList<AiDuplicateResolutionGroup> groups,
        Func<string, int, CancellationToken, Task<byte[]>> loadImage, IReadOnlyList<string> criteria, string additionalPrompt,
        Func<AiResolvedDuplicateGroup, CancellationToken, Task> saveGroup,
        Action<AiDuplicateResolutionProgress>? progress, CancellationToken cancellationToken)
    {
        options.Validate();
        AiPhotoSelectionCriterion.Select(criteria, customCriteria);
        var allIds = groups.SelectMany(group => group.PhotoIds).ToArray();
        if (groups.Any(group => string.IsNullOrWhiteSpace(group.GroupId)) ||
            groups.Select(group => group.GroupId).Distinct(StringComparer.Ordinal).Count() != groups.Count ||
            allIds.Any(string.IsNullOrWhiteSpace) || allIds.Distinct(StringComparer.Ordinal).Count() != allIds.Length)
            throw new ArgumentException("Duplicate groups must have distinct, nonempty group and photo IDs.", nameof(groups));
        var pending = groups.Where(group => group.PhotoIds.Count >= 2 && string.IsNullOrWhiteSpace(group.BestPhotoId)).ToArray();
        var batches = pending.Sum(group => (group.PhotoIds.Count - 2) / (options.BatchSize - 1) + 1);
        var completedBatches = 0;
        var resolved = new List<AiResolvedDuplicateGroup>();
        var outcome = "failed";
        diagnostics?.ResolutionStarted(groups.Count, pending.Length, options, criteria.Count);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var groupIndex = 0; groupIndex < pending.Length; groupIndex++)
            {
                var group = pending[groupIndex];
                AiPhoto? winner = null;
                var next = 0;
                var round = 0;
                while (next < group.PhotoIds.Count)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    round++;
                    progress?.Invoke(new(groupIndex + 1, pending.Length, round, completedBatches, batches));
                    var batch = new List<AiPhoto>(options.BatchSize);
                    if (winner is not null) batch.Add(winner);
                    while (batch.Count < options.BatchSize && next < group.PhotoIds.Count)
                    {
                        var id = group.PhotoIds[next++];
                        batch.Add(new(id, await loadImage(id, options.MaxImageDimension, cancellationToken).ConfigureAwait(false)));
                    }
                    var presented = batch.ToArray();
                    // Album order determines which new photos enter each round. Presentation
                    // order is shuffled so the carried winner has no privileged input position.
                    (random ?? Random.Shared).Shuffle(presented);
                    var best = await selector.SelectBestAsync(presented, criteria, additionalPrompt, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    winner = batch.FirstOrDefault(photo => photo.Id == best)
                        ?? throw new InvalidDataException("AI selected a photo outside the current batch.");
                    completedBatches++;
                    diagnostics?.ResolutionBatchCompleted(groupIndex + 1, round, batch.Count);
                    progress?.Invoke(new(groupIndex + 1, pending.Length, round, completedBatches, batches));
                }
                var result = new AiResolvedDuplicateGroup(group.GroupId, winner!.Id);
                cancellationToken.ThrowIfCancellationRequested();
                await saveGroup(result, cancellationToken).ConfigureAwait(false);
                resolved.Add(result);
                diagnostics?.ResolutionGroupCompleted(resolved.Count, pending.Length);
            }
            outcome = "completed";
            return resolved;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        finally { diagnostics?.ResolutionFinished(outcome, resolved.Count); }
    }
}
