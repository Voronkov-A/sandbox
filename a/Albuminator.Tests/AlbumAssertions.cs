using System.Text.Json;

namespace Albuminator.Tests;

internal static class AlbumAssertions
{
    public static void Completed(string album)
    {
        Assert.True(File.Exists(Path.Combine(album, "manifest.json")));
        Assert.False(Directory.Exists(Path.Combine(album, "process")));
        using var project = JsonDocument.Parse(File.ReadAllText(Path.Combine(album, "project.json")));
        Assert.Equal("complete", project.RootElement.GetProperty("status").GetString());
        Assert.Empty(Directory.GetFiles(album, "*.jpg"));
    }

    public static void Interrupted(string album)
    {
        Assert.False(File.Exists(Path.Combine(album, "manifest.json")));
        using var operation = JsonDocument.Parse(File.ReadAllText(Path.Combine(album, "process", "operation.json")));
        Assert.Equal("interrupted", operation.RootElement.GetProperty("status").GetString());
    }
}
