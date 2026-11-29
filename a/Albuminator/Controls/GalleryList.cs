using System.Diagnostics;
using Albuminator.Models;
using Albuminator.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Albuminator.Controls;

// ItemsControl deliberately has no selection model. Its virtualizing panel pools entire rows.
public sealed class GalleryList : ItemsControl, IDisposable
{
    private readonly HashSet<GalleryRow> _rows = [];
    private readonly ScrollLoadingPolicy _scroll = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _idle;
    private ScrollViewer? _scroller;
    private bool _disposed;
    public ThumbnailService Thumbnails { get; } = new(maximumSide: 384);
    public bool IsLoadingDeferred => _scroll.IsDeferred;
    public int CreatedRowCount { get; private set; }
    public event Action<GalleryPhoto>? PhotoOpened;
    internal void Open(GalleryPhoto photo) => PhotoOpened?.Invoke(photo);
    public GalleryList()
    {
        _idle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _idle.Tick += (_, _) => { _scroll.ResumeIfIdle(_clock.Elapsed); Refresh(); if (!_scroll.IsDeferred) _idle.Stop(); };
        AddHandler(PointerWheelChangedEvent, (_, _) => Defer(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key is Key.PageDown or Key.PageUp or Key.End or Key.Home) Defer(); }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Control source &&
                (source is ScrollBar || source.GetVisualAncestors().OfType<ScrollBar>().Any())) Defer();
        }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Control source && (source is ScrollBar || source.GetVisualAncestors().OfType<ScrollBar>().Any())) Defer();
        }, RoutingStrategies.Tunnel, true);
        AddHandler(Gestures.ScrollGestureEvent, (_, e) =>
        {
            _scroll.RecordScroll(Math.Abs(e.Delta.Y), _clock.Elapsed); Refresh(); _idle.Start();
        }, RoutingStrategies.Tunnel, true);
    }
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_scroller is not null) _scroller.ScrollChanged -= Scrolled;
        base.OnApplyTemplate(e);
        _scroller = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        if (_scroller is not null) _scroller.ScrollChanged += Scrolled;
    }
    private void Defer() { _scroll.RecordInput(_clock.Elapsed); Refresh(); _idle.Start(); }
    private void Scrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y == 0) return;
        _scroll.RecordScroll(Math.Abs(e.OffsetDelta.Y), _clock.Elapsed); Refresh(); _idle.Start();
    }
    private void Refresh()
    {
        foreach (var row in _rows) row.Refresh();
    }
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    { recycleKey = typeof(GalleryRow); return true; }
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    { CreatedRowCount++; return new GalleryRow(); }
    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        var row = (GalleryRow)container;
        base.PrepareContainerForItemOverride(container, item, index);
        row.Bind((GalleryItem[])item!, this); _rows.Add(row);
    }
    protected override void ClearContainerForItemOverride(Control container)
    {
        var row = (GalleryRow)container; _rows.Remove(row); row.Unbind();
        base.ClearContainerForItemOverride(container); container.DataContext = null;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { _idle.Stop(); _scroll.Reset(); base.OnDetachedFromVisualTree(e); }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _idle.Stop();
        foreach (var row in _rows) row.Unbind();
        _rows.Clear(); Thumbnails.Dispose();
    }
}

public sealed class GalleryRow : Decorator
{
    private readonly Grid _grid = new() { ColumnSpacing = 12 };
    private readonly List<GalleryCard> _cards = [];
    public GalleryRow() { Height = 222; Margin = new Thickness(0, 0, 0, 12); Child = _grid; }
    internal void Bind(GalleryItem[] items, GalleryList owner)
    {
        Unbind();
        var columns = Math.Max(items.Length, (int)(owner.Bounds.Width / 220));
        _grid.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
        while (_cards.Count < items.Length)
        {
            var card = new GalleryCard(); Grid.SetColumn(card, _cards.Count); _cards.Add(card); _grid.Children.Add(card);
        }
        for (var i = 0; i < _cards.Count; i++)
        { _cards[i].IsVisible = i < items.Length; if (i < items.Length) _cards[i].Bind(items[i], owner); }
    }
    internal void Unbind() { foreach (var card in _cards) card.Unbind(); }
    internal void Refresh() { foreach (var card in _cards) card.Refresh(); }
}

public sealed class GalleryCard : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Image _duplicateImage = new() { Stretch = Stretch.UniformToFill, Opacity = .55 };
    private readonly TextBlock _id = new() { FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
    private readonly TextBlock _count = new() { FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _duplicates;
    private readonly Border _details = new() { Height = 28, Padding = new Thickness(6, 4), Background = Brushes.Transparent };
    private GalleryItem? _item;
    private GalleryList? _owner;
    private ThumbnailService.BitmapLease? _lease;
    private CancellationTokenSource? _load;
    private bool _attached;
    private bool _failed;
    public GalleryCard()
    {
        Padding = new Thickness(0); BorderThickness = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
        Background = new SolidColorBrush(Color.Parse("#20262C")); CornerRadius = new CornerRadius(4); ClipToBounds = true;
        var body = new Grid { RowDefinitions = new RowDefinitions("*,28") };
        var preview = new Grid { ClipToBounds = true };
        preview.Children.Add(_image);
        preview.Children.Add(new Border { Child = _id, Padding = new Thickness(6, 3), Margin = new Thickness(6), CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.Parse("#EC15202A")), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        var stack = new Grid();
        stack.Children.Add(new Border { Background = Brushes.LightGray, Margin = new Thickness(6, 2, 0, 6) });
        stack.Children.Add(new Border { Background = Brushes.Black, BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 6, 6, 0), ClipToBounds = true, Child = _duplicateImage });
        stack.Children.Add(_count);
        _duplicates = new Border { Width = 64, Height = 46, Margin = new Thickness(6), Child = stack,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        preview.Children.Add(_duplicates); body.Children.Add(preview);
        Grid.SetRow(_details, 1); body.Children.Add(_details); Content = body;
        Click += (_, e) => { if (_item is not null) _owner?.Open(_item.Best); e.Handled = true; };
    }
    internal void Bind(GalleryItem item, GalleryList owner)
    {
        Unbind(); _item = item; _owner = owner; _id.Text = item.Best.ImageId;
        _duplicates.IsVisible = item.DuplicateCount > 0; _count.Text = item.Photos.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(this, $"{item.Best.ImageId} {item.Best.Title}" + (item.DuplicateCount > 0 ? $", {item.Photos.Length} photos" : "")); Refresh();
    }
    internal void Unbind()
    {
        Release(); _item = null; _owner = null; _failed = false; _id.Text = ""; _details.Child = null;
        AutomationProperties.SetName(this, "");
    }
    internal void Refresh()
    {
        if (!_attached || _item is null || _owner is null) return;
        if (_owner.IsLoadingDeferred) { CancelLoad(); _details.Child = null; }
        else if (_details.Child is null) _details.Child = new TextBlock { Text = _item.Best.Title, FontSize = 12, Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis };
        if (_lease is not null || _load is not null || _failed) return;
        if (_owner.Thumbnails.TryAcquireCached(_item.Best.Path, _item.Best.Analysis.RelativeRotation) is { } cached) SetImage(cached);
        else if (!_owner.IsLoadingDeferred) { _load = new CancellationTokenSource(); _ = LoadAsync(_item.Best, _owner, _load); }
    }
    private async Task LoadAsync(GalleryPhoto photo, GalleryList owner, CancellationTokenSource load)
    {
        try
        {
            var lease = await owner.Thumbnails.LoadAsync(photo.Path, load.Token, photo.Analysis.RelativeRotation);
            if (_load == load && _attached && !owner.IsLoadingDeferred) SetImage(lease); else lease.Dispose();
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { if (_load == load) { _failed = true; ToolTip.SetTip(this, "Picture unavailable"); } }
        finally { if (_load == load) _load = null; load.Dispose(); }
    }
    private void SetImage(ThumbnailService.BitmapLease lease)
    { _lease = lease; _image.Source = lease.Bitmap; _duplicateImage.Source = lease.Bitmap; }
    private void CancelLoad() { var load = _load; _load = null; load?.Cancel(); }
    private void Release() { CancelLoad(); _image.Source = null; _duplicateImage.Source = null; _lease?.Dispose(); _lease = null; ToolTip.SetTip(this, null); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    { base.OnAttachedToVisualTree(e); _attached = true; Refresh(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { _attached = false; Release(); base.OnDetachedFromVisualTree(e); }
}
