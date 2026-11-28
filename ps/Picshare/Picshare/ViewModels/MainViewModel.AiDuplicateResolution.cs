using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAiDuplicateResolutionDialogVisible;
    [ObservableProperty] private string _aiDuplicateResolutionPrompt = "";
    [ObservableProperty] private int _aiDuplicateResolutionBatchSize = 50;
    private int? _aiDuplicateResolutionBatchSizePreference;
    private bool _isLoadingAiResolutionPreferences;
    private ObservableCollection<AiPhotoSelectionCriterionViewModel>? _aiDuplicateResolutionCriteria;

    public ObservableCollection<AiPhotoSelectionCriterionViewModel> AiDuplicateResolutionCriteria =>
        _aiDuplicateResolutionCriteria ??= CreateAiResolutionCriteria([]);

    public bool CanResolveAiDuplicates => CanModifyFeedback && CanRunAiPhotoAction &&
        GetAiResolutionGroups().Any(group => group.PhotoIds.Count >= 2 && string.IsNullOrWhiteSpace(group.BestPhotoId));
    public bool CanStartAiDuplicateResolution => CanResolveAiDuplicates && AiDuplicateResolutionBatchSize is >= 2 and <= 100;

    private IReadOnlyList<AiDuplicateResolutionGroup> GetAiResolutionGroups()
    {
        if (Photos is null || _duplicateGroupsById is null) return [];
        var selectedGroups = GetSelectedPhotos().Select(photo => photo.DuplicateGroupId)
            .Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
        var groups = new List<AiDuplicateResolutionGroup>();
        foreach (var id in Photos.Select(photo => photo.DuplicateGroupId).Where(selectedGroups.Contains).Distinct(StringComparer.Ordinal))
        {
            if (!_duplicateGroupsById.TryGetValue(id, out var members) || members.Any(photo => photo.IsFrozen)) continue;
            var memberIds = members.Select(photo => photo.PhotoId).ToHashSet(StringComparer.Ordinal);
            var orderedIds = Photos.Where(photo => memberIds.Contains(photo.PhotoId)).Select(photo => photo.PhotoId).ToArray();
            var best = _feedbackDatabase?.DuplicateGroups.FirstOrDefault(group => group.Id == id)?.BestPhotoId;
            if (string.IsNullOrWhiteSpace(best)) best = members.FirstOrDefault(photo => photo.IsBestInDuplicateGroup)?.PhotoId;
            groups.Add(new(id, orderedIds, best));
        }
        return groups;
    }

    private void LoadAiResolutionPreferences(LocalUserSettings settings, int configuredBatchSize)
    {
        _isLoadingAiResolutionPreferences = true;
        try
        {
            _aiDuplicateResolutionBatchSizePreference = settings.AiDuplicateResolutionBatchSize is >= 2 and <= 100
                ? settings.AiDuplicateResolutionBatchSize : null;
            AiDuplicateResolutionBatchSize = _aiDuplicateResolutionBatchSizePreference ?? Math.Clamp(configuredBatchSize, 2, 100);
            if (_aiDuplicateResolutionCriteria is { } previous)
                foreach (var item in previous) item.PropertyChanged -= AiResolutionCriterionChanged;
            _aiDuplicateResolutionCriteria = CreateAiResolutionCriteria(settings.AiDuplicateResolutionDisabledCriteria ?? [],
                settings.AiDuplicateResolutionCustomCriteria);
        }
        finally { _isLoadingAiResolutionPreferences = false; }
        OnPropertyChanged(nameof(AiDuplicateResolutionCriteria));
    }

    private ObservableCollection<AiPhotoSelectionCriterionViewModel> CreateAiResolutionCriteria(IReadOnlyList<string> disabled,
        IReadOnlyList<AiPhotoSelectionCriterion>? customCriteria = null)
    {
        var ids = disabled.ToHashSet(StringComparer.Ordinal);
        var items = new ObservableCollection<AiPhotoSelectionCriterionViewModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var criterion in AiPhotoSelectionCriterion.All)
        {
            var item = new AiPhotoSelectionCriterionViewModel(criterion, !ids.Contains(criterion.Id));
            item.PropertyChanged += AiResolutionCriterionChanged;
            items.Add(item);
        }
        foreach (var criterion in customCriteria ?? [])
        {
            if (!AiPhotoSelectionCriterion.IsValidCustom(criterion) || !seen.Add(criterion.Id)) continue;
            var normalized = criterion with { Name = criterion.Name.Trim(), Description = criterion.Description.Trim() };
            var item = new AiPhotoSelectionCriterionViewModel(normalized, !ids.Contains(criterion.Id),
                isCustom: true, remove: RemoveAiResolutionCriterion);
            item.PropertyChanged += AiResolutionCriterionChanged;
            items.Add(item);
        }
        return items;
    }

    private IReadOnlyList<AiPhotoSelectionCriterion> GetCustomAiResolutionCriteria() =>
        AiDuplicateResolutionCriteria.Where(item => item.IsCustom).Select(item => item.Criterion).ToArray();

    private void AiResolutionCriterionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiPhotoSelectionCriterionViewModel.IsSelected)) PersistAiResolutionPreferences();
    }

    private void PersistAiResolutionPreferences()
    {
        if (_isLoadingLocalUserSettings || _isLoadingAiResolutionPreferences || _localUserSettingsStore is null) return;
        var settings = _localUserSettingsStore.Load();
        settings.AiDuplicateResolutionBatchSize = _aiDuplicateResolutionBatchSizePreference;
        settings.AiDuplicateResolutionDisabledCriteria = AiDuplicateResolutionCriteria.Where(item => !item.IsSelected).Select(item => item.Id).ToList();
        settings.AiDuplicateResolutionCustomCriteria = GetCustomAiResolutionCriteria().ToList();
        _localUserSettingsStore.Save(settings);
    }

    partial void OnAiDuplicateResolutionBatchSizeChanged(int value)
    {
        OnPropertyChanged(nameof(CanStartAiDuplicateResolution));
        ResolveAiDuplicatesCommand.NotifyCanExecuteChanged();
        if (_isLoadingAiResolutionPreferences || value is < 2 or > 100) return;
        _aiDuplicateResolutionBatchSizePreference = value;
        PersistAiResolutionPreferences();
    }

    [RelayCommand(CanExecute = nameof(CanResolveAiDuplicates))]
    private void OpenAiDuplicateResolutionDialog()
    {
        if (!CanResolveAiDuplicates) return;
        if (AiDuplicateResolutionBatchSize is < 2 or > 100)
            AiDuplicateResolutionBatchSize = Math.Clamp(_settingsProvider?.Ai.BatchSize ?? 50, 2, 100);
        AiDuplicateResolutionPrompt = "";
        AiResolutionCriterionPrompt = "";
        AiResolutionCriterionError = "";
        IsAiDuplicateResolutionDialogVisible = true;
    }

    [RelayCommand] private void CancelAiDuplicateResolutionDialog() => IsAiDuplicateResolutionDialogVisible = false;

    partial void OnIsAiDuplicateResolutionDialogVisibleChanged(bool value)
    {
        if (!value) CancelAiCriterionGeneration();
        GenerateAiResolutionCriterionCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanStartAiDuplicateResolution))]
    private async Task ResolveAiDuplicatesAsync()
    {
        if (!CanStartAiDuplicateResolution || _feedbackSession is not { } session || _feedbackDatabase is not { } database ||
            _currentManifest is not { } manifest) return;
        var groups = GetAiResolutionGroups();
        var pending = groups.Where(group => group.PhotoIds.Count >= 2 && string.IsNullOrWhiteSpace(group.BestPhotoId)).ToArray();
        var ids = pending.SelectMany(group => group.PhotoIds).ToHashSet(StringComparer.Ordinal);
        var sources = Photos.Where(photo => ids.Contains(photo.PhotoId)).ToDictionary(photo => photo.PhotoId,
            photo => new AiPhotoSource(photo.AlbumId, GetFullPhotoCacheFileName(photo), photo.DownloadUrl, photo.RotationDegrees), StringComparer.Ordinal);
        var criteria = AiDuplicateResolutionCriteria.Where(item => item.IsSelected).Select(item => item.Id).ToArray();
        var customCriteria = GetCustomAiResolutionCriteria();
        var prompt = AiDuplicateResolutionPrompt;
        var batchSize = AiDuplicateResolutionBatchSize;
        _aiDuplicateResolutionBatchSizePreference = batchSize;
        var context = new AiFeedbackSnapshot(manifest, session, database, JsonSerializer.Serialize(database), requiresEditableFeedback: true);
        const LongRunningOperationKind kind = LongRunningOperationKind.AiDuplicateResolution;
        using var cancellation = new CancellationTokenSource();
        _aiPhotoCancellation = cancellation;
        IsAiDuplicateResolutionDialogVisible = false;
        IsAiPhotoProgressVisible = true;
        AiPhotoProgressTitle = "Resolving duplicates with AI";
        AiPhotoProgressMessage = "Preparing selected duplicate groups...";
        AiPhotoProgressValue = 0;
        AiPhotoProgressMaximum = 1;
        var savedChanges = false;
        try
        {
            PersistAiResolutionPreferences();
            var settings = _settingsProvider.Ai;
            if (string.IsNullOrWhiteSpace(settings.ApiKey))
                throw new InvalidOperationException("Configure ai.apiKey in picshare.settings.json before using AI photo actions.");
            var options = new AiDuplicateOptions(batchSize, settings.MaxImageDimension ?? 512);
            options.Validate();
            var diagnostics = new AiDuplicateDiagnostics(DiagnosticLogging.Current, "AI.ResolveDuplicates");
            var selector = new OpenAiBestPhotoSelector(AiHttpClient, settings.ApiKey, settings.Model ?? "gpt-6-luna", diagnostics, customCriteria);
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

            async Task SaveGroup(AiResolvedDuplicateGroup result, CancellationToken token)
            {
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var group = pending.Single(group => group.GroupId == result.GroupId);
                    await PersistAiFeedbackAsync(context, group.PhotoIds,
                        current => AiDuplicateResolutionFeedbackMerger.MarkBest(current, group, result.BestPhotoId),
                        "Resolve duplicates with AI", clearSelection: false, token);
                    savedChanges = true;
                });
            }

            void ReportProgress(AiDuplicateResolutionProgress progress) => Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(_aiPhotoCancellation, cancellation) || cancellation.IsCancellationRequested) return;
                AiPhotoProgressMaximum = Math.Max(1, progress.TotalBatches);
                AiPhotoProgressValue = progress.CompletedBatches;
                AiPhotoProgressMessage = $"Group {progress.Group} of {progress.GroupCount}, batch {progress.Batch}";
                UpdateLongRunningOperation(_aiPhotoLongRunningOperationId, kind, AiPhotoProgressTitle,
                    AiPhotoProgressMessage, AiPhotoProgressValue, AiPhotoProgressMaximum);
            }, DispatcherPriority.Background);

            var resolved = await Task.Run(() => new AiDuplicateResolutionWorkflow(selector, options, diagnostics, customCriteria: customCriteria)
                .ResolveAsync(groups, LoadImage, criteria, prompt, SaveGroup, ReportProgress, cancellation.Token), cancellation.Token);
            if (ReferenceEquals(_aiPhotoCancellation, cancellation)) Status = $"AI resolved {resolved.Count} duplicate group(s).";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(_aiPhotoCancellation, cancellation)) Status = "AI duplicate resolution cancelled. Completed groups were saved.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_aiPhotoCancellation, cancellation)) Status = $"Could not resolve duplicates with AI: {ex.Message}";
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
}
