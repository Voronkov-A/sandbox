namespace Albuminator.Models;

// No image resources belong to an item: only realized controls hold bitmap leases.
public sealed record Picture(string Path)
{
    public string FileName { get; } = System.IO.Path.GetFileName(Path);
}
