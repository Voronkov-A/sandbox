using Albuminator.Models;
using Albuminator.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Albuminator.Services.Processes;
using System.ComponentModel;
using Albuminator.Services;

namespace Albuminator.Views;

public partial class MainView : UserControl, IDisposable, IProcessInteraction
{
    private readonly NewAlbumViewModel _model;
    private TaskCompletionSource<ProcessDecision>? _dialog;
    private bool _disposed;
    private CancellationTokenSource? _galleryLoad;
    private AlbumGalleryView? _gallery;
    public NewAlbumViewModel ViewModel => _model;
    public event EventHandler? CreationCompleted;

    public MainView() : this(new NewAlbumViewModel()) { }

    public MainView(NewAlbumViewModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = _model;
        _model.Interaction = this;
        _model.ExitRequested += ExitRequested;
        Loaded += async (_, _) =>
        {
            try { await _model.RestoreMostRecentAsync(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { _model.Error = "The saved-process index could not be read. Use Open unfinished album to select its directory."; }
        };
        _model.PropertyChanged += ModelPropertyChanged;
    }

    private void ModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NewAlbumViewModel.IsBusy) or nameof(NewAlbumViewModel.IsEditable)) UpdateRemoveButton();
        if (e.PropertyName == nameof(NewAlbumViewModel.IsBusy) && !_model.IsBusy && _model.CompletedAlbumDirectory is { } directory)
            _ = ShowAlbumAsync(directory);
    }

    private void ExitRequested(object? sender, EventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window) window.Close();
        else (Avalonia.Application.Current as App)?.RequestPauseExit();
    }

    private async void AddPicturesClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add pictures", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Pictures")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp", "*.gif", "*.ico"],
                    MimeTypes = ["image/jpeg", "image/png", "image/webp", "image/bmp", "image/gif", "image/x-icon"]
                }]
            });
            try
            {
                _model.AddPictures(files.Select(file => file.TryGetLocalPath()).OfType<string>());
            }
            finally { foreach (var file in files) file.Dispose(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        { _model.Error = $"Pictures could not be added: {ex.Message}"; }
    }

    private async void BrowseDirectoryClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Choose the parent directory for your album", AllowMultiple = false });
            try
            {
                if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) _model.ParentDirectory = path;
            }
            finally { foreach (var folder in folders) folder.Dispose(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        { _model.Error = $"The directory picker could not be opened: {ex.Message}"; }
    }

    private void PicturesSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateRemoveButton();
    private void UpdateRemoveButton() => RemoveButton.IsEnabled = _model.IsEditable && PictureList.SelectedItems?.Count > 0;

    private void RemovePicturesClick(object? sender, RoutedEventArgs e)
    {
        var selection = PictureList.SelectedItems!;
        var removed = selection.Cast<Picture>().ToArray();
        selection.Clear();
        _model.RemovePictures(removed);
    }

    private async void CreateAlbumClick(object? sender, RoutedEventArgs e)
    {
        await _model.CreateAsync();
        if (_model.CompletedAlbumDirectory is not null) CreationCompleted?.Invoke(this, EventArgs.Empty);
    }

    private async void OpenAlbumClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open album", AllowMultiple = false });
            try { if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) await ShowAlbumAsync(path); }
            finally { foreach (var folder in folders) folder.Dispose(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { _model.Error = ex.Message; }
    }

    public async Task ShowAlbumAsync(string directory)
    {
        if (_disposed) return;
        _galleryLoad?.Cancel();
        var load = _galleryLoad = new CancellationTokenSource();
        AlbumOpenProgress.IsVisible = true;
        MainForm.IsEnabled = false;
        try
        {
            var store = await AlbumGalleryStore.OpenAsync(directory, load.Token);
            if (_disposed || _galleryLoad != load) return;
            _gallery?.Dispose();
            _gallery = new AlbumGalleryView(new AlbumGalleryViewModel(store));
            _gallery.CloseRequested += (_, _) =>
            {
                GalleryHost.Child = null; GalleryHost.IsVisible = false; MainForm.IsVisible = true;
                _gallery?.Dispose(); _gallery = null;
            };
            GalleryHost.Child = _gallery; GalleryHost.IsVisible = true; MainForm.IsVisible = false;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        { if (_galleryLoad == load) _model.Error = "The album could not be opened: " + ex.Message; }
        finally
        {
            if (_galleryLoad == load)
            { _galleryLoad = null; AlbumOpenProgress.IsVisible = false; if (!_disposed) MainForm.IsEnabled = true; }
            load.Dispose();
        }
    }

    private void PauseCreationClick(object? sender, RoutedEventArgs e) => _model.PauseCreation();

    private async void CancelCreationClick(object? sender, RoutedEventArgs e)
    {
        try { if (await ConfirmCancellationAsync(CancellationToken.None)) await _model.CancelCreationAsync(); }
        catch (OperationCanceledException) { } // The view may close while its confirmation is open.
    }

    private async void OpenProcessClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { Title = "Open an unfinished album", AllowMultiple = false });
            try
            {
                if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) await _model.LoadPendingAsync(path);
            }
            finally { foreach (var folder in folders) folder.Dispose(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        { _model.Error = ex.Message; }
    }

    public async Task<ProcessDecision> AskAsync(ProcessPrompt prompt, CancellationToken cancellationToken)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return await Dispatcher.UIThread.InvokeAsync(() => AskAsync(prompt, cancellationToken));
        while (true)
        {
            var decision = await ShowMessageAsync(prompt.Title, prompt.Message, prompt.ContinueText, prompt.StopText, cancellationToken,
                showCancel: prompt.Kind == ProcessPromptKind.Credits);
            if (decision != ProcessDecision.Cancel) return decision;
            if (await ConfirmCancellationAsync(cancellationToken)) return ProcessDecision.Cancel;
        }
    }

    private async Task<bool> ConfirmCancellationAsync(CancellationToken cancellationToken) => await ShowMessageAsync(
        "Cancel album creation?", "This will discard the saved process, try to cancel pending AI jobs, and delete the unfinished album directory. " +
        "The source pictures will be kept. Charges already incurred cannot be rolled back.",
        "Yes, cancel creation", "Keep working", cancellationToken) == ProcessDecision.Continue;

    private async Task<ProcessDecision> ShowMessageAsync(string title, string message, string continueText, string stopText,
        CancellationToken cancellationToken, bool showCancel = false)
    {
        if (_dialog is not null) throw new InvalidOperationException("A process dialog is already open.");
        var dialog = _dialog = new TaskCompletionSource<ProcessDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        ProcessDialogTitle.Text = title; ProcessDialogMessage.Text = message;
        ProcessDialogContinue.Content = continueText; ProcessDialogStop.Content = stopText;
        ProcessDialogCancel.IsVisible = showCancel;
        MainForm.IsEnabled = false; ProcessDialogOverlay.IsVisible = true;
        ProcessDialogStop.Focus();
        try { return await dialog.Task.WaitAsync(cancellationToken); }
        finally
        {
            if (_dialog == dialog)
            { _dialog = null; ProcessDialogOverlay.IsVisible = false; MainForm.IsEnabled = true; }
        }
    }

    private void DialogContinueClick(object? sender, RoutedEventArgs e) => _dialog?.TrySetResult(ProcessDecision.Continue);
    private void DialogStopClick(object? sender, RoutedEventArgs e) => _dialog?.TrySetResult(ProcessDecision.Pause);
    private void DialogCancelClick(object? sender, RoutedEventArgs e) => _dialog?.TrySetResult(ProcessDecision.Cancel);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _galleryLoad?.Cancel();
        GalleryHost.Child = null; _gallery?.Dispose(); _gallery = null;
        _model.PauseCreation();
        _dialog?.TrySetCanceled();
        _model.PropertyChanged -= ModelPropertyChanged;
        _model.ExitRequested -= ExitRequested;
        if (ReferenceEquals(_model.Interaction, this)) _model.Interaction = null;
        PictureList.ReleaseResources();
    }
}
