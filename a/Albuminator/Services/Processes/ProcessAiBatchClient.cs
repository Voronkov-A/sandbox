using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Albuminator.Services.AI;

namespace Albuminator.Services.Processes;

public sealed record SavedAiAttempt(string Payload, string? InputFileId = null, string? BatchId = null,
    bool Creating = false, string Status = "new", string? OutputFileId = null, string? ErrorFileId = null);
public sealed record SavedAiBatch(string Key, string Payload, string[] RequestIds, SavedAiAttempt[] Attempts,
    bool Complete = false, string[]? RetryIds = null, bool RetryNeedsCredits = false);
public sealed record SavedAiResult(string Line, string AttemptScope);

// Durable logical batches survive the app process; provider files are cleaned only after success or confirmed Cancel.
public sealed class ProcessAiBatchClient : IAiBatchClient, IAiResultCheckpoint
{
    private readonly IAiBatchClient _provider;
    private readonly AlbumProcessContext _context;
    private readonly ProjectSpending _spending;
    private readonly TimeSpan _pollInterval;

    public ProcessAiBatchClient(IAiBatchClient provider, AlbumProcessContext context, ProjectSpending spending, TimeSpan? pollInterval = null)
    { _provider = new RandomizedAiBatchClient(provider, context.Store); _context = context; _spending = spending; _pollInterval = pollInterval ?? TimeSpan.FromSeconds(15); }

    public async Task<string> UploadAsync(Stream jsonLines, CancellationToken cancellationToken)
    {
        var position = jsonLines.Position;
        var key = Convert.ToHexStringLower(await SHA256.HashDataAsync(jsonLines, cancellationToken));
        jsonLines.Position = position;
        var saved = await ReadAsync(key, cancellationToken);
        if (saved is null)
        {
            var payload = $"ai/payloads/{key}.jsonl";
            var path = _context.Store.PathFor(payload);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await jsonLines.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Flush(true);
            }
            File.Move(temporary, path, overwrite: true);
            var ids = new List<string>();
            using (var reader = new StreamReader(path))
            {
                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    using var document = JsonDocument.Parse(line);
                    ids.Add(document.RootElement.GetProperty("custom_id").GetString()!);
                }
            }
            var legacy = await FindLegacyPhotoBatchAsync(ids.ToArray(), cancellationToken);
            if (legacy is not null)
            {
                File.Delete(path); // The newly prepared payload was never submitted.
                return "process-input-" + legacy.Key;
            }
            saved = new SavedAiBatch(key, payload, ids.ToArray(), [new SavedAiAttempt(payload)]);
            await SaveAsync(saved, cancellationToken);
        }
        return "process-input-" + key;
    }

    private async Task<SavedAiBatch?> FindLegacyPhotoBatchAsync(string[] ids, CancellationToken token)
    {
        if (_context.Checkpoint.Configuration?.PhotoAnalysisSchemaVersion != 1 || ids.Length == 0 || ids.Any(id => !id.StartsWith("picture-", StringComparison.Ordinal))) return null;
        var directory = _context.Store.PathFor("ai/batches");
        if (!Directory.Exists(directory)) return null;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var batch = await _context.Store.ReadAsync<SavedAiBatch>("ai/batches/" + Path.GetFileName(path), token);
            if (batch is null || !batch.RequestIds.SequenceEqual(ids)) continue;
            using var reader = new StreamReader(_context.Store.PathFor(batch.Payload));
            var line = await reader.ReadLineAsync(token);
            if (line is null) continue;
            using var document = JsonDocument.Parse(line);
            var format = document.RootElement.GetProperty("body").GetProperty("text").GetProperty("format");
            if (format.GetProperty("name").GetString() == "photo_analysis" &&
                !format.GetProperty("schema").GetProperty("properties").TryGetProperty("dimensions", out _)) return batch;
        }
        return null;
    }

    public async Task<AiBatchJob> CreateAsync(string inputFileId, CancellationToken cancellationToken)
    {
        var key = Key(inputFileId, "process-input-");
        var saved = await ReadAsync(key, cancellationToken) ?? throw Missing();
        if (!saved.Complete) saved = await EnsureSubmittedAsync(saved, cancellationToken);
        return new AiBatchJob("process-batch-" + key, saved.Complete ? "completed" : "in_progress");
    }

    public async Task<AiBatchJob> GetAsync(string batchId, CancellationToken cancellationToken)
    {
        var key = Key(batchId, "process-batch-");
        var saved = await ReadAsync(key, cancellationToken) ?? throw Missing();
        if (saved.Complete) return new AiBatchJob(batchId, "completed", "process-output-" + key, Completed: saved.RequestIds.Length);
        saved = await EnsureSubmittedAsync(saved, cancellationToken);
        var status = await WithCreditsAsync(() => _provider.GetAsync(saved.Attempts[^1].BatchId!, cancellationToken), cancellationToken);
        saved = saved with { Attempts = [.. saved.Attempts[..^1], saved.Attempts[^1] with
            { Status = status.Status, OutputFileId = status.OutputFileId, ErrorFileId = status.ErrorFileId }] };
        await SaveAsync(saved, cancellationToken);
        if (status.Status is "completed" or "failed" or "expired" or "cancelled")
        {
            if (status.ErrorCodes?.Any(ProviderErrors.IsQuotaCode) == true)
            {
                foreach (var id in saved.RequestIds)
                    await _spending.RecordAsync(JsonSerializer.Serialize(new { custom_id = id, error = new { code = "insufficient_quota" } }),
                        cancellationToken, saved.Attempts[^1].Payload);
                saved = saved with { RetryIds = saved.RequestIds, RetryNeedsCredits = true };
                await SaveAsync(saved, cancellationToken);
            }
            return new AiBatchJob(batchId, "completed", "process-output-" + key, Completed: status.Completed);
        }
        return new AiBatchJob(batchId, status.Status, Completed: status.Completed);
    }

    public IAsyncEnumerable<string> ReadOutputLinesAsync(string fileId, CancellationToken cancellationToken) =>
        ReadValidatedOutputLinesAsync(fileId, _ => { }, cancellationToken);

    public async IAsyncEnumerable<string> ReadValidatedOutputLinesAsync(string fileId, Action<string> validate,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var key = Key(fileId, "process-output-");
        var saved = await ReadAsync(key, cancellationToken) ?? throw Missing();
        var existing = new HashSet<string>(StringComparer.Ordinal);
        // Deliberately local: restarting grants a fresh retry allowance without repeating valid work.
        var invalidResponses = new Dictionary<string, int>(StringComparer.Ordinal);
        var maximumRetries = _context.Checkpoint.Configuration?.Processing.MaxInvalidResponseRetries ?? 5;
        foreach (var id in saved.RequestIds)
        {
            if (saved.RetryIds?.Contains(id) == true) continue;
            var cached = await _context.Store.ReadAsync<SavedAiResult>(ResultName(key, id), cancellationToken);
            if (cached is null) continue;
            await _spending.RecordAsync(cached.Line, cancellationToken, cached.AttemptScope);
            if (!IsValid(cached.Line)) { await RejectAsync(id); continue; }
            existing.Add(id);
            yield return cached.Line;
        }
        while (!saved.Complete)
        {
            if (saved.RetryIds is { Length: > 0 })
            {
                saved = saved with { RetryIds = saved.RetryIds.Where(id => !existing.Contains(id)).ToArray() };
                if (saved.RetryIds.Length == 0)
                {
                    saved = saved with { Complete = true, RetryIds = null, RetryNeedsCredits = false };
                    await SaveAsync(saved, cancellationToken);
                    break;
                }
                if (saved.RetryIds.Any(id => invalidResponses.GetValueOrDefault(id) > maximumRetries))
                    throw new PhotoAnalysisException($"AI kept returning invalid or incomplete responses after {maximumRetries} retries. Completed work is saved; resume to try again.");
                if (saved.RetryNeedsCredits) await AskCreditsAsync(cancellationToken);
                saved = await PrepareRetryAsync(saved, cancellationToken);
                saved = await EnsureSubmittedAsync(saved, cancellationToken);
                while (true)
                {
                    var status = await GetAsync("process-batch-" + key, cancellationToken);
                    if (status.Status == "completed") break;
                    await Task.Delay(_pollInterval, cancellationToken);
                }
                saved = await ReadAsync(key, cancellationToken) ?? throw Missing();
                if (saved.RetryIds is { Length: > 0 }) continue;
            }
            var attempt = saved.Attempts[^1];
            var failures = new HashSet<string>(StringComparer.Ordinal);
            var seenRemote = new HashSet<string>(StringComparer.Ordinal);
            var quota = false;
            foreach (var remoteFile in new[] { attempt.OutputFileId, attempt.ErrorFileId }.OfType<string>().Distinct())
            {
                await foreach (var line in ReadWithCreditsAsync(remoteFile, cancellationToken))
                {
                    (string Id, bool Quota, bool Success) result;
                    try { result = InspectResult(line); }
                    catch (PhotoAnalysisException) { continue; } // Missing IDs are retried below.
                    var id = result.Id;
                    if (!saved.RequestIds.Contains(id) || !seenRemote.Add(id)) continue;
                    if (existing.Contains(id)) continue;
                    await _spending.RecordAsync(line, cancellationToken, attempt.Payload);
                    if (result.Quota) { failures.Add(id); quota = true; continue; }
                    if (!result.Success || !IsValid(line))
                    { failures.Add(id); await RejectAsync(id); continue; }
                    await _context.Store.WriteAsync(ResultName(key, id), new SavedAiResult(line, attempt.Payload), cancellationToken);
                    existing.Add(id);
                    yield return line;
                }
            }
            foreach (var id in saved.RequestIds.Where(id => !existing.Contains(id) && !failures.Contains(id)))
            {
                failures.Add(id);
                await RejectAsync(id);
            }
            if (failures.Count > 0)
            {
                saved = saved with { RetryIds = failures.ToArray(), RetryNeedsCredits = quota };
                await SaveAsync(saved, cancellationToken);
                continue;
            }
            saved = saved with { Complete = true, RetryIds = null, RetryNeedsCredits = false };
            await SaveAsync(saved, cancellationToken);
        }

        bool IsValid(string line)
        {
            try { validate(line); return true; }
            catch (PhotoAnalysisException) { return false; }
        }

        async Task RejectAsync(string id)
        {
            invalidResponses[id] = invalidResponses.GetValueOrDefault(id) + 1;
            // Persist only which result needs replacement, never the in-memory retry count.
            saved = saved with { Complete = false, RetryIds = (saved.RetryIds ?? []).Append(id).Distinct().ToArray() };
            await SaveAsync(saved, cancellationToken);
            var resultPath = _context.Store.PathFor(ResultName(key, id));
            if (File.Exists(resultPath)) File.Delete(resultPath);
            if (File.Exists(resultPath + ".previous")) File.Delete(resultPath + ".previous");
        }
    }

    private async Task<SavedAiBatch> EnsureSubmittedAsync(SavedAiBatch saved, CancellationToken cancellationToken)
    {
        var attempt = saved.Attempts[^1];
        if (attempt.BatchId is not null) return saved;
        using (var reader = new StreamReader(_context.Store.PathFor(attempt.Payload)))
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                using var document = JsonDocument.Parse(line);
                await _spending.PrepareAsync(document.RootElement.GetProperty("custom_id").GetString()!, document.RootElement.GetProperty("body"), cancellationToken, attempt.Payload);
            }
        if (attempt.InputFileId is null)
        {
            await using var input = File.OpenRead(_context.Store.PathFor(attempt.Payload));
            var fileId = await WithCreditsAsync(async () => { input.Position = 0; return await _provider.UploadAsync(input, cancellationToken); }, cancellationToken);
            attempt = attempt with { InputFileId = fileId };
            saved = saved with { Attempts = [.. saved.Attempts[..^1], attempt] };
            await SaveAsync(saved, cancellationToken);
        }
        AiBatchJob? job = null;
        if (attempt.Creating)
        {
            job = await WithCreditsAsync(() => _provider.FindByInputFileAsync(attempt.InputFileId!, cancellationToken), cancellationToken);
            if (job is null)
                await _context.AskAsync(new ProcessPrompt(ProcessPromptKind.RecoverSubmission, "Recover interrupted AI submission",
                    "The app stopped before the provider's batch identifier was saved. No matching batch is listed yet. " +
                    "Pause to check again later, or continue to resubmit; resubmitting could incur an extra charge if the original request is still being registered.",
                    "Resubmit", "Pause and exit"), cancellationToken);
        }
        if (job is null)
        {
            attempt = attempt with { Creating = true };
            saved = saved with { Attempts = [.. saved.Attempts[..^1], attempt] };
            await SaveAsync(saved, cancellationToken);
            while (true)
            {
                try { job = await _provider.CreateAsync(attempt.InputFileId!, cancellationToken); break; }
                catch (AiCreditsException)
                {
                    // A definitive credit rejection did not create a job; it is safe to retry after user action.
                    attempt = attempt with { Creating = false };
                    saved = saved with { Attempts = [.. saved.Attempts[..^1], attempt] };
                    await SaveAsync(saved, cancellationToken);
                    await AskCreditsAsync(cancellationToken);
                    attempt = attempt with { Creating = true };
                    saved = saved with { Attempts = [.. saved.Attempts[..^1], attempt] };
                    await SaveAsync(saved, cancellationToken);
                }
            }
        }
        saved = saved with { Attempts = [.. saved.Attempts[..^1], attempt with { BatchId = job.Id, Creating = false, Status = job.Status }] };
        await SaveAsync(saved, cancellationToken);
        return saved;
    }

    private async Task<SavedAiBatch> PrepareRetryAsync(SavedAiBatch saved, CancellationToken cancellationToken)
    {
        var ids = saved.RetryIds!.ToHashSet(StringComparer.Ordinal);
        var name = $"ai/payloads/{saved.Key}-retry-{saved.Attempts.Length}.jsonl";
        using var reader = new StreamReader(_context.Store.PathFor(saved.Payload));
        await using (var output = new StreamWriter(_context.Store.PathFor(name), false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                using var document = JsonDocument.Parse(line);
                if (ids.Contains(document.RootElement.GetProperty("custom_id").GetString()!)) await output.WriteLineAsync(line.AsMemory(), cancellationToken);
            }
            await output.FlushAsync(cancellationToken);
            ((FileStream)output.BaseStream).Flush(true);
        }
        saved = saved with { Attempts = [.. saved.Attempts, new SavedAiAttempt(name)], RetryIds = null, RetryNeedsCredits = false };
        await SaveAsync(saved, cancellationToken);
        return saved;
    }

    private async Task<T> WithCreditsAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        while (true) { try { return await action(); } catch (AiCreditsException) { await AskCreditsAsync(cancellationToken); } }
    }

    private async IAsyncEnumerable<string> ReadWithCreditsAsync(string fileId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var delivered = 0;
        while (true)
        {
            var skip = delivered;
            var creditError = false;
            await using (var reader = _provider.ReadOutputLinesAsync(fileId, cancellationToken).GetAsyncEnumerator(cancellationToken))
            {
                while (true)
                {
                    bool hasNext;
                    try { hasNext = await reader.MoveNextAsync(); }
                    catch (AiCreditsException) { creditError = true; break; }
                    if (!hasNext) break;
                    if (skip > 0) { skip--; continue; }
                    delivered++;
                    yield return reader.Current;
                }
            }
            if (!creditError) yield break;
            await AskCreditsAsync(cancellationToken);
        }
    }

    private Task AskCreditsAsync(CancellationToken cancellationToken) => _context.AskAsync(new ProcessPrompt(ProcessPromptKind.Credits,
        "AI credits or spending limit reached", "The provider cannot continue with the current credits or account limits. " +
        "Add credits or update the provider limit, then choose Continue. You can also pause and exit with saved progress, or cancel creation. Completed results and pending jobs are saved.",
        "Continue after payment", "Pause and exit"), cancellationToken);

    public async Task CleanupRemoteAsync(bool cancel, CancellationToken cancellationToken)
    {
        var directory = _context.Store.PathFor("ai/batches");
        if (!Directory.Exists(directory)) return;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var saved = await _context.Store.ReadAsync<SavedAiBatch>("ai/batches/" + Path.GetFileName(path), cancellationToken);
            if (saved is null) continue;
            foreach (var attempt in saved.Attempts)
            {
                if (cancel && attempt.BatchId is { } batchId && attempt.Status is not ("completed" or "failed" or "expired" or "cancelled"))
                    try { await _provider.CancelAsync(batchId, cancellationToken); } catch (Exception) { }
                foreach (var id in new[] { attempt.InputFileId, attempt.OutputFileId, attempt.ErrorFileId }.OfType<string>().Distinct())
                    try { await _provider.DeleteFileAsync(id, cancellationToken); } catch (Exception) { }
            }
        }
    }

    // AiBatchRunner disposes on pause, errors and normal completion. These remote resources belong
    // to the durable process, so only the explicit process completion/Cancel path may remove them.
    public Task CancelAsync(string batchId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task DeleteFileAsync(string fileId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<int> CountInputTokensAsync(JsonElement body, CancellationToken cancellationToken) =>
        WithCreditsAsync(() => _provider.CountInputTokensAsync(body, cancellationToken), cancellationToken);
    public Task<AiBatchJob?> FindByInputFileAsync(string inputFileId, CancellationToken cancellationToken) =>
        WithCreditsAsync(() => _provider.FindByInputFileAsync(inputFileId, cancellationToken), cancellationToken);

    private Task<SavedAiBatch?> ReadAsync(string key, CancellationToken cancellationToken) => _context.Store.ReadAsync<SavedAiBatch>($"ai/batches/{key}.json", cancellationToken);
    private Task SaveAsync(SavedAiBatch saved, CancellationToken cancellationToken) => _context.Store.WriteAsync($"ai/batches/{saved.Key}.json", saved, cancellationToken);
    private static string ResultName(string key, string id) => $"ai/results/{key}/{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))}.json";
    private static string Key(string value, string prefix) => value.StartsWith(prefix, StringComparison.Ordinal) && value[prefix.Length..].Length == 64 && value[prefix.Length..].All(Uri.IsHexDigit)
        ? value[prefix.Length..] : throw Missing();
    private static PhotoAnalysisException Missing() => new("An AI process checkpoint is missing or invalid; saved project data was retained.");
    private static (string Id, bool Quota, bool Success) InspectResult(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var id = root.GetProperty("custom_id").GetString();
            if (string.IsNullOrEmpty(id)) throw new InvalidOperationException();
            return (id, ProviderErrors.IsQuota(root), IsSuccess(root));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { throw new PhotoAnalysisException("AI returned malformed output. Saved results and pending jobs were retained for resume."); }
    }
    private static bool IsSuccess(JsonElement root) => root.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object &&
        response.TryGetProperty("status_code", out var code) && code.GetInt32() == 200 && response.TryGetProperty("body", out var body) &&
        body.TryGetProperty("status", out var status) && status.GetString() == "completed";
}
