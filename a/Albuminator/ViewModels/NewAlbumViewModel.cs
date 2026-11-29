using Albuminator.Collections;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.Processes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Albuminator.ViewModels;

public partial class NewAlbumViewModel : ObservableObject
{
    private readonly AlbumCreator _creator;
    private readonly ProcessRegistry? _registry;
    private readonly HashSet<string> _paths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private ProcessControl? _control;
    private Task? _running;
    public IProcessInteraction? Interaction { get; set; }
    public event EventHandler? ExitRequested;

    public NewAlbumViewModel(AlbumCreator? creator = null, ProcessRegistry? registry = null)
    { _creator = creator ?? new AlbumCreator(); _registry = registry; }

    [ObservableProperty] private string _albumName = "";
    [ObservableProperty] private string _imagePrefix = "img_";
    [ObservableProperty] private string _parentDirectory = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isStopping;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string? _resumeDirectory;
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _isProgressIndeterminate = true;
    [ObservableProperty] private string _spendingStatus = "";
    [ObservableProperty] private string? _completedAlbumDirectory;

    public BatchObservableCollection<Picture> Pictures { get; } = [];
    public string PictureCount => $"{Pictures.Count:N0} picture{(Pictures.Count == 1 ? "" : "s")}";
    public bool HasNoPictures => Pictures.Count == 0;
    public bool IsEditable => !IsBusy && ResumeDirectory is null;
    public bool HasError => Error.Length > 0;
    public bool HasStatus => Status.Length > 0;
    public bool HasSpending => SpendingStatus.Length > 0;
    public bool HasSavedProcess => ResumeDirectory is not null;
    public bool IsNewProject => ResumeDirectory is null;
    public bool CanResume => !IsBusy && ResumeDirectory is not null;
    public bool CanPause => IsBusy && !IsStopping && _control is not null;
    public bool CanCancel => (IsBusy || HasSavedProcess) && !IsStopping;
    public string Heading => HasSavedProcess ? "Album creation" : "New album";
    public string NameError => AlbumName.Length == 0 ? "" : AlbumCreator.ValidateName(AlbumName) ?? "";
    public bool HasNameError => NameError.Length > 0;
    public string PrefixError => AlbumImageImporter.ValidatePrefix(ImagePrefix) ?? "";
    public bool HasPrefixError => PrefixError.Length > 0;
    public bool CanCreate => IsEditable && AlbumCreator.ValidateName(AlbumName) is null && !HasPrefixError && !string.IsNullOrWhiteSpace(ParentDirectory);
    public string Destination => HasSavedProcess ? ResumeDirectory! : AlbumCreator.ValidateName(AlbumName) is null && !string.IsNullOrWhiteSpace(ParentDirectory)
        ? Path.Combine(ParentDirectory, AlbumName) : "Choose a name and parent directory to see the album location.";

    public void AddPictures(IEnumerable<string> paths)
    {
        if (!IsEditable) return;
        Pictures.AddRange(paths.Select(Path.GetFullPath).Where(_paths.Add).Select(path => new Picture(path)).ToArray());
        PicturesChanged();
    }
    public void RemovePictures(IEnumerable<Picture> pictures)
    {
        if (!IsEditable) return;
        var removed = pictures.ToArray();
        foreach (var picture in removed) _paths.Remove(picture.Path);
        Pictures.RemoveRange(removed);
        PicturesChanged();
    }

    public Task CreateAsync()
    {
        if (IsBusy) return Task.CompletedTask;
        _running = RunAsync();
        return _running;
    }

    private async Task RunAsync()
    {
        Error = ""; Status = ""; CompletedAlbumDirectory = null;
        if (!HasSavedProcess && AlbumCreator.ValidateName(AlbumName) is { } error) { Error = error; return; }
        if (!HasSavedProcess && AlbumImageImporter.ValidatePrefix(ImagePrefix) is { } prefixError) { Error = prefixError; return; }
        if (!HasSavedProcess && string.IsNullOrWhiteSpace(ParentDirectory)) { Error = "Choose a parent directory."; return; }
        using var control = new ProcessControl();
        _control = control; IsStopping = false; IsBusy = true; IsProgressIndeterminate = true;
        Status = HasSavedProcess ? "Resuming saved album creation…" : "Creating album…";
        var exit = false;
        string? started = ResumeDirectory;
        var execution = new ProcessExecution
        {
            Control = control, Interaction = Interaction ?? new ProcessExecution().Interaction,
            Progress = new Progress<OperationProgress>(progress =>
            {
                if (_control != control || IsStopping) return;
                Status = progress.Message;
                IsProgressIndeterminate = progress.Percent is null;
                ProgressValue = progress.Percent ?? ProgressValue;
                if (progress.ImagePaths is { } paths)
                {
                    _paths.Clear(); Pictures.Clear();
                    Pictures.AddRange(paths.Select(path => new Picture(path)));
                    foreach (var path in paths) _paths.Add(path);
                    PicturesChanged();
                }
                SpendingStatus = $"Estimated spent: ${progress.EstimatedSpentUsd:0.0000}  ·  Project total: ${progress.ProjectTotalUsd:0.0000}  ·  Queued estimate: ${progress.PendingCostUsd:0.0000}";
            }),
            Started = async path =>
            {
                started = path;
                if (_registry is not null) await _registry.SetAsync(path);
            }
        };
        try
        {
            var messages = new Progress<string>(message => { if (_control == control && !IsStopping) Status = message; });
            var result = ResumeDirectory is { } resume
                ? await _creator.ResumeAsync(resume, messages, CancellationToken.None, execution)
                : await _creator.CreateWithResultAsync(ParentDirectory, AlbumName, Pictures.ToArray(), messages, CancellationToken.None, execution, ImagePrefix);
            ResumeDirectory = null; ProgressValue = 100; IsProgressIndeterminate = false;
            Status = $"Album created at {result.Path}" + (result.Warning is null ? "" : $". {result.Warning}");
            if (_registry is not null) await _registry.ClearAsync(result.Path);
            CompletedAlbumDirectory = result.Path;
        }
        catch (ProcessPausedException ex)
        {
            ResumeDirectory = ex.AlbumDirectory;
            Status = "Progress saved. Closing Albuminator; resume this album when you restart.";
            exit = true;
        }
        catch (OperationCanceledException)
        {
            ResumeDirectory = null; Status = "Album creation canceled and its saved process removed.";
            if (started is not null && _registry is not null) await _registry.ClearAsync(started);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException or PhotoAnalysisException or HttpRequestException or System.Text.Json.JsonException)
        {
            Error = ex is HttpRequestException ? "Could not contact OpenAI. Check your connection and resume saved progress." : ex.Message;
            if (started is not null)
            {
                ResumeDirectory = started;
                Status = "Progress is saved. Choose Resume to continue from the last checkpoint.";
            }
        }
        finally { _control = null; IsStopping = false; IsBusy = false; }
        if (exit) ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    public void PauseCreation()
    {
        if (_control is null || IsStopping) return;
        IsStopping = true; Status = "Saving progress before closing…"; _control.Pause();
    }

    public void CancelCreation() { if (_control is not null) { IsStopping = true; _control.Cancel(); } }

    // The view confirms the destructive action before calling this method.
    public async Task CancelCreationAsync()
    {
        if (IsBusy) { CancelCreation(); if (_running is not null) await _running; return; }
        if (ResumeDirectory is not { } path) return;
        IsStopping = true; IsBusy = true; Status = "Canceling saved creation…";
        try
        {
            await _creator.CancelSavedAsync(path);
            if (_registry is not null) await _registry.ClearAsync(path);
            ResumeDirectory = null; Status = "Album creation canceled and its saved process removed.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Error = ex.Message; }
        finally { IsStopping = false; IsBusy = false; }
    }

    public async Task LoadPendingAsync(string albumDirectory)
    {
        if (IsBusy) return;
        var checkpoint = await Task.Run(() => _creator.InspectAsync(albumDirectory));
        AlbumName = Path.GetFileName(checkpoint.AlbumDirectory);
        ImagePrefix = checkpoint.ImagePrefix;
        ParentDirectory = Path.GetDirectoryName(checkpoint.AlbumDirectory)!;
        _paths.Clear(); Pictures.Clear();
        Pictures.AddRange(checkpoint.Sources.Select(source => new Picture(source.Path)));
        foreach (var picture in Pictures) _paths.Add(picture.Path);
        ResumeDirectory = checkpoint.AlbumDirectory; PicturesChanged();
        Status = "Saved album creation found. Choose Resume to continue, or Cancel to discard it.";
        var project = await new CheckpointStore(checkpoint.AlbumDirectory).ReadAsync<AlbumProject>("project.json");
        if (project is not null) SpendingStatus = $"Estimated project spending: ${project.EstimatedSpentUsd:0.0000}  ·  Queued estimate: ${project.PendingCostUsd:0.0000}";
    }

    public async Task RestoreMostRecentAsync()
    {
        if (_registry is null || IsBusy || HasSavedProcess) return;
        var path = await _registry.ReadAsync();
        if (path is null) return;
        try { await LoadPendingAsync(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            var completed = false;
            try { completed = (await new CheckpointStore(path).ReadAsync<AlbumProject>("project.json"))?.Status == "complete"; }
            catch (Exception readError) when (readError is IOException or System.Text.Json.JsonException) { }
            if (completed || !Directory.Exists(path) || !File.Exists(Path.Combine(path, "process", "operation.json"))) await _registry.ClearAsync(path);
            else Error = "Saved progress is currently in use or could not be opened. Try Resume after the other operation finishes.";
        }
    }

    partial void OnAlbumNameChanged(string value) => FormChanged();
    partial void OnImagePrefixChanged(string value)
    {
        FormChanged(); OnPropertyChanged(nameof(PrefixError)); OnPropertyChanged(nameof(HasPrefixError));
    }
    partial void OnParentDirectoryChanged(string value) => FormChanged();
    partial void OnIsBusyChanged(bool value) => StateChanged();
    partial void OnIsStoppingChanged(bool value) => StateChanged();
    partial void OnResumeDirectoryChanged(string? value)
    {
        StateChanged(); OnPropertyChanged(nameof(Destination)); OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(HasSavedProcess)); OnPropertyChanged(nameof(IsNewProject));
    }
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnSpendingStatusChanged(string value) => OnPropertyChanged(nameof(HasSpending));
    private void StateChanged()
    {
        OnPropertyChanged(nameof(IsEditable)); OnPropertyChanged(nameof(CanCreate)); OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanPause)); OnPropertyChanged(nameof(CanCancel));
    }
    private void PicturesChanged() { OnPropertyChanged(nameof(PictureCount)); OnPropertyChanged(nameof(HasNoPictures)); }
    private void FormChanged()
    {
        Error = ""; OnPropertyChanged(nameof(NameError)); OnPropertyChanged(nameof(HasNameError));
        OnPropertyChanged(nameof(CanCreate)); OnPropertyChanged(nameof(Destination));
    }
}
