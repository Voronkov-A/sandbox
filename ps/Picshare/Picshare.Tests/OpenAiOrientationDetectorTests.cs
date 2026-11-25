using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Picshare.Services;

namespace Picshare.Tests;

public sealed class OpenAiOrientationDetectorTests
{
    private static readonly AiPhoto[] Photos = [new("a", [1]), new("b", [2]), new("c", [3]), new("d", [4])];

    [Fact]
    public async Task SendsACompactOrientationSchema_WithAnExplicitClockwiseConvention()
    {
        using var handler = new Handler(async request =>
        {
            Assert.Equal("test-key", request.Headers.Authorization!.Parameter);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal("gpt-6-luna", root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.Equal("none", root.GetProperty("reasoning").GetProperty("effort").GetString());
            var content = root.GetProperty("input")[0].GetProperty("content");
            var prompt = content[0].GetProperty("text").GetString()!;
            Assert.Contains("already rotated CLOCKWISE from upright", prompt);
            Assert.Contains("NOT the corrective rotation", prompt);
            Assert.Contains(content.EnumerateArray(), item => item.GetProperty("type").GetString() == "input_text" && item.GetProperty("text").GetString()!.Contains("labels upright"));
            Assert.Equal(4, content.EnumerateArray().Count(item => item.GetProperty("type").GetString() == "input_image"));
            var format = root.GetProperty("text").GetProperty("format");
            Assert.True(format.GetProperty("strict").GetBoolean());
            var property = Assert.Single(format.GetProperty("schema").GetProperty("properties").EnumerateObject());
            Assert.Equal("orientations", property.Name);
            Assert.Equal(4, property.Value.GetProperty("minItems").GetInt32());
            Assert.Equal(4, property.Value.GetProperty("maxItems").GetInt32());
            Assert.Equal(new[] { 0, 90, 180, 270 }, property.Value.GetProperty("items").GetProperty("enum").EnumerateArray().Select(item => item.GetInt32()));
            return Response("{\"orientations\":[0,90,180,270]}");
        });
        using var client = new HttpClient(handler);
        var result = await new OpenAiOrientationDetector(client, "test-key").DetectOrientationsAsync(Photos, "Keep labels upright", default);
        Assert.Equal(Photos.Select(photo => photo.Id), result.Select(item => item.PhotoId));
        Assert.Equal(new[] { 0, 90, 180, 270 }, result.Select(item => item.ClockwiseDegrees));
    }

    [Theory]
    [InlineData("{\"orientations\":[0,90]}")]
    [InlineData("{\"orientations\":[0,90,180,270,0]}")]
    [InlineData("{\"orientations\":[0,90,180,45]}")]
    [InlineData("{\"orientations\":[0,90,180,-90]}")]
    [InlineData("{\"orientations\":[0,90,180,\"secret-angle\"]}")]
    [InlineData("{\"orientations\":null}")]
    [InlineData("secret-invalid-response")]
    public async Task InvalidResults_AreRejectedWithoutEchoingPrivateContent(string output)
    {
        using var handler = new Handler(_ => Task.FromResult(Response(output)));
        using var client = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new OpenAiOrientationDetector(client, "test-key").DetectOrientationsAsync(Photos, "", default));
        Assert.DoesNotContain("secret-", error.ToString());
    }

    [Theory]
    [InlineData("incomplete", "output_text")]
    [InlineData("completed", "refusal")]
    public async Task IncompleteAndRefusedResponses_AreRejected(string status, string type)
    {
        using var handler = new Handler(_ => Task.FromResult(Response("secret-refusal", status, type)));
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => new OpenAiOrientationDetector(client, "test-key").DetectOrientationsAsync(Photos, "", default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrientationUsage_IsIncludedInNormalDiagnosticExports(bool alreadyKnown)
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-orientation-log-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var logs = new DiagnosticLogService(Path.Combine(root, "logs"));
            var diagnostics = new AiDuplicateDiagnostics(logs, "AI.Rotation");
            using var handler = new Handler(_ => Task.FromResult(Response("{\"orientations\":[0,90,180,270]}")));
            using var client = new HttpClient(handler);
            var detector = new OpenAiOrientationDetector(client, "test-key", diagnostics: diagnostics);
            await new AiPhotoOrientationWorkflow(detector, new(), diagnostics).FindRotationsAsync(
                Photos.Select(photo => new AiRotationCandidate(photo.Id, 0, alreadyKnown)).ToList(),
                (_, _, _) => Task.FromResult(new byte[] { 1 }), "private-prompt", null, default);
            using var zip = ZipFile.OpenRead(await logs.CreateArchiveAsync(TimeSpan.FromHours(1), Path.Combine(root, "exports")));
            using var reader = new StreamReader(zip.GetEntry("logs.jsonl")!.Open());
            var text = await reader.ReadToEndAsync();
            Assert.Contains("AI.Rotation", text);
            Assert.Contains("task=orientation", text);
            Assert.Contains("knownInputTokens=100; knownOutputTokens=10; knownTotalTokens=110", text);
            Assert.Contains("Orientation finished; outcome=completed; completedImages=4; skippedKnownImages=0", text);
            Assert.Contains($"unknownImages={(alreadyKnown ? 0 : 4)}; skippedKnownImages=0", text);
            Assert.Contains("imagesToAnalyze=4", text);
            Assert.DoesNotContain("private-prompt", text);
            Assert.DoesNotContain("test-key", text);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static HttpResponseMessage Response(string output, string status = "completed", string type = "output_text") => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            status,
            usage = new { input_tokens = 100, output_tokens = 10, total_tokens = 110 },
            output = new[] { new { type = "message", content = new[] { new { type, text = output } } } }
        }), Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
