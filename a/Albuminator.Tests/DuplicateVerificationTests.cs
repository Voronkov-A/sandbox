using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.AI;
using SkiaSharp;

namespace Albuminator.Tests;

public sealed class DuplicateVerificationTests
{
    [Fact]
    public async Task SmallGroupIsPartitionedInOneRequestAndUses512PixelImagesWithCaptureContext()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 8);
        var original = File.ReadAllBytes(data.Source);
        var fake = new FakeBatchClient { OutputText = request => Partition(request, id => Number(id) < 3 ? "a" : Number(id) < 6 ? "b" : id) };
        var result = await Verifier(fake).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("complete", result.Status);
        Assert.Equal(2, result.Groups.Length);
        Assert.All(result.Groups, group => Assert.Equal(3, group.PictureIds.Length));
        Assert.Equal(["picture-6", "picture-7"], result.SingletonPictureIds.Order());
        Assert.Empty(result.UnresolvedPictureIds);
        var request = Assert.Single(Assert.Single(fake.Uploads));
        var body = request.GetProperty("body");
        Assert.Equal(4096, body.GetProperty("max_output_tokens").GetInt32());
        var content = body.GetProperty("input")[0].GetProperty("content").EnumerateArray().ToArray();
        foreach (var image in content.Where(part => part.GetProperty("type").GetString() == "input_image"))
        {
            using var bitmap = SKBitmap.Decode(Convert.FromBase64String(image.GetProperty("image_url").GetString()!.Split(',')[1]));
            Assert.Equal(512, bitmap.Width);
            Assert.Equal(256, bitmap.Height);
        }
        var labels = content.Where(part => part.GetProperty("type").GetString() == "input_text").Skip(1).ToArray();
        using var label = JsonDocument.Parse(labels[0].GetProperty("text").GetString()!);
        Assert.Equal("2026-11-28T06:15:00+09:00", label.RootElement.GetProperty("timestamp").GetString());
        Assert.Equal(35.5, label.RootElement.GetProperty("location").GetProperty("latitude").GetDouble());
        Assert.DoesNotContain(data.Source, request.GetRawText());
        Assert.Equal(original, File.ReadAllBytes(data.Source));
        Assert.Equal(3, Directory.GetFiles(directory.Path).Length); // Original plus the two input snapshots; no leaked requests.
    }

    [Fact]
    public async Task RepresentativeMatchesAreCheckedAgainstEveryOriginalMember()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 82);
        var checkedMembers = new List<string>();
        var fake = new FakeBatchClient
        {
            OutputText = request =>
            {
                var task = TaskInfo(request);
                if (task.Mode == "validate")
                {
                    checkedMembers.AddRange(task.Candidates);
                    return Validate(task, id => Number(id) % 2 == 0 ? "a" : "b");
                }
                return Partition(request, id => Number(id) % 2 == 0 ? "a" : "b");
            }
        };
        var result = await Verifier(fake).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("complete", result.Status);
        Assert.Equal(2, result.Groups.Length);
        Assert.All(result.Groups, group =>
        {
            Assert.Equal(41, group.PictureIds.Length);
            Assert.Single(group.PictureIds.Select(id => Number(id) % 2).Distinct());
            Assert.Contains(group.RepresentativePictureId, group.PictureIds);
        });
        Assert.Equal(80, checkedMembers.Distinct().Count()); // The two anchors are reference images.
        Assert.Empty(result.UnresolvedPictureIds);
        Assert.All(fake.Uploads.SelectMany(upload => upload), request => Assert.InRange(ImageCount(request), 2, 40));
    }

    [Fact]
    public async Task RejectedMembersCanFormASecondLargeDuplicateGroup()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 120);
        var partitionCalls = 0;
        var rejectedCount = 0;
        string Key(string id) => Number(id) < 60 ? "a" : "b";
        var fake = new FakeBatchClient
        {
            OutputText = request =>
            {
                var task = TaskInfo(request);
                if (task.Mode == "validate")
                {
                    rejectedCount += task.Candidates.Count(id => Key(id) != Key(task.Anchor!));
                    return Validate(task, Key);
                }
                partitionCalls++;
                // Three initial image batches are followed by their representatives. Deliberately
                // propose one bad merge so actual members must expose and repair it.
                return partitionCalls == 4 ? Partition(request, _ => "incorrectly merged") : Partition(request, Key);
            }
        };
        var result = await Verifier(fake).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("complete", result.Status);
        Assert.True(rejectedCount >= 60);
        Assert.Equal(2, result.Groups.Length);
        Assert.All(result.Groups, group =>
        {
            Assert.Equal(60, group.PictureIds.Length);
            Assert.Single(group.PictureIds.Select(Key).Distinct());
        });
        Assert.Empty(result.UnresolvedPictureIds);
        Assert.Equal(120, result.Groups.SelectMany(group => group.PictureIds).Distinct().Count());
    }

    [Theory]
    [InlineData("requests")]
    [InlineData("images")]
    public async Task HardLimitsPreserveCheckedFragmentsAndLeaveOtherPicturesUnresolved(string limit)
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 41);
        var fake = new FakeBatchClient { OutputText = request => Partition(request, _ => "same") };
        var settings = new DuplicateVerificationSettings
        {
            MaxRequests = limit == "requests" ? 1 : 400, MaxImageInputs = limit == "images" ? 40 : 10000
        };
        var result = await Verifier(fake, settings).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal(limit == "requests" ? "request_limit" : "image_limit", result.Status);
        Assert.Equal(40, Assert.Single(result.Groups).PictureIds.Length);
        Assert.Equal(["picture-40"], result.UnresolvedPictureIds);
        Assert.Empty(result.SingletonPictureIds);
        Assert.Single(Assert.Single(fake.Uploads));
        Assert.All(fake.Uploads.SelectMany(upload => upload), request => Assert.True(ImageCount(request) <= 40));
    }

    [Fact]
    public async Task RequestLimitDuringMemberValidationNeverPromotesTheUncheckedMerge()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 80);
        var fake = new FakeBatchClient { OutputText = request => Partition(request, _ => "same") };
        var result = await Verifier(fake, new DuplicateVerificationSettings { MaxRequests = 4 })
            .VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("request_limit", result.Status);
        Assert.Equal(2, result.Groups.Length);
        Assert.All(result.Groups, group => Assert.Equal(40, group.PictureIds.Length));
        Assert.Equal(80, result.Groups.SelectMany(group => group.PictureIds).Distinct().Count());
        Assert.Equal(3, fake.Uploads.Sum(upload => upload.Count));
    }

    [Fact]
    public async Task IterationLimitIsExplicitEvenAfterValidatingTheAvailableProposals()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 8);
        var fake = new FakeBatchClient
        {
            OutputText = request => TaskInfo(request).Mode == "validate"
                ? Validate(TaskInfo(request), _ => "same") : Partition(request, _ => "same")
        };
        var settings = new DuplicateVerificationSettings { BatchSize = 2, MinMergeIterations = 1, MaxMergeIterations = 1, MaxRepairIterations = 1 };
        var result = await Verifier(fake, settings).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("iteration_limit", result.Status);
        Assert.Equal(8, result.Groups.SelectMany(group => group.PictureIds).Distinct().Count());
        Assert.NotNull(result.StopReason);
    }

    [Fact]
    public void MemberValidationMustAccountForEveryCandidateExactlyOnceAndExcludeTheAnchor()
    {
        var allowed = new HashSet<string> { "picture-1", "picture-2" };
        var valid = DuplicateVerificationRequest.ParseValidation("""
            {"matching":["picture-1"],"rejected":["picture-2"],"uncertain":[]}
            """, allowed);
        Assert.Equal(["picture-1"], valid.MatchingIds);
        foreach (var invalid in new[]
        {
            "{\"matching\":[\"picture-1\"],\"rejected\":[],\"uncertain\":[]}",
            "{\"matching\":[\"picture-1\"],\"rejected\":[\"picture-1\",\"picture-2\"],\"uncertain\":[]}",
            "{\"matching\":[\"picture-0\",\"picture-1\"],\"rejected\":[\"picture-2\"],\"uncertain\":[]}",
            "{\"matching\":[\"unknown\",\"picture-1\"],\"rejected\":[\"picture-2\"],\"uncertain\":[]}",
            "private malformed validation"
        })
            Assert.Throws<PhotoAnalysisException>(() => DuplicateVerificationRequest.ParseValidation(invalid, allowed));
    }

    [Fact]
    public async Task UncertainImagesArePreservedSeparately()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 4);
        var fake = new FakeBatchClient { OutputText = _ => """
            {"groups":[{"pictureIds":["picture-0","picture-1"],"representativePictureId":"picture-0"}],
             "singletons":["picture-2"],"uncertain":["picture-3"]}
            """ };
        var result = await Verifier(fake).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal(["picture-3"], result.UnresolvedPictureIds);
        Assert.Equal(["picture-2"], result.SingletonPictureIds);
        Assert.Equal(2, Assert.Single(result.Groups).PictureIds.Length);
    }

    [Fact]
    public async Task CanVerifyThreeThousandPicturesWithoutExceedingFortyImagesPerRequest()
    {
        using var directory = new TestDirectory();
        var data = await SaveAsync(directory, 3000);
        string Key(string id) => Number(id) < 1500 ? "day" : Number(id) < 2998 ? "night" : id;
        var fake = new FakeBatchClient
        {
            OutputText = request => TaskInfo(request).Mode == "validate"
                ? Validate(TaskInfo(request), Key) : Partition(request, Key)
        };
        var result = await Verifier(fake).VerifyAsync(data.Analyses, data.Candidates, directory.Path, null, default);
        Assert.Equal("complete", result.Status);
        Assert.Equal([1498, 1500], result.Groups.Select(group => group.PictureIds.Length).Order());
        Assert.Equal(["picture-2998", "picture-2999"], result.SingletonPictureIds.Order());
        Assert.Empty(result.UnresolvedPictureIds);
        var requests = fake.Uploads.SelectMany(upload => upload).ToArray();
        Assert.InRange(requests.Length, 75, 400);
        Assert.InRange(requests.Sum(ImageCount), 3000, 10000);
        Assert.All(requests, request => Assert.InRange(ImageCount(request), 2, 40));
        Assert.Equal(3, Directory.GetFiles(directory.Path).Length);
    }

    [Theory]
    [InlineData("{\"groups\":[],\"singletons\":[\"picture-0\"],\"uncertain\":[]}")]
    [InlineData("{\"groups\":[],\"singletons\":[\"picture-0\",\"picture-0\"],\"uncertain\":[]}")]
    [InlineData("{\"groups\":[],\"singletons\":[\"picture-0\",\"unknown\"],\"uncertain\":[]}")]
    [InlineData("{\"groups\":[{\"pictureIds\":[\"picture-0\",\"picture-1\"],\"representativePictureId\":\"unknown\"}],\"singletons\":[],\"uncertain\":[]}")]
    [InlineData("private malformed provider output")]
    public async Task InvalidImagePartitionsCannotCommitAnAlbum(string output)
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        var fake = new FakeBatchClient { OutputText = _ => output };
        var finder = new FakeDuplicateCandidateFinder([new DuplicateCandidateGroup(["picture-0", "picture-1"], "picture-0", "Shared.")]);
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), finder, Verifier(fake));
        var error = await Assert.ThrowsAsync<PhotoAnalysisException>(() => creator.CreateAsync(directory.Path, "Invalid",
            [new Picture(source), new Picture(source)], null, default));
        Assert.DoesNotContain("private malformed provider output", error.ToString());
        Assert.Contains("input-0", fake.Deleted);
        AlbumAssertions.Interrupted(System.IO.Path.Combine(directory.Path, "Invalid"));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task CancellationDuringVerificationDiscardsTheAlbumAndCancelsRemoteJobs()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage(width: 64, height: 32);
        using var cancellation = new CancellationTokenSource();
        var fake = new FakeBatchClient { Mode = "waiting", OnPoll = cancellation.Cancel };
        var finder = new FakeDuplicateCandidateFinder([new DuplicateCandidateGroup(["picture-0", "picture-1"], "picture-0", "Shared.")]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AlbumCreator(new FakePhotoAnalyzer(), finder, Verifier(fake))
            .CreateAsync(directory.Path, "Canceled", [new Picture(source), new Picture(source)], null, cancellation.Token));
        Assert.Equal(["batch-0"], fake.Canceled);
        Assert.Contains("input-0", fake.Deleted);
        Assert.Empty(Directory.GetDirectories(directory.Path));
    }

    [Fact]
    public async Task LimitedVerificationIsCommittedWithAnExplicitManifestAndUiWarning()
    {
        using var directory = new TestDirectory();
        var finder = new FakeDuplicateCandidateFinder([new DuplicateCandidateGroup(["picture-0", "picture-1"], "picture-0", "Shared.")]);
        var verifier = new FakeDuplicateGroupVerifier(new DuplicateVerificationResult("image_limit", [], [], ["picture-0", "picture-1"], "Mock image limit."));
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), finder, verifier);
        var source = directory.CreateImage(width: 32, height: 16);
        var result = await creator.CreateWithResultAsync(directory.Path, "Limited", [new Picture(source), new Picture(source)], null, default);
        Assert.Contains("incomplete", result.Warning!);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(result.Path, "manifest.json")));
        Assert.Equal("image_limit", manifest.RootElement.GetProperty("duplicateVerification").GetProperty("status").GetString());
        Assert.Equal(2, manifest.RootElement.GetProperty("pictures").GetArrayLength());
        AlbumAssertions.Completed(result.Path);
    }

    private static OpenAiDuplicateGroupVerifier Verifier(IAiBatchClient fake, DuplicateVerificationSettings? settings = null) =>
        new(OpenAiPhotoAnalyzerTests.Settings(), settings ?? new DuplicateVerificationSettings(), fake, TimeSpan.Zero, new Random(42));

    private static async Task<(string Analyses, string Candidates, string Source)> SaveAsync(TestDirectory directory, int count)
    {
        var source = directory.CreateImage(width: 64, height: 32);
        var pictures = DuplicateDiscoveryTests.Pictures(count).Select(picture => picture with
        {
            OriginalPath = source, Timestamp = "2026-11-28T06:15:00+09:00", Location = new PhotoLocation(35.5, 138.75)
        }).ToArray();
        var analyses = await DuplicateDiscoveryTests.SaveAsync(directory, pictures);
        var candidates = System.IO.Path.Combine(directory.Path, "candidates.jsonl");
        await File.WriteAllTextAsync(candidates, JsonSerializer.Serialize(new DuplicateCandidateGroup(pictures.Select(p => p.Id).ToArray(),
            "picture-0", "A possibly mixed candidate group."), DuplicateDiscoveryRequest.JsonOptions) + "\n", new UTF8Encoding(false));
        return (analyses, candidates, source);
    }

    private static int Number(string id) => int.Parse(id.AsSpan(8));
    private static int ImageCount(JsonElement request) => request.GetProperty("body").GetProperty("input")[0].GetProperty("content")
        .EnumerateArray().Count(part => part.GetProperty("type").GetString() == "input_image");

    private static (string Mode, string? Anchor, string[] Candidates) TaskInfo(JsonElement request)
    {
        using var document = JsonDocument.Parse(request.GetProperty("body").GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!);
        var root = document.RootElement;
        return (root.GetProperty("mode").GetString()!, root.GetProperty("anchorId").GetString(),
            root.GetProperty("candidateIds").EnumerateArray().Select(id => id.GetString()!).ToArray());
    }

    private static string Partition(JsonElement request, Func<string, string> key)
    {
        var items = TaskInfo(request).Candidates.GroupBy(key).Select(group => group.ToArray()).ToArray();
        return JsonSerializer.Serialize(new
        {
            groups = items.Where(group => group.Length > 1).Select(group => new { pictureIds = group, representativePictureId = group[0] }),
            singletons = items.Where(group => group.Length == 1).Select(group => group[0]), uncertain = Array.Empty<string>()
        });
    }

    private static string Validate((string Mode, string? Anchor, string[] Candidates) task, Func<string, string> key) =>
        JsonSerializer.Serialize(new
        {
            matching = task.Candidates.Where(id => key(id) == key(task.Anchor!)),
            rejected = task.Candidates.Where(id => key(id) != key(task.Anchor!)), uncertain = Array.Empty<string>()
        });
}
