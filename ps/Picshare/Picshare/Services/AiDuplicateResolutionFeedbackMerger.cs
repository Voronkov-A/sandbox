using System.Text.Json;
using Picshare.Models;

namespace Picshare.Services;

public static class AiDuplicateResolutionFeedbackMerger
{
    public static ReviewerFeedbackDatabase MarkBest(ReviewerFeedbackDatabase current,
        AiDuplicateResolutionGroup expected, string bestPhotoId)
    {
        var group = current.DuplicateGroups.SingleOrDefault(group => group.Id == expected.GroupId);
        if (group is null || group.PhotoIds.Count < 2 || !string.IsNullOrWhiteSpace(group.BestPhotoId) ||
            !group.PhotoIds.ToHashSet(StringComparer.Ordinal).SetEquals(expected.PhotoIds) ||
            !group.PhotoIds.Contains(bestPhotoId, StringComparer.Ordinal) || group.PhotoIds.Any(current.FrozenPhotoIds.Contains))
            throw new InvalidOperationException("The duplicate group changed during AI analysis. Run the action again.");
        var updated = JsonSerializer.Deserialize<ReviewerFeedbackDatabase>(JsonSerializer.Serialize(current))!;
        updated.DuplicateGroups.Single(group => group.Id == expected.GroupId).BestPhotoId = bestPhotoId;
        return updated;
    }
}
