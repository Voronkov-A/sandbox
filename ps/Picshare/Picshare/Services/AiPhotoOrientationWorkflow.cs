namespace Picshare.Services;

public sealed class AiPhotoOrientationWorkflow(IAiOrientationDetector detector, AiDuplicateOptions options,
    AiDuplicateDiagnostics? diagnostics = null)
{
    public async Task<IReadOnlyDictionary<string, int>> FindRotationsAsync(IReadOnlyList<AiRotationCandidate> candidates,
        Func<string, int, CancellationToken, Task<byte[]>> loadImage, string additionalPrompt,
        Action<AiRotationProgress>? progress, CancellationToken cancellationToken)
    {
        options.Validate();
        if (candidates.Select(item => item.PhotoId).Distinct(StringComparer.Ordinal).Count() != candidates.Count ||
            candidates.Any(item => string.IsNullOrWhiteSpace(item.PhotoId)))
            throw new ArgumentException("Orientation candidates must have distinct, nonempty IDs.", nameof(candidates));
        var pending = candidates.Where(item => !options.SkipKnownOrientations || !item.HasKnownOrientation).ToList();
        var batches = pending.Chunk(options.BatchSize).ToList();
        var rotations = new Dictionary<string, int>(StringComparer.Ordinal);
        var outcome = "failed";
        diagnostics?.OrientationStarted(candidates.Count, candidates.Count(item => !item.HasKnownOrientation), options.BatchSize, pending.Count);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var index = 0; index < batches.Count; index++)
            {
                var batch = batches[index];
                progress?.Invoke(new(index, batches.Count, rotations.Count, pending.Count));
                var photos = new List<AiPhoto>(batch.Length);
                foreach (var candidate in batch)
                    photos.Add(new(candidate.PhotoId, await loadImage(candidate.PhotoId, options.MaxImageDimension, cancellationToken).ConfigureAwait(false)));
                var result = await detector.DetectOrientationsAsync(photos, additionalPrompt, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var byId = batch.ToDictionary(item => item.PhotoId, StringComparer.Ordinal);
                if (result.Count != batch.Length) throw new InvalidDataException("AI must report an orientation for every input image.");
                foreach (var orientation in result)
                {
                    if (!byId.TryGetValue(orientation.PhotoId, out var candidate) ||
                        orientation.ClockwiseDegrees is not (0 or 90 or 180 or 270) || rotations.ContainsKey(orientation.PhotoId))
                        throw new InvalidDataException("AI returned invalid or repeated image orientations.");
                    rotations.Add(orientation.PhotoId, ((candidate.RotationDegrees - orientation.ClockwiseDegrees) % 360 + 360) % 360);
                }
                diagnostics?.OrientationBatchCompleted(index + 1, batch.Length, rotations.Count);
                progress?.Invoke(new(index + 1, batches.Count, rotations.Count, pending.Count));
            }
            outcome = "completed";
            return rotations;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        finally { diagnostics?.OrientationFinished(outcome, rotations.Count, candidates.Count - pending.Count); }
    }
}
