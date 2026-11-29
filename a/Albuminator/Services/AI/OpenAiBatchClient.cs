using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using OpenAI;
using OpenAI.Batch;
using OpenAI.Files;
using Albuminator.Services.Processes;

namespace Albuminator.Services.AI;

// The official SDK's Batch surface is currently marked experimental. Keep that API isolated here.
#pragma warning disable OPENAI001
public sealed class OpenAiBatchClient : IAiBatchClient
{
    private readonly BatchClient _batches;
    private readonly OpenAIFileClient _files;
    private readonly OpenAIClient _client;

    public OpenAiBatchClient(string apiKey, OpenAIClientOptions? options = null)
    {
        var client = new OpenAIClient(new ApiKeyCredential(apiKey), options ?? new OpenAIClientOptions { RetryPolicy = new ClientRetryPolicy(0) });
        _client = client;
        _batches = client.GetBatchClient();
        _files = client.GetOpenAIFileClient();
    }

    public async Task<int> CountInputTokensAsync(JsonElement body, CancellationToken cancellationToken)
    {
        using var message = _client.Pipeline.CreateMessage();
        message.Apply(new RequestOptions { CancellationToken = cancellationToken });
        message.Request.Method = "POST";
        message.Request.Uri = new Uri(_client.Endpoint.ToString().TrimEnd('/') + "/responses/input_tokens");
        message.Request.Headers.Set("Content-Type", "application/json");
        var countBody = body.EnumerateObject().Where(property => property.Name is "model" or "instructions" or "input" or "text" or "reasoning")
            .ToDictionary(property => property.Name, property => property.Value);
        message.Request.Content = BinaryContent.Create(BinaryData.FromObjectAsJson(countBody));
        await _client.Pipeline.SendAsync(message);
        var response = message.Response ?? throw new PhotoAnalysisException("OpenAI returned no token-count response.");
        if (response.Status is < 200 or >= 300)
        {
            if (IsQuota(response)) throw new AiCreditsException();
            throw new PhotoAnalysisException($"OpenAI token counting failed (HTTP {response.Status}). No generation request was submitted.");
        }
        try
        {
            using var result = JsonDocument.Parse(response.Content.ToMemory());
            var count = result.RootElement.GetProperty("input_tokens").GetInt32();
            if (count < 1) throw new InvalidOperationException();
            return count;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { throw new PhotoAnalysisException("OpenAI returned invalid token counts. No generation request was submitted."); }
    }

    public async Task<string> UploadAsync(Stream jsonLines, CancellationToken cancellationToken)
    {
        try { return (await _files.UploadFileAsync(jsonLines, "pictures.jsonl", FileUploadPurpose.Batch, cancellationToken)).Value.Id; }
        catch (ClientResultException ex) { throw Failure(ex); }
    }

    public async Task<AiBatchJob> CreateAsync(string inputFileId, CancellationToken cancellationToken)
    {
        try
        {
            using var content = BinaryContent.Create(BinaryData.FromObjectAsJson(new
            { input_file_id = inputFileId, endpoint = "/v1/responses", completion_window = "24h" }));
            var operation = await _batches.CreateBatchAsync(content, waitUntilCompleted: false,
                new RequestOptions { CancellationToken = cancellationToken });
            return new AiBatchJob(operation.BatchId, "validating");
        }
        catch (ClientResultException ex) { throw Failure(ex); }
    }

    public async Task<AiBatchJob> GetAsync(string batchId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _batches.GetBatchAsync(batchId, new RequestOptions { CancellationToken = cancellationToken });
            using var response = result.GetRawResponse();
            using var document = JsonDocument.Parse(response.Content.ToMemory());
            var root = document.RootElement;
            var id = root.GetProperty("id").GetString();
            var status = root.GetProperty("status").GetString();
            if (id != batchId || status is not ("validating" or "in_progress" or "finalizing" or "completed" or "failed" or "expired" or "cancelling" or "cancelled"))
                throw new PhotoAnalysisException("OpenAI returned an invalid batch status.");
            var counts = root.TryGetProperty("request_counts", out var value) ? value : default;
            return new AiBatchJob(id, status,
                OptionalString(root, "output_file_id"), OptionalString(root, "error_file_id"),
                ReadCount(counts, "completed"), ReadCount(counts, "failed"), ReadErrorCodes(root));
        }
        catch (ClientResultException ex) { throw Failure(ex); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { throw new PhotoAnalysisException("OpenAI returned an invalid batch status."); }
    }

    public async Task<AiBatchJob?> FindByInputFileAsync(string inputFileId, CancellationToken cancellationToken)
    {
        string? after = null;
        do
        {
            using var message = _client.Pipeline.CreateMessage();
            message.Apply(new RequestOptions { CancellationToken = cancellationToken });
            message.Request.Method = "GET";
            message.Request.Uri = new Uri(_client.Endpoint.ToString().TrimEnd('/') + "/batches?limit=100" +
                (after is null ? "" : "&after=" + Uri.EscapeDataString(after)));
            await _client.Pipeline.SendAsync(message);
            var response = message.Response ?? throw new PhotoAnalysisException("OpenAI returned no batch-list response.");
            if (response.Status is < 200 or >= 300)
            {
                if (IsQuota(response)) throw new AiCreditsException();
                throw new PhotoAnalysisException($"OpenAI batch recovery failed (HTTP {response.Status}).");
            }
            try
            {
                using var document = JsonDocument.Parse(response.Content.ToMemory());
                var root = document.RootElement;
                foreach (var batch in root.GetProperty("data").EnumerateArray())
                    if (batch.GetProperty("input_file_id").GetString() == inputFileId)
                        return new AiBatchJob(batch.GetProperty("id").GetString()!, batch.GetProperty("status").GetString()!);
                after = root.GetProperty("has_more").GetBoolean() ? root.GetProperty("last_id").GetString() : null;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw new PhotoAnalysisException("OpenAI returned invalid batch recovery data."); }
        } while (after is not null);
        return null;
    }

    public async IAsyncEnumerable<string> ReadOutputLinesAsync(string fileId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ClientResult result;
        try
        {
            // Use the protocol overload: the convenience DownloadFileAsync buffers the whole file.
            result = await _files.DownloadFileAsync(fileId, new RequestOptions
            { CancellationToken = cancellationToken, BufferResponse = false });
        }
        catch (ClientResultException ex) { throw Failure(ex); }
        using var response = result.GetRawResponse();
        using var reader = new StreamReader(response.ContentStream!, Encoding.UTF8);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(line)) yield return line;
        }
    }

    public async Task CancelAsync(string batchId, CancellationToken cancellationToken)
    {
        try
        {
            var operation = await CreateBatchOperation.RehydrateAsync(_batches, batchId, cancellationToken);
            var result = await operation.CancelAsync(new RequestOptions { CancellationToken = cancellationToken });
            result.GetRawResponse().Dispose();
        }
        catch (ClientResultException ex) { throw Failure(ex); }
    }

    public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken)
    {
        try { await _files.DeleteFileAsync(fileId, cancellationToken); }
        catch (ClientResultException ex) { throw Failure(ex); }
    }

    private static string? OptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int ReadCount(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) && count >= 0 ? count : 0;

    private static string[] ReadErrorCodes(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Object ||
            !errors.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return [];
        return data.EnumerateArray().Where(value => value.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
            .Select(value => value.GetProperty("code").GetString()!).ToArray();
    }

    private static bool IsQuota(PipelineResponse response)
    {
        try { using var document = JsonDocument.Parse(response.Content.ToMemory()); return ProviderErrors.IsQuota(document.RootElement); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return false; }
    }

    private static PhotoAnalysisException Failure(ClientResultException ex) =>
        ex.GetRawResponse() is { } response && IsQuota(response) ? new AiCreditsException() :
        new PhotoAnalysisException($"OpenAI communication failed (HTTP {ex.Status}). Check your connection and settings, then resume saved progress.");
}
#pragma warning restore OPENAI001
