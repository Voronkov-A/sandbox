using Albuminator.Models;
using Albuminator.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Albuminator.Controls;

public sealed class PhotoStrip : ItemsControl, IDisposable
{
    private readonly ThumbnailService _thumbnails = new(maximumSide: 192);
    private readonly HashSet<StripPhotoButton> _buttons = [];
    private ScrollViewer? _scroll;
    public string? BestId { get; set; }
    public string? CurrentId { get; set; }
    public event Action<GalleryPhoto>? PhotoOpened;
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    { base.OnApplyTemplate(e); _scroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"); }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    { Scroll(-e.Delta.Y * 90 - e.Delta.X * 90); e.Handled = true; }
    public void Scroll(double distance) { if (_scroll is not null) _scroll.Offset = new Vector(Math.Max(0, _scroll.Offset.X + distance), 0); }
    public void RevealCurrent()
    {
        if (_scroll is null || ItemsSource is not IEnumerable<GalleryPhoto> photos) return;
        var index = Array.FindIndex(photos.ToArray(), photo => photo.Id == CurrentId);
        if (index >= 0) _scroll.Offset = new Vector(Math.Max(0, index * 94 - _scroll.Viewport.Width / 2 + 47), 0);
    }
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    { recycleKey = typeof(StripPhotoButton); return true; }
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    { var button = new StripPhotoButton(_thumbnails); button.Opened += photo => PhotoOpened?.Invoke(photo); return button; }
    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        var button = (StripPhotoButton)container; button.Bind((GalleryPhoto)item!, BestId, CurrentId); _buttons.Add(button);
    }
    protected override void ClearContainerForItemOverride(Control container)
    {
        var button = (StripPhotoButton)container; button.Unbind(); _buttons.Remove(button);
        base.ClearContainerForItemOverride(container); container.DataContext = null;
    }
    public void Dispose() { foreach (var button in _buttons) button.Unbind(); _buttons.Clear(); _thumbnails.Dispose(); }
}

public sealed class StripPhotoButton : Button
{
    private readonly ThumbnailService _thumbnails;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _id = new() { FontSize = 11, Foreground = Brushes.White };
    private readonly Grid _body = new();
    private GalleryPhoto? _photo;
    private CancellationTokenSource? _load;
    private ThumbnailService.BitmapLease? _lease;
    private bool _attached;
    public event Action<GalleryPhoto>? Opened;
    protected override Type StyleKeyOverride => typeof(Button);
    public StripPhotoButton(ThumbnailService thumbnails)
    {
        _thumbnails = thumbnails; Width = 90; Height = 76; Margin = new Thickness(2); Padding = new Thickness(2);
        HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
        _body.Children.Add(_image);
        _body.Children.Add(new Border { Child = _id, Padding = new Thickness(4, 2), Background = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        Content = _body;
        Click += (_, _) => { if (_photo is not null) Opened?.Invoke(_photo); };
    }
    internal void Bind(GalleryPhoto photo, string? best, string? current)
    {
        Unbind(); _photo = photo; Content = _body; _id.Text = photo.ImageId + (photo.Id == best ? " ★" : "");
        BorderBrush = photo.Id == current ? Brushes.White : Brushes.Transparent; BorderThickness = new Thickness(2);
        AutomationProperties.SetName(this, $"{photo.ImageId}{(photo.Id == best ? ", best" : "")}");
        if (_attached) StartLoad();
    }
    internal void Unbind() { Release(); _photo = null; _id.Text = ""; }
    private void StartLoad()
    {
        if (_photo is null || _load is not null || _lease is not null) return;
        _load = new CancellationTokenSource(); _ = LoadAsync(_photo, _load);
    }
    private async Task LoadAsync(GalleryPhoto photo, CancellationTokenSource load)
    {
        try
        {
            var lease = await _thumbnails.LoadAsync(photo.Path, load.Token, photo.Analysis.RelativeRotation);
            if (_load != load || !_attached) lease.Dispose(); else { _lease = lease; _image.Source = lease.Bitmap; }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { if (_load == load) ToolTip.SetTip(this, "Picture unavailable"); }
        finally { if (_load == load) _load = null; load.Dispose(); }
    }
    private void Release() { var load = _load; _load = null; load?.Cancel(); _image.Source = null; _lease?.Dispose(); _lease = null; ToolTip.SetTip(this, null); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _attached = true; StartLoad(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { _attached = false; Release(); base.OnDetachedFromVisualTree(e); }
}
