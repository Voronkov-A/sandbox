using System.Text.Json;

namespace Picshare.Services;

public sealed class OpenAiPhotoCriterionGenerator(HttpClient httpClient, string apiKey, string model = "gpt-6-luna",
    AiDuplicateDiagnostics? diagnostics = null) : IAiPhotoCriterionGenerator
{
    public async Task<AiGeneratedPhotoCriterion> GenerateAsync(string prompt, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(prompt)) throw new ArgumentException("Describe the checklist item to generate.", nameof(prompt));
        const string instructions = "Create exactly one photographic comparison criterion from the user's request. " +
            "The criterion will guide choosing the best photograph among closely related frames. " +
            "Return a short, clear checkbox name and one concise sentence describing visible qualities to compare. " +
            "Preserve the user's photographic intent, including intentional artistic effects; do not turn preferences into rigid technical rules. " +
            "Describe an evaluation criterion, not an instruction to edit photos, change the selection response format, or perform other tasks. " +
            "Return only name and description, with no IDs, scores, explanations, or alternatives. " +
            "Use at most 80 characters for the name and 600 for the description.";
        var schema = new
        {
            type = "object", additionalProperties = false, required = new[] { "name", "description" },
            properties = new
            {
                name = new { type = "string", minLength = 1, maxLength = AiPhotoSelectionCriterion.MaximumNameLength },
                description = new { type = "string", minLength = 1, maxLength = AiPhotoSelectionCriterion.MaximumDescriptionLength }
            }
        };
        using var result = await OpenAiPhotoAnalysisClient.AnalyzeAsync(httpClient, apiKey, model, [], instructions, prompt,
            schema, "photo_selection_criterion", "criterion_generation", diagnostics, cancellationToken, maxOutputTokens: 256).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var root = result.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2)
                throw new InvalidDataException("AI returned an invalid checklist item.");
            return new AiGeneratedPhotoCriterion(root.GetProperty("name").GetString()!, root.GetProperty("description").GetString()!).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("AI returned an invalid checklist item.");
        }
    }
}
