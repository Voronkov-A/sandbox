using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Picshare.Models;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel
{
    private static readonly HttpClient AiHttpClient = AiHttpClientFactory.Create();
    private CancellationTokenSource? _aiPhotoCancellation;
    private Guid? _aiPhotoLongRunningOperationId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAiDuplicateDialogVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAiRotationDialogVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    [NotifyPropertyChangedFor(nameof(IsAlbumProgressDialogsVisible))]
    private bool _isAiPhotoProgressVisible;

    [ObservableProperty] private string _aiDuplicatePrompt = "";
    [ObservableProperty] private string _aiRotationPrompt = "";
    [ObservableProperty] private string _aiPhotoProgressTitle = "";
    [ObservableProperty] private string _aiPhotoProgressMessage = "";
    [ObservableProperty] private int _aiPhotoProgressValue;
    [ObservableProperty] private int _aiPhotoProgressMaximum = 1;

    private bool CanRunAiPhotoAction => !IsBusy && !IsAiPhotoProgressVisible && !IsAiResolutionCriterionGenerating;
    public bool CanFindAiDuplicates => CanModifyFeedback && CanRunAiPhotoAction && GetAiDuplicateCandidates().Count >= 2;
    public bool CanRotateWithAi => CanRunAiPhotoAction && Photos?.Any(photo => photo.IsSelectedForBulk) == true;

    private IReadOnlyList<AiDuplicateCandidate> GetAiDuplicateCandidates()
    {
        if (Photos is null) return [];
        var members = GetSelectedPhotos().SelectMany(GetDuplicateGroupMembers).Distinct().ToList();
        if (members.Any(photo => photo.IsFrozen)) return [];
        var ids = members.Select(photo => photo.PhotoId).ToHashSet(StringComparer.Ordinal);
        return GetVisiblePhotos().Where(photo => ids.Contains(photo.PhotoId))
            .Select(photo => GetDuplicateGroupMembers(photo).ToList())
            // Freeze one representative per existing group for this operation. The workflow can
            // still randomly sample representatives from newly merged groups in later iterations.
            .Select(group => new AiDuplicateCandidate(group.Select(photo => photo.PhotoId).ToList(), group[0].PhotoId)).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanFindAiDuplicates))]
    private void OpenAiDuplicateDialog()
    {
        if (!CanFindAiDuplicates) return;
        AiDuplicatePrompt = "";
        IsAiDuplicateDialogVisible = true;
    }

    [RelayCommand(CanExecute = nameof(CanRotateWithAi))]
    private void OpenAiRotationDialog()
    {
        if (!CanRotateWithAi) return;
        AiRotationPrompt = "";
        IsAiRotationDialogVisible = true;
    }

    [RelayCommand] private void CancelAiDuplicateDialog() => IsAiDuplicateDialogVisible = false;
    [RelayCommand] private void CancelAiRotationDialog() => IsAiRotationDialogVisible = false;
    [RelayCommand] private void CancelAiPhotoOperation() => _aiPhotoCancellation?.Cancel();

    private void NotifyAiDuplicateAvailability()
    {
        OnPropertyChanged(nameof(CanFindAiDuplicates));
        OnPropertyChanged(nameof(CanRotateWithAi));
        OnPropertyChanged(nameof(CanResolveAiDuplicates));
        OnPropertyChanged(nameof(CanStartAiDuplicateResolution));
        OpenAiDuplicateDialogCommand.NotifyCanExecuteChanged();
        OpenAiRotationDialogCommand.NotifyCanExecuteChanged();
        FindAiDuplicatesCommand.NotifyCanExecuteChanged();
        RotateWithAiCommand.NotifyCanExecuteChanged();
        OpenAiDuplicateResolutionDialogCommand.NotifyCanExecuteChanged();
        ResolveAiDuplicatesCommand.NotifyCanExecuteChanged();
        GenerateAiResolutionCriterionCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanModifyFeedbackChanged(bool value) => NotifyAiDuplicateAvailability();
    partial void OnIsBusyChanged(bool value) => NotifyAiDuplicateAvailability();
    partial void OnIsAiPhotoProgressVisibleChanged(bool value) => NotifyAiDuplicateAvailability();

    [RelayCommand(CanExecute = nameof(CanFindAiDuplicates))]
    private Task FindAiDuplicatesAsync() => RunAiPhotoActionAsync(findDuplicates: true);

    [RelayCommand(CanExecute = nameof(CanRotateWithAi))]
    private Task RotateWithAiAsync() => RunAiPhotoActionAsync(findDuplicates: false);

    private async Task RunAiPhotoActionAsync(bool findDuplicates)
    {
        if (!(findDuplicates ? CanFindAiDuplicates : CanRotateWithAi) || _feedbackSession is not { } session ||
            _feedbackDatabase is not { } database || _currentManifest is not { } manifest) return;
        var candidates = findDuplicates ? GetAiDuplicateCandidates() : [];
        var representativeIds = candidates.Select(candidate => candidate.BestPhotoId!).ToHashSet(StringComparer.Ordinal);
        var photos = (findDuplicates ? Photos.Where(photo => representativeIds.Contains(photo.PhotoId)) : GetSelectedPhotos()).ToList();
        var sources = photos.ToDictionary(photo => photo.PhotoId,
            photo => new AiPhotoSource(photo.AlbumId, GetFullPhotoCacheFileName(photo), photo.DownloadUrl, photo.RotationDegrees), StringComparer.Ordinal);
        var orientations = photos.Select(photo => new AiRotationCandidate(photo.PhotoId, photo.RotationDegrees,
            photo.HasKnownOrientation || database.PhotoRotations.ContainsKey(photo.PhotoId))).ToList();
        var context = new AiFeedbackSnapshot(manifest, session, database, JsonSerializer.Serialize(database), findDuplicates);
        var kind = findDuplicates ? LongRunningOperationKind.AiDuplicateDetection : LongRunningOperationKind.AiRotation;
        var prompt = findDuplicates ? AiDuplicatePrompt : AiRotationPrompt;
        using var cancellation = new CancellationTokenSource();
        _aiPhotoCancellation = cancellation;
        IsAiDuplicateDialogVisible = false;
        IsAiRotationDialogVisible = false;
        IsAiPhotoProgressVisible = true;
        AiPhotoProgressTitle = findDuplicates ? "Finding duplicates with AI" : "Rotating with AI";
        AiPhotoProgressMessage = "Preparing selected photos...";
        AiPhotoProgressValue = 0;
        AiPhotoProgressMaximum = 1;
        var savedChanges = false;
        var progressPhase = 0;
        try
        {
            var settings = _settingsProvider.Ai;
            if (string.IsNullOrWhiteSpace(settings.ApiKey))
                throw new InvalidOperationException("Configure ai.apiKey in picshare.settings.json before using AI photo actions.");
            var options = new AiDuplicateOptions(settings.BatchSize ?? 50, settings.MaxImageDimension ?? 512);
            options.Validate();
            var diagnostics = new AiDuplicateDiagnostics(DiagnosticLogging.Current, findDuplicates ? "AI.Duplicates" : "AI.Rotation");
            IAiOrientationDetector orientationDetector = new OpenAiOrientationDetector(AiHttpClient, settings.ApiKey, settings.Model ?? "gpt-6-luna", diagnostics);
            await using var operation = await BeginLongRunningOperationAsync(kind, AiPhotoProgressTitle,
                AiPhotoProgressMessage, 0, 1, cancellation.Token);

            async Task<byte[]> LoadImage(string id, int size, CancellationToken token)
            {
                var source = sources[id];
                using var bytes = new MemoryStream();
                await _imageCache.CopyOriginalToAsync(source.AlbumId, source.CacheFileName, source.DownloadUrl,
                    _imageHttpClient, bytes, token).ConfigureAwait(false);
                bytes.Position = 0;
                return AiPhotoImageEncoder.Encode(bytes, size, source.RotationDegrees, token);
            }

            void ReportProgress(string message, int value, int maximum, int phase)
            {
                if (Volatile.Read(ref progressPhase) > phase) return;
                Volatile.Write(ref progressPhase, phase);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(_aiPhotoCancellation, cancellation) || cancellation.IsCancellationRequested ||
                        Volatile.Read(ref progressPhase) != phase) return;
                    AiPhotoProgressMaximum = Math.Max(1, maximum);
                    AiPhotoProgressValue = value;
                    AiPhotoProgressMessage = message;
                    UpdateLongRunningOperation(_aiPhotoLongRunningOperationId, kind, AiPhotoProgressTitle, message, value, Math.Max(1, maximum));
                }, DispatcherPriority.Background);
            }

            void OrientationProgress(AiRotationProgress progress) => ReportProgress(
                $"Checking orientation: batch {Math.Min(progress.Batch + 1, progress.BatchCount)} of {progress.BatchCount}",
                progress.CompletedImages, progress.TotalImages, phase: 0);

            async Task PersistRotations(IReadOnlyDictionary<string, int> rotations, CancellationToken token)
            {
                if (rotations.Count == 0) return;
                Volatile.Write(ref progressPhase, 1);
                AiPhotoProgressMessage = "Saving image orientations...";
                await PersistAiFeedbackAsync(context, rotations.Keys, current =>
                {
                    var updated = JsonSerializer.Deserialize<ReviewerFeedbackDatabase>(JsonSerializer.Serialize(current))!;
                    foreach (var (id, rotation) in rotations)
                    {
                        updated.PhotoRotations[id] = rotation;
                    }
                    return updated;
                }, "Rotate with AI", clearSelection: false, token);
                savedChanges = true;
                foreach (var (id, rotation) in rotations) sources[id] = sources[id] with { RotationDegrees = rotation };
            }

            if (findDuplicates)
            {
                IAiDuplicateDetector duplicateDetector = new OpenAiDuplicateDetector(AiHttpClient, settings.ApiKey, settings.Model ?? "gpt-6-luna", diagnostics);
                var workflow = new AiPreparedDuplicateWorkflow(orientationDetector, duplicateDetector, options, diagnostics);
                var result = await workflow.FindDuplicatesAsync(candidates, orientations, LoadImage, PersistRotations, prompt, OrientationProgress,
                    progress => ReportProgress($"Finding duplicates: iteration {progress.Iteration} of {AiDuplicateDetectionWorkflow.MaximumIterations}, batch {Math.Min(progress.Batch + 1, progress.BatchCount)} of {progress.BatchCount}",
                        progress.Batch, progress.BatchCount, phase: 2), cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (result.Count > 0)
                {
                    Volatile.Write(ref progressPhase, 3);
                    AiPhotoProgressMessage = "Saving duplicate groups...";
                    var allowedIds = candidates.SelectMany(candidate => candidate.PhotoIds).ToHashSet(StringComparer.Ordinal);
                    await PersistAiFeedbackAsync(context, result.SelectMany(group => group),
                        current => AiDuplicateFeedbackMerger.Merge(current, result, allowedIds), "Find duplicates with AI", clearSelection: true, cancellation.Token);
                    savedChanges = true;
                }
                Status = result.Count == 0 ? "AI found no new duplicate groups." : $"AI marked {result.Count} new duplicate group(s).";
            }
            else
            {
                var rotations = await Task.Run(() => new AiPhotoOrientationWorkflow(orientationDetector, options, diagnostics)
                    .FindRotationsAsync(orientations, LoadImage, prompt, OrientationProgress, cancellation.Token), cancellation.Token);
                await PersistRotations(rotations, cancellation.Token);
                Status = "AI rotation complete.";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(_aiPhotoCancellation, cancellation)) Status = "AI photo action cancelled.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_aiPhotoCancellation, cancellation)) Status = $"Could not complete AI photo action: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_aiPhotoCancellation, cancellation))
            {
                _aiPhotoCancellation = null;
                IsAiPhotoProgressVisible = false;
                ClearLongRunningOperation(kind);
            }
            if (savedChanges && ReferenceEquals(_feedbackSession, session)) _ = SyncFeedbackAsync();
        }
    }

    private async Task PersistAiFeedbackAsync(AiFeedbackSnapshot context, IEnumerable<string> affectedIds,
        Func<ReviewerFeedbackDatabase, ReviewerFeedbackDatabase> update, string description, bool clearSelection, CancellationToken token)
    {
        await _feedbackSyncGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_currentManifest, context.Manifest) || !ReferenceEquals(_feedbackSession, context.Session) ||
                !ReferenceEquals(_feedbackDatabase, context.Database) || (context.RequiresEditableFeedback && !CanModifyFeedback) ||
                JsonSerializer.Serialize(context.Database) != context.Json)
                throw new InvalidOperationException("Album feedback changed during AI analysis. Run the action again.");
            var updated = update(context.Database);
            var undo = BeginFeedbackUndo(description, affectedIds);
            // Finish a complete local write once committing; cancellation applies before this boundary.
            await _reviewerFeedbackService.RestoreLocalDatabaseAsync(context.Session, updated, CancellationToken.None);
            if (!ReferenceEquals(_currentManifest, context.Manifest) || !ReferenceEquals(_feedbackSession, context.Session) ||
                !ReferenceEquals(_feedbackDatabase, context.Database)) throw new OperationCanceledException(token);
            _feedbackDatabase = updated;
            context.Database = updated;
            context.Json = JsonSerializer.Serialize(updated);
            if (clearSelection) ClearBulkPhotoSelection();
            ApplyFeedbackDatabaseToPhotos();
            UpdateCurrentPhotoActionVisibility();
            UpdateBulkPhotoSelectionState();
            CompleteFeedbackUndo(undo);
        }
        finally { _feedbackSyncGate.Release(); }
    }

    private void ClearAiPhotoOperationState()
    {
        CancelAiCriterionGeneration();
        _aiPhotoCancellation?.Cancel();
        _aiPhotoCancellation = null;
        IsAiDuplicateDialogVisible = false;
        IsAiRotationDialogVisible = false;
        IsAiPhotoProgressVisible = false;
        IsAiDuplicateResolutionDialogVisible = false;
        _aiPhotoLongRunningOperationId = null;
    }

    private sealed record AiPhotoSource(string AlbumId, string CacheFileName, string DownloadUrl, int RotationDegrees);
    private sealed class AiFeedbackSnapshot(AlbumManifest manifest, ReviewerFeedbackSession session,
        ReviewerFeedbackDatabase database, string json, bool requiresEditableFeedback)
    {
        public AlbumManifest Manifest { get; } = manifest;
        public ReviewerFeedbackSession Session { get; } = session;
        public ReviewerFeedbackDatabase Database { get; set; } = database;
        public string Json { get; set; } = json;
        public bool RequiresEditableFeedback { get; } = requiresEditableFeedback;
    }
}
