namespace Picshare.Services;

public interface IAiPhotoCriterionGenerator
{
    Task<AiGeneratedPhotoCriterion> GenerateAsync(string prompt, CancellationToken cancellationToken);
}

public sealed record AiGeneratedPhotoCriterion(string Name, string Description)
{
    public AiGeneratedPhotoCriterion Normalize()
    {
        var name = Name?.Trim();
        var description = Description?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > AiPhotoSelectionCriterion.MaximumNameLength ||
            string.IsNullOrWhiteSpace(description) || description.Length > AiPhotoSelectionCriterion.MaximumDescriptionLength)
            throw new InvalidDataException("AI returned an invalid checklist item.");
        return new(name, description);
    }
}
