using System.Runtime.CompilerServices;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

public sealed class OpenAiPhotoAnalyzer : IPhotoAnalyzer
{
    private readonly OpenAiSettings _settings;
    private readonly AiBatchRunner _runner;
    private readonly bool _allowLegacyDimensions;

    public OpenAiPhotoAnalyzer(OpenAiSettings settings, IAiBatchClient? client = null,
        TimeSpan? pollInterval = null, int maximumBatchBytes = 100_000_000, int maximumBatchRequests = 1000,
        AlbumProcessContext? context = null)
    {
        settings.Validate();
        _settings = settings;
        _allowLegacyDimensions = context?.Checkpoint.Configuration?.PhotoAnalysisSchemaVersion == 1;
        _runner = new AiBatchRunner(client ?? new OpenAiBatchClient(settings.ApiKey), pollInterval,
            context?.Checkpoint.Configuration?.Processing.MaxBatchBytes ?? maximumBatchBytes,
            context?.Checkpoint.Configuration?.Processing.MaxBatchRequests ?? maximumBatchRequests, sequential: context is not null);
    }

    public async IAsyncEnumerable<AnalyzedPicture> AnalyzeAsync(IReadOnlyList<Picture> pictures,
        string workingDirectory, IProgress<string>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var metadata = new Dictionary<int, PhotoMetadata>();
        await foreach (var response in _runner.RunAsync(PrepareAsync(), workingDirectory, "Photo analysis", progress, cancellationToken,
            response => PhotoAnalysisRequest.ParseResult(response, pictures, _allowLegacyDimensions)))
        {
            var result = PhotoAnalysisRequest.ParseResult(response, pictures, _allowLegacyDimensions);
            var original = metadata[result.Index];
            metadata.Remove(result.Index);
            yield return result.Picture with
            {
                OriginalRotation = original.OriginalRotation,
                OriginalMirrored = original.OriginalMirrored,
                Location = original.Location,
                Timestamp = original.Timestamp
            };
        }

        async IAsyncEnumerable<AiBatchRequest> PrepareAsync()
        {
            for (var index = 0; index < pictures.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Preparing pictures: {index + 1:N0} of {pictures.Count:N0}…");
                var prepared = AiPhotoImageEncoder.Encode(pictures[index].Path, _settings.ImageMaxDimension, cancellationToken);
                metadata.Add(index, prepared.Metadata);
                yield return new AiBatchRequest($"picture-{index}", PhotoAnalysisRequest.CreateLine(index, _settings.Model, prepared, _settings.MaxOutputTokens));
                await Task.CompletedTask;
            }
        }
    }
}
