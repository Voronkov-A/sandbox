namespace Albuminator.Services.Processes;

public enum ProcessStopIntent { None, Pause, Cancel }
public enum ProcessDecision { Continue, Pause, Cancel }
public enum ProcessPromptKind { Spending, Credits, RecoverSubmission }

public sealed record ProcessPrompt(ProcessPromptKind Kind, string Title, string Message,
    string ContinueText = "Continue", string StopText = "Pause and exit");

public interface IProcessInteraction
{
    Task<ProcessDecision> AskAsync(ProcessPrompt prompt, CancellationToken cancellationToken);
}

public sealed class ProcessControl : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    public ProcessStopIntent Intent { get; private set; }
    public CancellationToken Token => _stop.Token;
    public void Pause() { if (Intent == ProcessStopIntent.Cancel) return; Intent = ProcessStopIntent.Pause; _stop.Cancel(); }
    public void Cancel() { Intent = ProcessStopIntent.Cancel; _stop.Cancel(); }
    public void Dispose() => _stop.Dispose();
}

public sealed record OperationProgress(string Message, double? Percent, decimal EstimatedSpentUsd,
    decimal PendingCostUsd, decimal ProjectTotalUsd, string AlbumDirectory, string[]? ImagePaths = null);

public sealed class ProcessExecution
{
    public ProcessControl Control { get; init; } = new();
    public IProcessInteraction Interaction { get; init; } = new PauseWithoutUi();
    public IProgress<OperationProgress>? Progress { get; init; }
    public Func<string, Task>? Started { get; init; }

    private sealed class PauseWithoutUi : IProcessInteraction
    {
        public Task<ProcessDecision> AskAsync(ProcessPrompt prompt, CancellationToken cancellationToken) => Task.FromResult(ProcessDecision.Pause);
    }
}

public sealed class ProcessPausedException(string albumDirectory) : OperationCanceledException("Progress saved. The process is paused.")
{
    public string AlbumDirectory { get; } = albumDirectory;
}
