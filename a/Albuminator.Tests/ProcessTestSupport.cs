using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Services.Processes;

namespace Albuminator.Tests;

internal sealed class RecordingInteraction(params ProcessDecision[] decisions) : IProcessInteraction
{
    private readonly Queue<ProcessDecision> _decisions = new(decisions);
    public List<ProcessPrompt> Prompts { get; } = [];
    public Task<ProcessDecision> AskAsync(ProcessPrompt prompt, CancellationToken cancellationToken)
    { Prompts.Add(prompt); return Task.FromResult(_decisions.TryDequeue(out var result) ? result : ProcessDecision.Continue); }
}

internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{ public void Report(T value) => report(value); }

internal static class ProcessTestSupport
{
    public static AppSettings Settings() => new()
    {
        OpenAi = OpenAiPhotoAnalyzerTests.Settings(256),
        AiSpending = new AiSpendingSettings { PricingModel = "mock-model", FirstWarningUsd = 100 },
        Processing = new ProcessSettings { MaxBatchRequests = 2, MaxBatchBytes = 1_000_000, PollIntervalSeconds = 0 }
    };

    public static async Task<AlbumProcessContext> ContextAsync(TestDirectory directory, IProcessInteraction? interaction = null,
        decimal baseline = 0)
    {
        var album = Path.Combine(directory.Path, "Project");
        Directory.CreateDirectory(Path.Combine(album, "process"));
        var id = Guid.NewGuid().ToString("N");
        await new CheckpointStore(Path.Combine(album, "process")).WriteAsync("operation.json",
            new OperationCheckpoint(1, "create-album", id, album, "analysis", "running", [], null, baseline, DateTime.UtcNow));
        await new CheckpointStore(album).WriteAsync("project.json",
            new AlbumProject(Guid.NewGuid().ToString("N"), id, "running", baseline, 0, 0, DateTime.UtcNow));
        return await AlbumProcessContext.OpenAsync(album,
            new ProcessExecution { Interaction = interaction ?? new RecordingInteraction() }, null, default);
    }

    public static string ResponseText(JsonElement request)
    {
        var format = request.GetProperty("body").GetProperty("text").GetProperty("format").GetProperty("name").GetString();
        var id = request.GetProperty("custom_id").GetString();
        return format switch
        {
            "photo_analysis" => JsonSerializer.Serialize(new
                { title = "Mock title " + id, description = "Mock scene " + id, interestingDetails = "", photographyAnalysis = "Mock quality.", relativeRotation = 0,
                    dimensions = Albuminator.Models.PhotoDimensions.Empty }),
            "duplicate_candidates" => "{\"groups\":[]}",
            "image_partition" or "member_validation" => VisualResponse(request),
            "best_picture_selection" => BestPictureResponse(request),
            "global_ranking" => RankingResponse(request),
            "category_normalization" => CategoryResponse(request),
            "dimension_extraction" => ExtractionResponse(request),
            _ => throw new InvalidOperationException("Unexpected mocked request schema.")
        };
    }

    private static string RankingResponse(JsonElement request)
    {
        using var input = Input(request);
        return JsonSerializer.Serialize(new { orderedIds = input.RootElement.GetProperty("candidateIds").EnumerateArray().Select(value => value.GetString()) });
    }
    private static string CategoryResponse(JsonElement request)
    {
        using var input = Input(request);
        var reconcile = input.RootElement.GetProperty("mode").GetString() == "reconcile";
        return JsonSerializer.Serialize(new { categories = input.RootElement.GetProperty("items").EnumerateArray()
            .GroupBy(item => item.GetProperty("label").GetString()!).Where(group => !reconcile || group.Count() > 1)
            .Select(group => new { label = group.Key, definition = "Mock category: " + group.Key, itemIds = group.Select(item => item.GetProperty("id").GetString()) }) });
    }
    private static string ExtractionResponse(JsonElement request)
    {
        using var input = Input(request);
        return JsonSerializer.Serialize(new { items = input.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => new { id = item.GetProperty("id").GetString(), dimensions = Albuminator.Models.PhotoDimensions.Empty }) });
    }
    private static JsonDocument Input(JsonElement request) => JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);

    private static string BestPictureResponse(JsonElement request)
    {
        using var input = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
        return JsonSerializer.Serialize(new { bestPictureId = input.RootElement.GetProperty("candidateIds")[0].GetString() });
    }

    private static string VisualResponse(JsonElement request)
    {
        using var document = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
        var root = document.RootElement;
        var ids = root.GetProperty("candidateIds").EnumerateArray().Select(value => value.GetString()!).ToArray();
        if (root.GetProperty("mode").GetString() == "validate")
        {
            return JsonSerializer.Serialize(new { matching = ids, rejected = Array.Empty<string>(), uncertain = Array.Empty<string>() });
        }
        return JsonSerializer.Serialize(new
        {
            groups = new[] { new { pictureIds = ids, representativePictureId = ids[0] } },
            singletons = Array.Empty<string>(), uncertain = Array.Empty<string>()
        });
    }
}
