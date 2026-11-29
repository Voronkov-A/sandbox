using System.ComponentModel;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace Albuminator.Views;

public partial class PhotoViewer : UserControl, IDisposable
{
    private readonly AlbumGalleryViewModel _model;
    private ViewerImage? _fit;
    private ViewerImage? _full;
    private CancellationTokenSource? _fitLoad;
    private CancellationTokenSource? _fullLoad;
    private string? _loadedId;
    private double _zoom = 1;
    private Vector _pan;
    private Size _fitted;
    private bool _settingSlider;
    private bool _fullAttempted;
    private bool _disposed;
    private bool _actionsVisible = true;
    private Point? _dragStart;
    private Vector _dragPan;
    private Vector _swipeDelta;
    private bool _dragged;
    private bool _swiping;
    private bool _mouseInput;
    private static bool Mobile => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    public PhotoViewer() : this(new AlbumGalleryViewModel()) { }

    public PhotoViewer(AlbumGalleryViewModel model)
    {
        _model = model; InitializeComponent();
        _model.ViewerChanged += ViewerChanged; _model.PropertyChanged += ModelChanged;
        Strip.PhotoOpened += model.Open;
        Viewport.SizeChanged += (_, _) => { if (IsVisible && _model.CurrentPhoto is not null) { ResetZoom(); LoadFit(); } };
        Zoom.IsVisible = !Mobile;
        Zoom.ValueChanged += (_, _) => { if (!_settingSlider) SetZoom(Zoom.Value, new Point(Viewport.Bounds.Width / 2, Viewport.Bounds.Height / 2)); };
        Viewport.PointerWheelChanged += Wheel;
        Viewport.PointerPressed += Pressed; Viewport.PointerMoved += Moved; Viewport.PointerReleased += Released;
        Viewport.PointerCaptureLost += (_, _) => { _dragStart = null; CancelSwipe(); };
        ConfigureTouch();
        KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: _model.CloseViewer(); break;
                case Key.Left: _model.Navigate(-1); break;
                case Key.Right: _model.Navigate(1); break;
                case Key.Add: case Key.OemPlus: SetZoom(_zoom * 1.25, Center); break;
                case Key.Subtract: case Key.OemMinus: SetZoom(_zoom / 1.25, Center); break;
                case Key.D0: SetZoom(1, Center); break;
                default: return;
            }
            e.Handled = true;
        };
    }
    private Point Center => new(Viewport.Bounds.Width / 2, Viewport.Bounds.Height / 2);
    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AlbumGalleryViewModel.IsSaving)) UpdateActions();
        if (e.PropertyName == nameof(AlbumGalleryViewModel.Error) && _model.Error.Length > 0) ShowError(_model.Error);
    }
    private void ViewerChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        var photo = _model.CurrentPhoto;
        IsVisible = photo is not null;
        MenuButton.Flyout?.Hide();
        CancelSwipe(); _dragStart = null;
        _pinching = false;
        if (photo is null) { ReleaseImages(); Strip.ItemsSource = null; _loadedId = null; return; }
        PhotoId.Text = photo.ImageId;
        var item = _model.CurrentItem!;
        Strip.BestId = item.Best.Id; Strip.CurrentId = photo.Id;
        Strip.ItemsSource = item.Photos;
        StripPanel.IsVisible = item.Photos.Length > 1;
        UpdateActions();
        if (_loadedId != photo.Id)
        {
            _loadedId = photo.Id; ReleaseImages(); ResetZoom();
            _actionsVisible = true; Overlays.IsVisible = true; ErrorPanel.IsVisible = false;
            LoadFit();
        }
        Dispatcher.UIThread.Post(() => { if (!_disposed && IsVisible) { Strip.RevealCurrent(); Focus(); } }, DispatcherPriority.Loaded);
    }
    private void UpdateActions()
    {
        var item = _model.CurrentItem;
        BestButton.IsEnabled = !_model.IsSaving && item?.Photos.Length > 1 && item.Best.Id != _model.CurrentPhoto?.Id;
        DetachButton.IsEnabled = !_model.IsSaving && item?.Photos.Length > 1;
        var index = Array.FindIndex(_model.VisibleItems, value => value.Id == item?.Id);
        PreviousButton.IsEnabled = index > 0; NextButton.IsEnabled = index >= 0 && index < _model.VisibleItems.Length - 1;
    }
    private void LoadFit()
    {
        if (_disposed || _model.CurrentPhoto is not { } photo || Viewport.Bounds.Width <= 0 || Viewport.Bounds.Height <= 0) return;
        ReleaseImages();
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var viewport = new PixelSize(Math.Max(1, (int)Math.Ceiling(Viewport.Bounds.Width * scaling)), Math.Max(1, (int)Math.Ceiling(Viewport.Bounds.Height * scaling)));
        _fitLoad = new CancellationTokenSource(); _ = LoadFitAsync(photo, viewport, _fitLoad);
    }
    private async Task LoadFitAsync(GalleryPhoto photo, PixelSize viewport, CancellationTokenSource load)
    {
        try
        {
            var image = await ViewerImageDecoder.LoadAsync(photo.Path, viewport, photo.Analysis.RelativeRotation, false, load.Token);
            if (_fitLoad != load || _disposed || !IsVisible) { image.Dispose(); return; }
            _fit = image; Picture.Source = image.Bitmap;
            Picture.RenderTransform = new MatrixTransform(ViewerGeometry.DisplayMatrix(image.Orientation, photo.Analysis.RelativeRotation));
            ApplyGeometry();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { if (_fitLoad == load) ShowError("Picture unavailable: " + ex.Message); }
        finally { if (_fitLoad == load) _fitLoad = null; load.Dispose(); }
    }
    private async Task LoadFullAsync(GalleryPhoto photo, CancellationTokenSource load)
    {
        try
        {
            var image = await ViewerImageDecoder.LoadAsync(photo.Path, default, photo.Analysis.RelativeRotation, true, load.Token);
            if (_fullLoad != load || _disposed || _zoom <= 1 || !IsVisible) { image.Dispose(); return; }
            _full = image; Picture.Source = image.Bitmap; // Geometry uses original dimensions, never decode size.
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { if (_fullLoad == load) ShowError("Full resolution unavailable: " + ex.Message); }
        finally { if (_fullLoad == load) _fullLoad = null; load.Dispose(); }
    }
    private void SetZoom(double zoom, Point anchor)
    {
        if (_fit is null || !double.IsFinite(zoom)) return;
        zoom = Math.Clamp(zoom, 1, 8);
        if (zoom > 1) CancelSwipe();
        _pan = ViewerGeometry.AnchoredPan(_pan, anchor, Viewport.Bounds.Size, _zoom, zoom); _zoom = zoom;
        if (_zoom <= 1) { _pan = default; ReleaseFull(); }
        else EnsureFullResolution();
        ApplyGeometry();
    }
    private void EnsureFullResolution()
    {
        if (_fullAttempted || _fit is null || _fit.Bitmap.PixelSize == _fit.OriginalSize || _model.CurrentPhoto is not { } photo) return;
        _fullAttempted = true; _fullLoad = new CancellationTokenSource(); _ = LoadFullAsync(photo, _fullLoad);
    }
    private void ResetZoom() { _zoom = 1; _pan = default; CancelSwipe(); ReleaseFull(); ApplyGeometry(); }
    private void ApplyGeometry()
    {
        _settingSlider = true; Zoom.Value = _zoom; _settingSlider = false;
        if (_fit is null || _model.CurrentPhoto is null) return;
        var original = _fit.OriginalSize;
        var swap = ViewerGeometry.DisplayMatrix(_fit.Orientation, _model.CurrentPhoto.Analysis.RelativeRotation).M11 == 0;
        var displayWidth = swap ? original.Height : original.Width;
        var displayHeight = swap ? original.Width : original.Height;
        var fit = Math.Min(Viewport.Bounds.Width / displayWidth, Viewport.Bounds.Height / displayHeight);
        _fitted = new Size(displayWidth * fit, displayHeight * fit);
        _pan = ViewerGeometry.ClampPan(_pan, Viewport.Bounds.Size, _fitted, _zoom);
        Picture.Width = original.Width * fit * _zoom; Picture.Height = original.Height * fit * _zoom;
        Canvas.SetLeft(Picture, (Viewport.Bounds.Width - Picture.Width) / 2 + _pan.X);
        Canvas.SetTop(Picture, (Viewport.Bounds.Height - Picture.Height) / 2 + _pan.Y);
    }
    private void Wheel(object? sender, PointerWheelEventArgs e)
    {
        if (Mobile) return;
        SetZoom(_zoom * Math.Pow(1.2, e.Delta.Y), e.GetPosition(Viewport)); e.Handled = true;
    }
    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        _mouseInput = e.Pointer.Type == PointerType.Mouse;
        if (!_mouseInput || !e.GetCurrentPoint(Viewport).Properties.IsLeftButtonPressed) return;
        _dragStart = e.GetPosition(Viewport); _dragPan = _pan; _dragged = false;
        if (_zoom <= 1) BeginSwipe(_dragStart.Value);
        e.Pointer.Capture(Viewport); e.Handled = true;
    }
    private void Moved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || _dragStart is not { } start) return;
        Vector delta = e.GetPosition(Viewport) - start;
        _dragged |= delta.Length >= 6;
        if (_zoom > 1) { _pan = _dragPan + delta; ApplyGeometry(); }
        else UpdateSwipe(delta);
        e.Handled = true;
    }
    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || _dragStart is not { } start) return;
        Vector delta = e.GetPosition(Viewport) - start;
        _dragged |= delta.Length >= 6;
        if (_zoom <= 1) UpdateSwipe(delta);
        var navigate = _swiping ? ViewerGeometry.Swipe(_swipeDelta) : 0;
        _dragStart = null; CancelSwipe(); e.Pointer.Capture(null);
        if (navigate != 0) _model.Navigate(navigate);
        else if (!_dragged) ToggleActions();
        e.Handled = true;
    }
    private void ToggleActions() { _actionsVisible = !_actionsVisible; Overlays.IsVisible = _actionsVisible; MenuButton.Flyout?.Hide(); }
    private void BeginSwipe(Point origin)
    {
        CancelSwipe(); if (_zoom > 1 || _fit is null) return;
        _swiping = true; Canvas.SetLeft(SwipeCircle, origin.X - 72); Canvas.SetTop(SwipeCircle, origin.Y - 72);
    }
    private void UpdateSwipe(Vector delta)
    {
        if (!_swiping) return; _swipeDelta = delta; SwipeLayer.IsVisible = delta.Length >= 6;
        var direction = ViewerGeometry.Swipe(delta);
        SwipeNext.Background = direction == 1 ? Brushes.LightBlue : Brushes.Transparent;
        SwipePrevious.Background = direction == -1 ? Brushes.LightBlue : Brushes.Transparent;
    }
    private void CompleteSwipe()
    {
        var direction = _swiping ? ViewerGeometry.Swipe(_swipeDelta) : 0; CancelSwipe();
        if (direction != 0) _model.Navigate(direction);
    }
    private void CancelSwipe() { _swiping = false; _swipeDelta = default; SwipeLayer.IsVisible = false; }
    private void ShowError(string message) { ViewerError.Text = message; ErrorPanel.IsVisible = true; }
    private void ReleaseFull()
    {
        var load = _fullLoad; _fullLoad = null; load?.Cancel();
        if (_fit is not null) Picture.Source = _fit.Bitmap;
        _full?.Dispose(); _full = null; _fullAttempted = false;
    }
    private void ReleaseImages()
    {
        var load = _fitLoad; _fitLoad = null; load?.Cancel();
        ReleaseFull(); Picture.Source = null; _fit?.Dispose(); _fit = null;
    }
    private void CloseClick(object? sender, RoutedEventArgs e) => _model.CloseViewer();
    private void PreviousClick(object? sender, RoutedEventArgs e) => _model.Navigate(-1);
    private void NextClick(object? sender, RoutedEventArgs e) => _model.Navigate(1);
    private void StripPreviousClick(object? sender, RoutedEventArgs e) => Strip.Scroll(-Math.Max(94, Strip.Bounds.Width * .8));
    private void StripNextClick(object? sender, RoutedEventArgs e) => Strip.Scroll(Math.Max(94, Strip.Bounds.Width * .8));
    private async void BestClick(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); await _model.EditCurrentGroupAsync(true); }
    private async void DetachClick(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); await _model.EditCurrentGroupAsync(false); }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _model.ViewerChanged -= ViewerChanged; _model.PropertyChanged -= ModelChanged; Strip.PhotoOpened -= _model.Open;
        CancelSwipe(); ReleaseImages(); Strip.ItemsSource = null; Strip.Dispose();
    }
}
