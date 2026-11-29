using Albuminator.Services.AI;

namespace Albuminator.Tests;

public sealed class AiBatchRunnerTests
{
    [Fact]
    public async Task DisposingWithUnreadResultsDeletesRemoteFiles()
    {
        using var directory = new TestDirectory();
        var client = new FakeBatchClient();
        var runner = new AiBatchRunner(client, TimeSpan.Zero);
        await using (var responses = runner.RunAsync(Requests(), directory.Path, "Mock phase", null, default).GetAsyncEnumerator())
            Assert.True(await responses.MoveNextAsync());
        Assert.Contains("input-0", client.Deleted);
        Assert.Contains("output-0", client.Deleted);

        static async IAsyncEnumerable<AiBatchRequest> Requests()
        {
            yield return new AiBatchRequest("picture-0", "{\"custom_id\":\"picture-0\"}"u8.ToArray());
            yield return new AiBatchRequest("picture-1", "{\"custom_id\":\"picture-1\"}"u8.ToArray());
            await Task.CompletedTask;
        }
    }
}
