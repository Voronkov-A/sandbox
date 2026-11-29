using System.Text;
using System.Text.Json;
using Albuminator.Configuration;
using Albuminator.Models;
using Albuminator.Services.AI;
using Albuminator.Services.Processes;

namespace Albuminator.Services;

public sealed class AlbumCreator
{
    private readonly IPhotoAnalyzer? _analyzer;
    private readonly IDuplicateCandidateFinder? _finder;
    private readonly IDuplicateGroupVerifier? _verifier;
    private readonly IBestPictureSelector? _selector;
    private readonly ICategoryNormalizer? _normalizer;
    private readonly IGlobalImageRanker? _ranker;
    private readonly AppSettings? _settings;
    private readonly IAiBatchClient? _provider;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public AlbumCreator() { }
    public AlbumCreator(IPhotoAnalyzer analyzer, IDuplicateCandidateFinder finder, IDuplicateGroupVerifier verifier, IBestPictureSelector? selector = null,
        ICategoryNormalizer? normalizer = null, IGlobalImageRanker? ranker = null)
    {
        _analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
        _finder = finder ?? throw new ArgumentNullException(nameof(finder));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _selector = selector;
        _normalizer = normalizer; _ranker = ranker;
    }
    public AlbumCreator(AppSettings settings, IAiBatchClient provider)
    { _settings = settings ?? throw new ArgumentNullException(nameof(settings)); _provider = provider ?? throw new ArgumentNullException(nameof(provider)); }

    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter an album name.";
        if (name != name.Trim() || name.EndsWith('.')) return "The name cannot start or end with spaces, or end with a dot.";
        if (name.Length > 255 || name is "." or ".." || name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)))
            return "Use a folder name without slashes or these characters: < > : \" | ? *";
        var stem = name.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "123456789¹²³".Contains(stem[3]))
            return "This name is reserved by the operating system. Choose another name.";
        return null;
    }

    public Task<string> CreateAsync(string parentDirectory, string name, CancellationToken cancellationToken) =>
        CreateAsync(parentDirectory, name, [], null, cancellationToken);
    public async Task<string> CreateAsync(string parentDirectory, string name, IReadOnlyList<Picture> pictures,
        IProgress<string>? progress, CancellationToken cancellationToken, string imagePrefix = "img_") =>
        (await CreateWithResultAsync(parentDirectory, name, pictures, progress, cancellationToken, imagePrefix: imagePrefix)).Path;

    public Task<AlbumCreationResult> CreateWithResultAsync(string parentDirectory, string name, IReadOnlyList<Picture> pictures,
        IProgress<string>? progress, CancellationToken cancellationToken, ProcessExecution? execution = null, string imagePrefix = "img_") => Task.Run(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ValidateName(name) is { } error) throw new ArgumentException(error, nameof(name));
        if (AlbumImageImporter.ValidatePrefix(imagePrefix) is { } prefixError) throw new ArgumentException(prefixError, nameof(imagePrefix));
        if (!Directory.Exists(parentDirectory)) throw new DirectoryNotFoundException("Choose an existing parent directory.");
        var parent = Path.GetFullPath(parentDirectory);
        var album = Path.Combine(parent, name);
        if (Directory.Exists(album) || File.Exists(album)) throw new IOException("A file or folder with this album name already exists. Resume its saved process or choose another name.");
        ProcessConfiguration? configuration = null;
        if (_analyzer is null && pictures.Count > 0)
        {
            var settings = _settings ?? AppSettings.Load();
            settings.OpenAi.Validate(); settings.DuplicateDiscovery.Validate(); settings.DuplicateVerification.Validate();
            settings.BestPictureSelection.Validate();
            settings.CategoryNormalization.Validate(); settings.GlobalRanking.Validate();
            settings.AiSpending.Validate(settings.OpenAi.Model); settings.Processing.Validate();
            configuration = new ProcessConfiguration(settings.OpenAi.Model, settings.OpenAi.ImageMaxDimension, settings.OpenAi.MaxOutputTokens,
                settings.DuplicateDiscovery, settings.DuplicateVerification, settings.AiSpending, settings.Processing, settings.BestPictureSelection,
                settings.CategoryNormalization, settings.GlobalRanking, PhotoAnalysisSchemaVersion: 2);
        }
        var operationId = Guid.NewGuid().ToString("N");
        var sources = pictures.Select(picture => Snapshot(picture.Path)).ToArray();
        var checkpoint = new OperationCheckpoint(2, "create-album", operationId, album, "copy", "running", sources,
            configuration, 0, DateTime.UtcNow, imagePrefix);
        var project = new AlbumProject(Guid.NewGuid().ToString("N"), operationId, "running", 0, 0, 0, DateTime.UtcNow);
        var staging = Path.Combine(parent, $".albuminator-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            await new CheckpointStore(Path.Combine(staging, "process")).WriteAsync("operation.json", checkpoint, cancellationToken);
            await new CheckpointStore(staging).WriteAsync("project.json", project, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, album); // Reserve a new owned project without replacing another directory.
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        return await RunAsync(album, progress, execution ?? new ProcessExecution(), cancellationToken);
    }, cancellationToken);

    public Task<AlbumCreationResult> ResumeAsync(string albumDirectory, IProgress<string>? progress,
        CancellationToken cancellationToken, ProcessExecution? execution = null) =>
        Task.Run(() => RunAsync(albumDirectory, progress, execution ?? new ProcessExecution(), cancellationToken), cancellationToken);

    public async Task<OperationCheckpoint> InspectAsync(string albumDirectory, CancellationToken cancellationToken = default)
    {
        await using var context = await AlbumProcessContext.OpenAsync(albumDirectory, new ProcessExecution(), null, cancellationToken);
        return context.Checkpoint;
    }

    public Task CancelSavedAsync(string albumDirectory, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var execution = new ProcessExecution();
        await using (var context = await AlbumProcessContext.OpenAsync(albumDirectory, execution, null, cancellationToken))
        {
            await context.SaveStateAsync(context.Checkpoint.Phase, "canceling");
            await CleanupAsync(context, cancel: true);
        }
        DeleteOwnedAlbum(albumDirectory);
    }, cancellationToken);

    private async Task<AlbumCreationResult> RunAsync(string albumDirectory, IProgress<string>? messages,
        ProcessExecution execution, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, execution.Control.Token);
        var token = linked.Token;
        var context = await AlbumProcessContext.OpenAsync(albumDirectory, execution, messages, CancellationToken.None);
        var deleteAlbum = false;
        var deleteProcess = false;
        try
        {
            if (execution.Started is not null) await execution.Started(context.AlbumDirectory);
            if (context.Checkpoint.Status == "canceling")
            { deleteAlbum = true; await CleanupAsync(context, true); throw new OperationCanceledException(); }
            await AlbumImageImporter.CopyAsync(context, token);
            await context.SaveStateAsync(context.Checkpoint.Phase, "running", token);
            var analyzer = _analyzer;
            var finder = _finder;
            var verifier = _verifier;
            var selector = _selector;
            var normalizer = _normalizer;
            var ranker = _ranker;
            ProjectSpending? spending = null;
            ProcessAiBatchClient? client = null;
            if (context.Checkpoint.Configuration is { } configuration)
            {
                var current = _settings ?? AppSettings.Load();
                if (configuration.BestPictureSelection is null || configuration.CategoryNormalization is null || configuration.GlobalRanking is null)
                {
                    current.BestPictureSelection.Validate(); current.CategoryNormalization.Validate(); current.GlobalRanking.Validate();
                    configuration = configuration with { BestPictureSelection = configuration.BestPictureSelection ?? current.BestPictureSelection,
                        CategoryNormalization = configuration.CategoryNormalization ?? current.CategoryNormalization, GlobalRanking = configuration.GlobalRanking ?? current.GlobalRanking };
                    await context.SaveConfigurationAsync(configuration, token);
                }
                var ai = new OpenAiSettings { ApiKey = current.OpenAi.ApiKey, Model = configuration.Model,
                    ImageMaxDimension = configuration.ImageMaxDimension, MaxOutputTokens = configuration.MaxOutputTokens };
                ai.Validate(); configuration.Spending.Validate(ai.Model);
                spending = new ProjectSpending(context, configuration.Spending);
                await spending.RestoreAsync(token);
                var poll = TimeSpan.FromSeconds(configuration.Processing.PollIntervalSeconds);
                client = new ProcessAiBatchClient(_provider ?? new OpenAiBatchClient(ai.ApiKey), context, spending, poll);
                analyzer = new OpenAiPhotoAnalyzer(ai, client, poll, context: context);
                finder = new OpenAiDuplicateCandidateFinder(ai, configuration.Discovery, client, poll, context: context);
                verifier = new OpenAiDuplicateGroupVerifier(ai, configuration.Verification, client, poll, context: context);
                selector = new OpenAiBestPictureSelector(ai, configuration.BestPictureSelection, client, poll, context);
                normalizer = new OpenAiCategoryNormalizer(ai, configuration.CategoryNormalization, client, poll, context);
                ranker = new OpenAiGlobalImageRanker(ai, configuration.GlobalRanking, client, poll, context);
            }
            var pictures = context.Checkpoint.Sources.Select(source => new Picture(source.Path)).ToArray();
            var cached = Enumerable.Range(0, pictures.Length).Where(index => File.Exists(context.Store.PathFor($"analyses/picture-{index}.json"))).ToHashSet();
            if (cached.Count < pictures.Length)
            {
                if (analyzer is null) throw new InvalidOperationException("A photo analyzer is required to resume this process.");
                var seen = new HashSet<int>();
                await foreach (var picture in analyzer.AnalyzeAsync(pictures, context.Store.DirectoryPath, messages, token))
                {
                    token.ThrowIfCancellationRequested();
                    if (!picture.Id.StartsWith("picture-", StringComparison.Ordinal) || !int.TryParse(picture.Id.AsSpan(8), out var index) ||
                        picture.Id != $"picture-{index}" || index < 0 || index >= pictures.Length || !seen.Add(index))
                        throw new PhotoAnalysisException("AI returned invalid picture identifiers.");
                    if (cached.Add(index)) await context.Store.WriteAsync($"analyses/{picture.Id}.json",
                        picture with { OriginalPath = Path.GetRelativePath(context.AlbumDirectory, pictures[index].Path).Replace('\\', '/') }, token);
                    context.Report($"Photo analysis: {cached.Count:N0} of {pictures.Length:N0} saved", pictures.Length == 0 ? 35 : 10 + 25d * cached.Count / pictures.Length);
                }
                if (cached.Count != pictures.Length) throw new PhotoAnalysisException("Not every picture has a completed analysis. Completed work has been saved.");
            }
            var analysesPath = context.Store.PathFor("analyses.jsonl");
            await WriteAnalysesAsync(context, analysesPath, pictures.Length, token);
            await context.SaveStateAsync("category-normalization", "running", token);
            var categories = await context.Store.ReadAsync<CategoryNormalizationResult>("category-normalization.json", token);
            if (categories is null)
            {
                categories = normalizer is null ? pictures.Length == 0 ? CategoryNormalizationResult.Empty : new CategoryNormalizationResult("not_run", [], []) :
                    await normalizer.NormalizeAsync(analysesPath, context.Store.DirectoryPath, messages, token);
                await context.Store.WriteAsync("category-normalization.json", categories, token);
            }
            await context.SaveStateAsync("discovery", "running", token);
            var candidatesPath = context.Store.PathFor("candidates.jsonl");
            if (await context.Store.ReadAsync<bool>("discovery.complete.json", token) != true)
            {
                await using (var output = new StreamWriter(candidatesPath + ".tmp", false, new UTF8Encoding(false)) { NewLine = "\n" })
                {
                    if (pictures.Length > 1)
                    {
                        if (finder is null) throw new InvalidOperationException("A duplicate finder is required to resume this process.");
                        await foreach (var group in finder.FindAsync(analysesPath, context.Store.DirectoryPath, messages, token))
                            await output.WriteLineAsync(JsonSerializer.Serialize(group, JsonOptions).AsMemory(), token);
                    }
                    await output.FlushAsync(token);
                    ((FileStream)output.BaseStream).Flush(true);
                }
                File.Move(candidatesPath + ".tmp", candidatesPath, overwrite: true);
                await context.Store.WriteAsync("discovery.complete.json", true, token);
            }
            await context.SaveStateAsync("verification", "running", token);
            var verification = await context.Store.ReadAsync<DuplicateVerificationResult>("verification.json", token);
            if (verification is null)
            {
                verification = new FileInfo(candidatesPath).Length == 0 ? DuplicateVerificationResult.Empty :
                    await (verifier ?? throw new InvalidOperationException("An image verifier is required to resume this process."))
                        .VerifyAsync(analysesPath, candidatesPath, context.Store.DirectoryPath, messages, token);
                await context.Store.WriteAsync("verification.json", verification, token);
            }
            await context.SaveStateAsync("best-picture-selection", "running", token);
            var selection = await context.Store.ReadAsync<BestPictureSelectionResult>("best-picture-selection.json", token);
            if (selection is null)
            {
                selection = verification.Groups.Length == 0 ? BestPictureSelectionResult.Empty :
                    await (selector ?? throw new InvalidOperationException("A best-picture selector is required to resume this process."))
                        .SelectAsync(analysesPath, verification, context.Store.DirectoryPath, messages, token);
                await context.Store.WriteAsync("best-picture-selection.json", selection, token);
            }
            await context.SaveStateAsync("global-ranking", "running", token);
            var ranking = await context.Store.ReadAsync<GlobalRankingResult>("global-ranking.json", token);
            if (ranking is null)
            {
                ranking = ranker is null ? new GlobalRankingResult(pictures.Length == 0 ? "complete" : "not_run", 0, "No ranking service was supplied.", []) :
                    await ranker.RankAsync(analysesPath, selection, categories, context.Store.DirectoryPath, messages, token);
                await context.Store.WriteAsync("global-ranking.json", ranking, token);
            }
            await context.SaveStateAsync("finalize", "running", token);
            context.Report("Saving album…", 98);
            await WriteManifestAsync(context, analysesPath, candidatesPath, verification, selection, categories, ranking,
                spending?.Summary ?? new SpendingSummary(0, 0, context.Project.EstimatedSpentUsd), token);
            if (client is not null)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await client.CleanupRemoteAsync(false, cleanup.Token); } catch (Exception) { }
            }
            token.ThrowIfCancellationRequested();
            await context.SaveStateAsync("complete", "complete", token);
            deleteProcess = true;
            context.Report("Album created", 100);
            return new AlbumCreationResult(context.AlbumDirectory,
                verification.Status != "complete" ? $"Duplicate verification is incomplete. {verification.StopReason}" :
                verification.UnresolvedPictureIds.Length > 0 ? $"{verification.UnresolvedPictureIds.Length:N0} pictures remain uncertain." :
                categories.Status == "partial" ? categories.StopReason : null);
        }
        catch (OperationCanceledException) when (execution.Control.Intent == ProcessStopIntent.Pause)
        {
            await context.SaveStateAsync(context.Checkpoint.Phase, "paused");
            throw new ProcessPausedException(context.AlbumDirectory);
        }
        catch (OperationCanceledException)
        {
            await context.SaveStateAsync(context.Checkpoint.Phase, "canceling");
            await CleanupAsync(context, true);
            deleteAlbum = true;
            throw;
        }
        catch
        {
            await context.SaveStateAsync(context.Checkpoint.Phase, "interrupted");
            context.Report("Creation interrupted. Saved progress is ready to resume.");
            throw;
        }
        finally
        {
            await context.DisposeAsync();
            if (deleteAlbum) DeleteOwnedAlbum(context.AlbumDirectory);
            else if (deleteProcess)
                try { Directory.Delete(Path.Combine(context.AlbumDirectory, "process"), recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Completed manifest remains valid. */ }
        }
    }

    private async Task CleanupAsync(AlbumProcessContext context, bool cancel)
    {
        if (context.Checkpoint.Configuration is not { } configuration) return;
        try
        {
            var settings = _settings ?? AppSettings.Load();
            var spending = new ProjectSpending(context, configuration.Spending);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await new ProcessAiBatchClient(_provider ?? new OpenAiBatchClient(settings.OpenAi.ApiKey), context, spending)
                .CleanupRemoteAsync(cancel, cleanup.Token);
        }
        catch (Exception) { /* Rollback must still proceed when remote cleanup is unavailable. */ }
    }

    private static async Task WriteAnalysesAsync(AlbumProcessContext context, string path, int count, CancellationToken token)
    {
        var imageIds = context.Checkpoint.Sources.OrderBy(source => Path.GetFileName(source.Path), StringComparer.Ordinal)
            .Select((source, index) => (source.Path, Id: index.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)))
            .ToDictionary(item => item.Path, item => item.Id, StringComparer.Ordinal);
        await using (var output = new StreamWriter(path + ".tmp", false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            for (var index = 0; index < count; index++)
            {
                var picture = await context.Store.ReadAsync<AnalyzedPicture>($"analyses/picture-{index}.json", token)
                    ?? throw new InvalidDataException("A saved picture analysis is missing.");
                picture = picture with { OriginalPath = Path.GetRelativePath(context.AlbumDirectory, context.Checkpoint.Sources[index].Path).Replace('\\', '/'),
                    ImageId = imageIds[context.Checkpoint.Sources[index].Path] };
                await output.WriteLineAsync(JsonSerializer.Serialize(picture, JsonOptions).AsMemory(), token);
            }
            await output.FlushAsync(token);
            ((FileStream)output.BaseStream).Flush(true);
        }
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static async Task WriteManifestAsync(AlbumProcessContext context, string analyses, string candidates,
        DuplicateVerificationResult verification, BestPictureSelectionResult selection, CategoryNormalizationResult categories, GlobalRankingResult ranking,
        SpendingSummary spending, CancellationToken token)
    {
        var temporary = context.Store.PathFor("manifest.tmp");
        var categoryAssignments = categories.Pictures.ToDictionary(picture => picture.PictureId, StringComparer.Ordinal);
        await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
        {
            using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            await CopyArray("pictures", analyses);
            await CopyArray("duplicateCandidateGroups", candidates);
            writer.WriteString("duplicateDiscoveryStatus", "complete");
            writer.WritePropertyName("duplicateVerification"); JsonSerializer.Serialize(writer, verification, JsonOptions);
            writer.WritePropertyName("bestPictureSelection"); JsonSerializer.Serialize(writer, selection, JsonOptions);
            writer.WritePropertyName("categoryNormalization"); JsonSerializer.Serialize(writer, new { categories.Status, categories.StopReason, categories.Categories }, JsonOptions);
            writer.WritePropertyName("globalRanking"); JsonSerializer.Serialize(writer, ranking, JsonOptions);
            writer.WritePropertyName("aiSpending"); JsonSerializer.Serialize(writer, spending, JsonOptions);
            writer.WriteEndObject(); await writer.FlushAsync(token); await output.FlushAsync(token); output.Flush(true);

            async Task CopyArray(string property, string source)
            {
                writer.WritePropertyName(property); writer.WriteStartArray();
                using var reader = new StreamReader(source);
                while (await reader.ReadLineAsync(token) is { } line)
                {
                    using var document = JsonDocument.Parse(line);
                    if (property == "pictures")
                    {
                        var root = document.RootElement;
                        var id = root.GetProperty("id").GetString()!;
                        writer.WriteStartObject();
                        foreach (var field in root.EnumerateObject())
                        {
                            if (field.Name == "dimensions" && categoryAssignments.ContainsKey(id)) continue;
                            field.WriteTo(writer);
                        }
                        if (categoryAssignments.TryGetValue(id, out var assignment))
                        {
                            writer.WritePropertyName("dimensions"); JsonSerializer.Serialize(writer, assignment.Dimensions, JsonOptions);
                            writer.WritePropertyName("categoryIds"); JsonSerializer.Serialize(writer, assignment.CategoryIds, JsonOptions);
                        }
                        writer.WriteEndObject();
                    }
                    else document.RootElement.WriteTo(writer);
                    await writer.FlushAsync(token);
                }
                writer.WriteEndArray();
            }
        }
        File.Move(temporary, Path.Combine(context.AlbumDirectory, "manifest.json"), overwrite: true);
    }

    private static SourceSnapshot Snapshot(string path)
    {
        var info = new FileInfo(Path.GetFullPath(path));
        return new SourceSnapshot(info.FullName, info.Exists ? info.Length : null, info.Exists ? info.LastWriteTimeUtc : null);
    }

    private static void DeleteOwnedAlbum(string albumDirectory)
    {
        var album = Path.GetFullPath(albumDirectory);
        if (string.Equals(album.TrimEnd(Path.DirectorySeparatorChar), Path.GetPathRoot(album)?.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
            (File.GetAttributes(album) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(Path.Combine(album, "process")) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The cancellation target is not a safe album directory.");
        var operation = JsonSerializer.Deserialize<OperationCheckpoint>(File.ReadAllText(Path.Combine(album, "process", "operation.json")), JsonOptions);
        var project = JsonSerializer.Deserialize<AlbumProject>(File.ReadAllText(Path.Combine(album, "project.json")), JsonOptions);
        if (operation is null || project is null || operation.Kind != "create-album" || project.ActiveOperationId != operation.OperationId ||
            operation.Status != "canceling" || project.Status == "complete" ||
            !string.Equals(Path.GetFullPath(operation.AlbumDirectory), album, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("Cancellation could not verify ownership of this unfinished album.");
        Directory.Delete(album, recursive: true);
    }
}
