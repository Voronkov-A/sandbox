using System.Text.Json;
using Albuminator.Configuration;

namespace Albuminator.Services.AI;

internal static class PhotoComparisonRequest
{
    public static AiBatchRequest Create(string id, string model, IReadOnlyList<BestPictureInput> pictures, BestPictureSelectionSettings settings,
        string name, string instructions, JsonElement schema, CancellationToken token)
    {
        if (pictures.Count < 2 || pictures.Count > settings.BatchSize || pictures.Select(item => item.Picture.Id).Distinct().Count() != pictures.Count)
            throw new InvalidOperationException("Invalid image comparison.");
        var content = new List<object> { new { type = "input_text", text = JsonSerializer.Serialize(new { candidateIds = pictures.Select(item => item.Picture.Id).ToArray() }) } };
        foreach (var item in pictures)
        {
            token.ThrowIfCancellationRequested();
            var picture = item.Picture;
            content.Add(new { type = "input_text", text = JsonSerializer.Serialize(new {
                id = picture.Id, description = picture.Description, interestingDetails = picture.InterestingDetails, photographyAnalysis = picture.PhotographyAnalysis,
                originalRotation = picture.OriginalRotation, originalMirrored = picture.OriginalMirrored, relativeRotation = picture.RelativeRotation }) });
            var photo = AiPhotoImageEncoder.Encode(item.Path, settings.ImageMaxDimension, token, picture.RelativeRotation);
            content.Add(new { type = "input_image", image_url = "data:image/jpeg;base64," + Convert.ToBase64String(photo.JpegBytes), detail = "auto" });
        }
        var json = JsonSerializer.SerializeToUtf8Bytes(new { custom_id = id, method = "POST", url = "/v1/responses", body = new {
            model, store = false, reasoning = new { effort = "none" }, max_output_tokens = settings.MaxOutputTokens, instructions,
            input = new[] { new { role = "user", content } }, text = new { format = new { type = "json_schema", name, strict = true, schema } } } });
        if (json.Length > settings.MaxRequestBytes) throw new PhotoAnalysisException("An image comparison exceeds its configured byte limit. Reduce comparison size or image resolution.");
        return new AiBatchRequest(id, json);
    }
}
