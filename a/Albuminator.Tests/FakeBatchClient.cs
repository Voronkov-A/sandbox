using System.Runtime.CompilerServices;
using System.Text.Json;
using Albuminator.Services.AI;

namespace Albuminator.Tests;

internal sealed class FakeBatchClient : IAiBatchClient
{
    public List<List<JsonElement>> Uploads { get; } = [];
    public List<string> Canceled { get; } = [];
    public List<string> Deleted { get; } = [];
    public List<string> Events { get; } = [];
    public string Mode { get; init; } = "success";
    public Action? OnPoll { get; init; }
    public Action? BeforeUpload { get; init; }
    public Func<JsonElement, string>? OutputText { get; init; }
    public Func<JsonElement, string>? RawResult { get; init; }
    public Func<string, Exception?>? CreateError { get; init; }
    public Action<string>? AfterCreate { get; init; }
    private readonly HashSet<string> _createdInputs = new(StringComparer.Ordinal);
    public int InputTokenCount { get; init; } = 100;
    public Func<JsonElement, int>? CountTokens { get; init; }
    public int TokenCountCalls { get; private set; }
    public int? ReportedInputTokens { get; init; }
    public int? ReportedOutputTokens { get; init; }

    public Task<int> CountInputTokensAsync(JsonElement body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TokenCountCalls++;
        return Task.FromResult(CountTokens?.Invoke(body) ?? InputTokenCount);
    }

    public async Task<string> UploadAsync(Stream jsonLines, CancellationToken cancellationToken)
    {
        BeforeUpload?.Invoke();
        var lines = new List<JsonElement>();
        using var reader = new StreamReader(jsonLines, leaveOpen: true);
        while (await reader.ReadLineAsync(cancellationToken) is { } line) lines.Add(JsonSerializer.Deserialize<JsonElement>(line));
        Uploads.Add(lines);
        Events.Add("upload");
        return $"input-{Uploads.Count - 1}";
    }

    public Task<AiBatchJob> CreateAsync(string inputFileId, CancellationToken cancellationToken)
    {
        if (CreateError?.Invoke(inputFileId) is { } error) throw error;
        Events.Add("create");
        _createdInputs.Add(inputFileId);
        AfterCreate?.Invoke(inputFileId);
        return Task.FromResult(new AiBatchJob(inputFileId.Replace("input-", "batch-"), "validating"));
    }

    public Task<AiBatchJob?> FindByInputFileAsync(string inputFileId, CancellationToken cancellationToken) =>
        Task.FromResult<AiBatchJob?>(_createdInputs.Contains(inputFileId) ? new AiBatchJob(inputFileId.Replace("input-", "batch-"), "in_progress") : null);

    public Task<AiBatchJob> GetAsync(string batchId, CancellationToken cancellationToken)
    {
        Events.Add("poll");
        OnPoll?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        var index = int.Parse(batchId.AsSpan(6));
        var status = Mode switch { "failed" => "failed", "expired" => "expired", "waiting" => "in_progress", _ => "completed" };
        return Task.FromResult(new AiBatchJob(batchId, status, $"output-{index}",
            Mode == "failed" ? $"error-{index}" : null, Uploads[index].Count, Mode == "partial-failure" ? 1 : 0));
    }

    public async IAsyncEnumerable<string> ReadOutputLinesAsync(string fileId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var index = int.Parse(fileId.AsSpan(7));
        var lines = Uploads[index].AsEnumerable().Reverse().ToList();
        if (Mode == "missing") lines.RemoveAt(0);
        if (Mode == "duplicate") lines.Add(lines[0]);
        foreach (var request in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return RawResult?.Invoke(request) ?? Result(Mode == "unknown" ? "picture-999999" : request.GetProperty("custom_id").GetString()!, Mode,
                OutputText?.Invoke(request), ReportedInputTokens, ReportedOutputTokens);
            await Task.Yield();
        }
    }

    public static string Result(string id, string mode = "success", string? outputText = null,
        int? inputTokens = null, int? outputTokens = null) => JsonSerializer.Serialize(new
    {
        custom_id = id, error = (object?)null,
        response = new
        {
            status_code = mode == "http-error" ? 429 : 200,
            body = new
            {
                status = mode == "incomplete" ? "incomplete" : "completed",
                usage = inputTokens.HasValue && outputTokens.HasValue ? new { input_tokens = inputTokens.Value, output_tokens = outputTokens.Value } : null,
                output = new[]
                {
                    new { type = "message", content = new[]
                    {
                        new { type = mode == "refusal" ? "refusal" : "output_text", text = mode == "malformed" ? "private malformed data" : outputText ??
                            JsonSerializer.Serialize(new
                            {
                                title = mode switch
                                {
                                    "null-title" => null,
                                    "empty-title" => "  ",
                                    "long-title" => new string('a', 201),
                                    "multiline-title" => "First line\nSecond line",
                                    _ => "Mock title " + id
                                },
                                description = "Mock description " + id, interestingDetails = "",
                                photographyAnalysis = "Mock exposure and composition report.", relativeRotation = mode switch { "rotation" => 45, "rotated" => 90, _ => 0 },
                                dimensions = Albuminator.Models.PhotoDimensions.Empty
                            }) }
                    } }
                }
            }
        }
    });

    public Task CancelAsync(string batchId, CancellationToken cancellationToken) { Canceled.Add(batchId); return Task.CompletedTask; }
    public Task DeleteFileAsync(string fileId, CancellationToken cancellationToken) { Deleted.Add(fileId); return Task.CompletedTask; }
}
