using Albuminator.Configuration;

namespace Albuminator.Services.Processes;

public sealed record ProcessConfiguration(string Model, int ImageMaxDimension, int MaxOutputTokens,
    DuplicateDiscoverySettings Discovery, DuplicateVerificationSettings Verification, AiSpendingSettings Spending, ProcessSettings Processing,
    BestPictureSelectionSettings? BestPictureSelection = null,
    CategoryNormalizationSettings? CategoryNormalization = null, GlobalRankingSettings? GlobalRanking = null, int PhotoAnalysisSchemaVersion = 1);
public sealed record SourceSnapshot(string Path, long? Length, DateTime? LastWriteUtc);
public sealed record OperationCheckpoint(int Version, string Kind, string OperationId, string AlbumDirectory,
    string Phase, string Status, SourceSnapshot[] Sources, ProcessConfiguration? Configuration,
    decimal PreviousProjectSpentUsd, DateTime StartedUtc, string ImagePrefix = "img_", bool ImagesCopied = false);
public sealed record AlbumProject(string ProjectId, string ActiveOperationId, string Status,
    decimal EstimatedSpentUsd, decimal PendingCostUsd, decimal ApprovedThroughUsd, DateTime UpdatedUtc);

public sealed class AlbumProcessContext : IAsyncDisposable
{
    private readonly FileStream _lease;
    private readonly ProcessExecution _execution;
    private readonly IProgress<string>? _messages;
    private string _message = "Preparing album…";
    private double? _percent;
    public CheckpointStore Store { get; }
    public OperationCheckpoint Checkpoint { get; private set; }
    public AlbumProject Project { get; private set; }
    public string AlbumDirectory => Checkpoint.AlbumDirectory;
    public string OperationId => Checkpoint.OperationId;
    public ProcessControl Control => _execution.Control;
    public int RandomSeed => BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OperationId)), 0);

    private AlbumProcessContext(CheckpointStore store, OperationCheckpoint checkpoint, AlbumProject project,
        FileStream lease, ProcessExecution execution, IProgress<string>? messages)
    { Store = store; Checkpoint = checkpoint; Project = project; _lease = lease; _execution = execution; _messages = messages; }

    public static async Task<AlbumProcessContext> OpenAsync(string albumDirectory, ProcessExecution execution,
        IProgress<string>? messages, CancellationToken cancellationToken)
    {
        var album = Path.GetFullPath(albumDirectory);
        var process = Path.Combine(album, "process");
        if ((File.GetAttributes(album) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(process) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("An album process cannot be resumed through a directory link.");
        var store = new CheckpointStore(process);
        var lease = new FileStream(store.PathFor("operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var checkpoint = await store.ReadAsync<OperationCheckpoint>("operation.json", cancellationToken)
                ?? throw new InvalidDataException("No resumable album process was found.");
            var project = await new CheckpointStore(album).ReadAsync<AlbumProject>("project.json", cancellationToken)
                ?? throw new InvalidDataException("The album project record is missing.");
            if (checkpoint.Version is not (1 or 2) || checkpoint.Kind != "create-album" || !Guid.TryParseExact(checkpoint.OperationId, "N", out _) ||
                !string.Equals(Path.GetFullPath(checkpoint.AlbumDirectory), album, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
                project.ActiveOperationId != checkpoint.OperationId || project.Status == "complete")
                throw new InvalidDataException("This directory does not contain the expected unfinished album process.");
            return new AlbumProcessContext(store, checkpoint, project, lease, execution, messages);
        }
        catch { await lease.DisposeAsync(); throw; }
    }

    public async Task SaveStateAsync(string phase, string status, CancellationToken cancellationToken = default)
    {
        Checkpoint = Checkpoint with { Phase = phase, Status = status };
        await Store.WriteAsync("operation.json", Checkpoint, cancellationToken);
        Project = Project with { Status = status, UpdatedUtc = DateTime.UtcNow };
        await SaveProjectAsync(cancellationToken);
    }

    public async Task SaveCopiedImagesAsync(SourceSnapshot[] images, CancellationToken cancellationToken)
    {
        Checkpoint = Checkpoint with { Version = 2, Sources = images, ImagesCopied = true, Phase = "analysis" };
        await Store.WriteAsync("operation.json", Checkpoint, cancellationToken);
    }

    public async Task SaveConfigurationAsync(ProcessConfiguration configuration, CancellationToken cancellationToken)
    {
        Checkpoint = Checkpoint with { Configuration = configuration };
        await Store.WriteAsync("operation.json", Checkpoint, cancellationToken);
    }

    public async Task SaveAccountingAsync(decimal operationSpent, decimal pending, decimal? approvedThrough = null,
        CancellationToken cancellationToken = default)
    {
        Project = Project with
        {
            EstimatedSpentUsd = Checkpoint.PreviousProjectSpentUsd + operationSpent, PendingCostUsd = pending,
            ApprovedThroughUsd = approvedThrough ?? Project.ApprovedThroughUsd, UpdatedUtc = DateTime.UtcNow
        };
        await SaveProjectAsync(cancellationToken);
        Report(_message, _percent);
    }

    private Task SaveProjectAsync(CancellationToken cancellationToken) =>
        new CheckpointStore(AlbumDirectory).WriteAsync("project.json", Project, cancellationToken);

    public void Report(string message, double? percent = null, string[]? imagePaths = null)
    {
        _message = message;
        _percent = percent;
        _messages?.Report(message);
        _execution.Progress?.Report(new OperationProgress(message, percent,
            Project.EstimatedSpentUsd - Checkpoint.PreviousProjectSpentUsd, Project.PendingCostUsd,
            Project.EstimatedSpentUsd, AlbumDirectory, imagePaths));
    }

    public async Task AskAsync(ProcessPrompt prompt, CancellationToken cancellationToken)
    {
        var decision = await _execution.Interaction.AskAsync(prompt, cancellationToken);
        if (decision == ProcessDecision.Continue) return;
        if (decision == ProcessDecision.Cancel) Control.Cancel(); else Control.Pause();
        throw new OperationCanceledException(Control.Token);
    }

    public ValueTask DisposeAsync() => _lease.DisposeAsync();
}
