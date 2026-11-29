using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Albuminator.Services.AI;

public sealed record AiBatchRequest(string Id, byte[] Json);
public sealed record AiBatchResponse(string Id, string Text);

// All AI phases share bounded uploads, result matching, cancellation and remote cleanup.
public sealed class AiBatchRunner
{
    private readonly IAiBatchClient _client;
    private readonly TimeSpan _pollInterval;
    private readonly int _maximumBatchBytes;
    private readonly int _maximumBatchRequests;
    private readonly bool _sequential;

    public AiBatchRunner(IAiBatchClient client, TimeSpan? pollInterval = null,
        int maximumBatchBytes = 100_000_000, int maximumBatchRequests = 1000, bool sequential = false)
    {
        if (maximumBatchBytes is <= 0 or > 200_000_000 || maximumBatchRequests is <= 0 or > 50_000)
            throw new ArgumentOutOfRangeException(nameof(maximumBatchBytes));
        _client = client;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(15);
        _maximumBatchBytes = maximumBatchBytes;
        _maximumBatchRequests = maximumBatchRequests;
        _sequential = sequential;
    }

    public async IAsyncEnumerable<AiBatchResponse> RunAsync(IAsyncEnumerable<AiBatchRequest> requests,
        string workingDirectory, string phase, IProgress<string>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken, Action<AiBatchResponse>? validateResponse = null)
    {
        if (_sequential)
        {
            var chunk = new List<AiBatchRequest>();
            long bytes = 0;
            await foreach (var request in requests.WithCancellation(cancellationToken))
            {
                if (chunk.Count > 0 && (chunk.Count >= _maximumBatchRequests || bytes + request.Json.Length + 1 > _maximumBatchBytes))
                {
                    await foreach (var response in RunChunk()) yield return response;
                    chunk.Clear(); bytes = 0;
                }
                chunk.Add(request); bytes += request.Json.Length + 1;
            }
            if (chunk.Count > 0) await foreach (var response in RunChunk()) yield return response;
            yield break;

            IAsyncEnumerable<AiBatchResponse> RunChunk() => new AiBatchRunner(_client, _pollInterval, _maximumBatchBytes, _maximumBatchRequests)
                .RunAsync(Enumerate(), workingDirectory, phase, progress, cancellationToken, validateResponse);
            async IAsyncEnumerable<AiBatchRequest> Enumerate()
            { foreach (var request in chunk) { yield return request; await Task.CompletedTask; } }
        }
        var batches = new List<SubmittedBatch>();
        var files = new HashSet<string>(StringComparer.Ordinal);
        var allIds = new HashSet<string>(StringComparer.Ordinal);
        var chunkIds = new HashSet<string>(StringComparer.Ordinal);
        var inputPath = Path.Combine(workingDirectory, $"requests-{Guid.NewGuid():N}.jsonl");
        FileStream? input = null;
        try
        {
            await foreach (var request in requests.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!allIds.Add(request.Id)) throw new PhotoAnalysisException("An AI request identifier was repeated.");
                if (request.Json.Length + 1 > _maximumBatchBytes)
                    throw new PhotoAnalysisException("An AI request exceeds the batch upload limit.");
                if (input is not null && (chunkIds.Count >= _maximumBatchRequests || input.Length + request.Json.Length + 1 > _maximumBatchBytes))
                {
                    await input.DisposeAsync();
                    input = null;
                    await SubmitAsync();
                    chunkIds = new HashSet<string>(StringComparer.Ordinal);
                }
                input ??= new FileStream(inputPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
                await input.WriteAsync(request.Json, cancellationToken);
                await input.WriteAsync("\n"u8.ToArray(), cancellationToken);
                chunkIds.Add(request.Id);
            }
            if (input is not null)
            {
                await input.DisposeAsync();
                input = null;
                await SubmitAsync();
            }
            if (File.Exists(inputPath)) File.Delete(inputPath);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (batches.Any(batch => !batch.Downloaded))
            {
                foreach (var batch in batches.Where(batch => !batch.Downloaded))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var status = await _client.GetAsync(batch.Id, cancellationToken);
                    batch.Terminal = status.Status is "completed" or "failed" or "expired" or "cancelled";
                    batch.Completed = status.Completed;
                    if (status.OutputFileId is { } outputId) files.Add(outputId);
                    if (status.ErrorFileId is { } errorId) files.Add(errorId);
                    if (status.Status is "failed" or "expired" or "cancelled" || status.Failed > 0)
                        throw new PhotoAnalysisException("An AI batch failed or did not complete every request. The album was not created.");
                    progress?.Report($"{phase}: {batches.Sum(b => b.Completed):N0} of {allIds.Count:N0} requests. Batch jobs may take up to 24 hours…");
                    if (status.Status != "completed") continue;
                    if (status.OutputFileId is null) throw new PhotoAnalysisException("AI completed a batch without an output file.");
                    var received = 0;
                    var lines = _client is IAiResultCheckpoint checkpoints
                        ? checkpoints.ReadValidatedOutputLinesAsync(status.OutputFileId, Validate, cancellationToken)
                        : _client.ReadOutputLinesAsync(status.OutputFileId, cancellationToken);
                    await foreach (var line in lines)
                    {
                        var response = ParseResponse(line);
                        if (!batch.RequestIds.Contains(response.Id)) throw new PhotoAnalysisException("AI returned an unknown request identifier.");
                        if (!seen.Add(response.Id)) throw new PhotoAnalysisException("AI returned a duplicate result.");
                        if (_client is not IAiResultCheckpoint) validateResponse?.Invoke(response);
                        received++;
                        yield return response;
                    }
                    if (received != batch.RequestIds.Count) throw new PhotoAnalysisException("AI did not return a result for every request.");
                    batch.Downloaded = true;

                    void Validate(string line)
                    {
                        var response = ParseResponse(line);
                        if (!batch.RequestIds.Contains(response.Id)) throw new PhotoAnalysisException("AI returned an unknown request identifier.");
                        validateResponse?.Invoke(response);
                    }
                }
                if (batches.Any(batch => !batch.Downloaded)) await Task.Delay(_pollInterval, cancellationToken);
            }
        }
        finally
        {
            await CleanupAsync();
        }

        async Task CleanupAsync()
        {
            if (input is not null) await input.DisposeAsync();
            if (File.Exists(inputPath)) File.Delete(inputPath);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            foreach (var batch in batches.Where(batch => !batch.Terminal))
            {
                try { await _client.CancelAsync(batch.Id, cleanup.Token); }
                catch (Exception) { } // Cleanup must not hide the original failure or cancellation.
            }
            foreach (var file in files)
            {
                try { await _client.DeleteFileAsync(file, cleanup.Token); }
                catch (Exception) { }
            }
        }

        async Task SubmitAsync()
        {
            await using var source = File.OpenRead(inputPath);
            var inputId = await _client.UploadAsync(source, cancellationToken);
            files.Add(inputId);
            var job = await _client.CreateAsync(inputId, cancellationToken);
            batches.Add(new SubmittedBatch(job.Id, chunkIds));
            progress?.Report($"{phase}: submitted batch {batches.Count:N0} ({chunkIds.Count:N0} requests)…");
        }
    }

    private static AiBatchResponse ParseResponse(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var id = root.GetProperty("custom_id").GetString();
            if (string.IsNullOrEmpty(id)) throw new PhotoAnalysisException("AI returned an invalid request identifier.");
            if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
                throw new PhotoAnalysisException("AI could not complete a request. The album was not created.");
            var response = root.GetProperty("response");
            if (response.GetProperty("status_code").GetInt32() != 200)
                throw new PhotoAnalysisException("AI could not complete a request. The album was not created.");
            var body = response.GetProperty("body");
            if (body.GetProperty("status").GetString() != "completed")
                throw new PhotoAnalysisException("AI returned an incomplete analysis. The album was not created.");
            string? text = null;
            foreach (var item in body.GetProperty("output").EnumerateArray())
            {
                if (item.GetProperty("type").GetString() != "message") continue;
                foreach (var part in item.GetProperty("content").EnumerateArray())
                {
                    if (part.GetProperty("type").GetString() == "refusal")
                        throw new PhotoAnalysisException("AI declined an analysis request. The album was not created.");
                    if (part.GetProperty("type").GetString() != "output_text") continue;
                    if (text is not null) throw new PhotoAnalysisException("AI returned an ambiguous analysis.");
                    text = part.GetProperty("text").GetString();
                }
            }
            return new AiBatchResponse(id, text ?? throw new PhotoAnalysisException("AI returned no analysis."));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {
            // Provider JSON may contain private input. Never surface its contents or parse errors.
            throw new PhotoAnalysisException("AI returned a malformed response. The album was not created.");
        }
    }

    private sealed class SubmittedBatch(string id, HashSet<string> requestIds)
    {
        public string Id { get; } = id;
        public HashSet<string> RequestIds { get; } = requestIds;
        public bool Downloaded { get; set; }
        public bool Terminal { get; set; }
        public int Completed { get; set; }
    }
}
