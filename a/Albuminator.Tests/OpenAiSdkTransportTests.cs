using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Albuminator.Services;
using Albuminator.Services.AI;
using OpenAI;

namespace Albuminator.Tests;

public sealed class OpenAiSdkTransportTests
{
    [Fact]
    public async Task OfficialSdkUsesBatchUploadsPollingCancellationAndUnbufferedOutputThroughAFakeTransport()
    {
        using var handler = new MockHandler();
        using var http = new HttpClient(handler);
        using var transport = new HttpClientPipelineTransport(http);
        var client = new OpenAiBatchClient("mock-sdk-key", new OpenAIClientOptions
        {
            Endpoint = new Uri("https://openai.invalid/v1"), Transport = transport,
            RetryPolicy = new ClientRetryPolicy(0)
        });
        using var input = new MemoryStream("{\"model\":\"mock-model\"}\n"u8.ToArray());
        using var countBody = JsonDocument.Parse("""
            {"model":"mock-model","instructions":"Mock instructions","input":[{"role":"user","content":[
              {"type":"input_image","image_url":"data:image/jpeg;base64,AA==","detail":"auto"}]}],
             "store":false,"max_output_tokens":1536,"text":{"format":{"type":"text"}},"reasoning":{"effort":"none"}}
            """);
        Assert.Equal(321, await client.CountInputTokensAsync(countBody.RootElement, default));
        var fileId = await client.UploadAsync(input, default);
        Assert.Equal("file-input", fileId);
        var batch = await client.CreateAsync(fileId, default);
        Assert.Equal("batch-test", batch.Id);
        Assert.Equal("batch-test", (await client.FindByInputFileAsync(fileId, default))!.Id);
        var status = await client.GetAsync(batch.Id, default);
        Assert.Equal("in_progress", status.Status);
        Assert.Equal(1, status.Completed);

        await using (var lines = client.ReadOutputLinesAsync("file-output", default).GetAsyncEnumerator())
        {
            // If the SDK buffers the file before yielding, the gated tail below makes this fail.
            Assert.True(await lines.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal("first result", lines.Current);
            handler.Output.AllowTail = true;
            Assert.True(await lines.MoveNextAsync());
            Assert.Equal("second result", lines.Current);
            Assert.False(await lines.MoveNextAsync());
        }
        Assert.True(handler.Output.WasDisposed);
        await client.CancelAsync(batch.Id, default);
        await client.DeleteFileAsync(fileId, default);
        Assert.Contains("cancel", handler.Events);
        Assert.Contains("delete", handler.Events);
    }

    [Fact]
    public async Task BillingErrorsAreClassifiedWithoutExposingPrivateProviderText()
    {
        using var handler = new MockHandler { CreditsExhausted = true };
        using var http = new HttpClient(handler);
        using var transport = new HttpClientPipelineTransport(http);
        var client = new OpenAiBatchClient("mock-sdk-key", new OpenAIClientOptions
        { Endpoint = new Uri("https://openai.invalid/v1"), Transport = transport, RetryPolicy = new ClientRetryPolicy(0) });
        using var input = new MemoryStream("mock"u8.ToArray());
        var error = await Assert.ThrowsAsync<Albuminator.Services.Processes.AiCreditsException>(() => client.UploadAsync(input, default));
        Assert.DoesNotContain("mock-sdk-key", error.ToString());
        Assert.DoesNotContain("private provider body", error.ToString());
    }

    [Fact]
    public async Task TokenCountingFailureDoesNotExposeProviderBodyOrCredentials()
    {
        using var handler = new MockHandler { Fail = true };
        using var http = new HttpClient(handler);
        using var transport = new HttpClientPipelineTransport(http);
        var client = new OpenAiBatchClient("mock-sdk-key", new OpenAIClientOptions
        { Endpoint = new Uri("https://openai.invalid/v1"), Transport = transport, RetryPolicy = new ClientRetryPolicy(0) });
        using var body = JsonDocument.Parse("{\"model\":\"mock-model\",\"input\":\"mock\"}");
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() => client.CountInputTokensAsync(body.RootElement, default));
        Assert.DoesNotContain("mock-sdk-key", error.ToString());
        Assert.DoesNotContain("private provider body", error.ToString());
    }

    [Fact]
    public async Task ProviderErrorBodyAndCredentialsNeverAppearInThePublicException()
    {
        using var handler = new MockHandler { Fail = true };
        using var http = new HttpClient(handler);
        using var transport = new HttpClientPipelineTransport(http);
        var client = new OpenAiBatchClient("mock-sdk-key", new OpenAIClientOptions
        { Endpoint = new Uri("https://openai.invalid/v1"), Transport = transport, RetryPolicy = new ClientRetryPolicy(0) });
        using var source = new MemoryStream("mock"u8.ToArray());
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() => client.UploadAsync(source, default));
        Assert.Contains("HTTP 401", error.Message);
        Assert.DoesNotContain("mock-sdk-key", error.ToString());
        Assert.DoesNotContain("private provider body", error.ToString());
    }

    private sealed class MockHandler : HttpMessageHandler
    {
        public bool Fail { get; init; }
        public bool CreditsExhausted { get; init; }
        public List<string> Events { get; } = [];
        public GatedOutputStream Output { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("openai.invalid", request.RequestUri!.Host);
            Assert.Equal("mock-sdk-key", request.Headers.Authorization?.Parameter);
            var path = request.RequestUri.AbsolutePath;
            if (CreditsExhausted) return Json(HttpStatusCode.TooManyRequests, """{"error":{"code":"insufficient_quota","type":"insufficient_quota","message":"mock-sdk-key private provider body"}}""");
            if (Fail) return Json(HttpStatusCode.Unauthorized, """{"error":{"message":"mock-sdk-key private provider body","type":"invalid_request_error"}}""");
            if (request.Method == HttpMethod.Post && path == "/v1/responses/input_tokens")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal("mock-model", body.RootElement.GetProperty("model").GetString());
                Assert.Equal("input_image", body.RootElement.GetProperty("input")[0].GetProperty("content")[0].GetProperty("type").GetString());
                Assert.True(body.RootElement.TryGetProperty("instructions", out _));
                Assert.True(body.RootElement.TryGetProperty("text", out _));
                Assert.True(body.RootElement.TryGetProperty("reasoning", out _));
                Assert.False(body.RootElement.TryGetProperty("store", out _));
                Assert.False(body.RootElement.TryGetProperty("max_output_tokens", out _));
                return Json(HttpStatusCode.OK, """{"object":"response.input_tokens","input_tokens":321}""");
            }
            if (request.Method == HttpMethod.Post && path == "/v1/files")
            {
                var content = await request.Content!.ReadAsStringAsync(cancellationToken);
                Assert.Contains("batch", content);
                Assert.Contains("mock-model", content);
                return Json(HttpStatusCode.OK, """{"id":"file-input","object":"file","bytes":20,"created_at":123,"filename":"pictures.jsonl","purpose":"batch"}""");
            }
            if (request.Method == HttpMethod.Post && path == "/v1/batches")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal("24h", body.RootElement.GetProperty("completion_window").GetString());
                Assert.Equal("/v1/responses", body.RootElement.GetProperty("endpoint").GetString());
                Assert.Equal("file-input", body.RootElement.GetProperty("input_file_id").GetString());
                return Json(HttpStatusCode.OK, """{"id":"batch-test","object":"batch","status":"validating"}""");
            }
            if (request.Method == HttpMethod.Get && path == "/v1/batches")
                return Json(HttpStatusCode.OK, """{"data":[{"id":"batch-test","input_file_id":"file-input","status":"in_progress"}],"has_more":false}""");
            if (request.Method == HttpMethod.Get && path == "/v1/batches/batch-test")
                return Json(HttpStatusCode.OK, """{"id":"batch-test","object":"batch","status":"in_progress","errors":null,"output_file_id":null,"error_file_id":null,"request_counts":{"total":2,"completed":1,"failed":0}}""");
            if (request.Method == HttpMethod.Get && path == "/v1/files/file-output/content")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(Output) };
            if (request.Method == HttpMethod.Post && path == "/v1/batches/batch-test/cancel")
            {
                Events.Add("cancel");
                return Json(HttpStatusCode.OK, """{"id":"batch-test","object":"batch","status":"cancelling"}""");
            }
            if (request.Method == HttpMethod.Delete && path == "/v1/files/file-input")
            {
                Events.Add("delete");
                return Json(HttpStatusCode.OK, """{"id":"file-input","object":"file","deleted":true}""");
            }
            throw new InvalidOperationException($"Unexpected mocked SDK request: {request.Method} {path}");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class GatedOutputStream : Stream
    {
        private int _part;
        public bool AllowTail { get; set; }
        public bool WasDisposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_part > 1) return ValueTask.FromResult(0);
            if (_part == 1 && !AllowTail) throw new InvalidOperationException("Output was buffered instead of streamed.");
            var bytes = Encoding.UTF8.GetBytes(_part++ == 0 ? "first result\n" : "second result\n");
            bytes.CopyTo(buffer);
            return ValueTask.FromResult(bytes.Length);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).GetAwaiter().GetResult();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { WasDisposed = true; base.Dispose(disposing); }
    }
}
