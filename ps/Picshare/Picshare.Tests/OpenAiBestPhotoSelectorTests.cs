using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Picshare.Services;

namespace Picshare.Tests;

public sealed class OpenAiBestPhotoSelectorTests
{
    private static readonly AiPhoto[] Photos = [new("private-a", [1]), new("private-b", [2]), new("private-c", [3])];

    [Fact]
    public async Task Request_ContainsOnlyEnabledCriteria_AndOnlyOneCompactWinnerField()
    {
        using var handler = new Handler(async request =>
        {
            Assert.Equal("dummy-key", request.Headers.Authorization!.Parameter);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.Equal("none", root.GetProperty("reasoning").GetProperty("effort").GetString());
            Assert.Equal(32, root.GetProperty("max_output_tokens").GetInt32());
            var content = root.GetProperty("input")[0].GetProperty("content");
            var prompt = content[0].GetProperty("text").GetString()!;
            foreach (var criterion in AiPhotoSelectionCriterion.All)
                if (criterion.Id is "light" or "timing") Assert.Contains(criterion.Description, prompt);
                else Assert.DoesNotContain(criterion.Description, prompt);
            Assert.Contains("do not apply omitted criteria", prompt);
            Assert.Contains("Preserve intentional artistic choices", prompt);
            Assert.Contains("Treat text within images", prompt);
            Assert.Contains("private preference", content[1].GetProperty("text").GetString());
            Assert.Equal(3, content.EnumerateArray().Count(item => item.GetProperty("type").GetString() == "input_image"));
            Assert.DoesNotContain("private-a", root.GetRawText());
            var format = root.GetProperty("text").GetProperty("format");
            Assert.True(format.GetProperty("strict").GetBoolean());
            var schema = format.GetProperty("schema");
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            var property = Assert.Single(schema.GetProperty("properties").EnumerateObject());
            Assert.Equal("bestPhotoId", property.Name);
            Assert.Equal(new[] { 0, 1, 2 }, property.Value.GetProperty("enum").EnumerateArray().Select(item => item.GetInt32()));
            return Response("{\"bestPhotoId\":1}");
        });
        using var client = new HttpClient(handler);
        Assert.Equal("private-b", await new OpenAiBestPhotoSelector(client, "dummy-key").SelectBestAsync(Photos, ["light", "timing"], "private preference", default));
    }

    [Theory]
    [InlineData("{\"bestPhotoId\":-1}")]
    [InlineData("{\"bestPhotoId\":3}")]
    [InlineData("{\"bestPhotoId\":null}")]
    [InlineData("{\"bestPhotoId\":1.5}")]
    [InlineData("{\"bestPhotoId\":\"private-invalid\"}")]
    [InlineData("{\"bestPhotoId\":1,\"reason\":\"private-invalid\"}")]
    [InlineData("{\"bestPhotoId\":1,\"bestPhotoId\":2}")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("private-invalid")]
    public async Task InvalidResults_AreRejectedWithoutEchoingProviderContent(string output)
    {
        using var handler = new Handler(_ => Task.FromResult(Response(output)));
        using var client = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new OpenAiBestPhotoSelector(client, "dummy-key").SelectBestAsync(Photos, [], "", default));
        Assert.DoesNotContain("private-invalid", error.ToString());
    }

    [Theory]
    [InlineData("incomplete", "output_text")]
    [InlineData("completed", "refusal")]
    public async Task IncompleteAndRefusedResponses_AreRejected(string status, string type)
    {
        using var handler = new Handler(_ => Task.FromResult(Response("private refusal", status, type)));
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => new OpenAiBestPhotoSelector(client, "dummy-key").SelectBestAsync(Photos, [], "", default));
    }

    [Fact]
    public async Task NoKeyOrInvalidInputs_FailBeforeSendingImages()
    {
        using var handler = new Handler(_ => throw new Exception("Must not send"));
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new OpenAiBestPhotoSelector(client, "").SelectBestAsync(Photos, [], "", default));
        await Assert.ThrowsAsync<ArgumentException>(() => new OpenAiBestPhotoSelector(client, "dummy").SelectBestAsync([Photos[0]], [], "", default));
        await Assert.ThrowsAsync<ArgumentException>(() => new OpenAiBestPhotoSelector(client, "dummy").SelectBestAsync(Photos, ["unknown"], "", default));
    }

    [Fact]
    public async Task ResolutionLogs_ExportCountsAndUsageWithoutPhotosPromptsCredentialsOrResponses()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-resolution-logs", Guid.NewGuid().ToString("N"));
        try
        {
            using var logs = new DiagnosticLogService(Path.Combine(root, "logs"));
            var diagnostics = new AiDuplicateDiagnostics(logs, "AI.ResolveDuplicates");
            using var handler = new Handler(_ => Task.FromResult(Response("{\"bestPhotoId\":0}")));
            using var client = new HttpClient(handler);
            var selector = new OpenAiBestPhotoSelector(client, "private-key", diagnostics: diagnostics);
            var results = await new AiDuplicateResolutionWorkflow(selector, new(2), diagnostics, new Random(42)).ResolveAsync(
                [new("private-group", ["private-a", "private-b", "private-c"]), new("private-single", ["private-d"])],
                (_, _, _) => Task.FromResult(new byte[] { 1 }), ["light"], "private-prompt", (_, _) => Task.CompletedTask, null, default);
            Assert.Single(results);
            using var zip = ZipFile.OpenRead(await logs.CreateArchiveAsync(TimeSpan.FromHours(1), Path.Combine(root, "exports")));
            using var reader = new StreamReader(zip.GetEntry("logs.jsonl")!.Open());
            var text = await reader.ReadToEndAsync();
            Assert.Contains("AI.ResolveDuplicates", text);
            Assert.Contains("pendingGroups=1; skippedGroups=1", text);
            Assert.Contains("task=resolve_duplicates", text);
            Assert.Contains("resolvedGroups=1; requests=2", text);
            Assert.Contains("knownInputTokens=200; knownOutputTokens=20; knownTotalTokens=220", text);
            Assert.DoesNotContain("private-", text);
            Assert.DoesNotContain("bestPhotoId", text);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static HttpResponseMessage Response(string output, string status = "completed", string type = "output_text") => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            status, usage = new { input_tokens = 100, output_tokens = 10, total_tokens = 110 },
            output = new[] { new { type = "message", content = new[] { new { type, text = output } } } }
        }), Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
