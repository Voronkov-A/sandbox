using System.Diagnostics;
using Albuminator.Models;
using Albuminator.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Albuminator.Controls;

public sealed class PictureListBox : ListBox
{
    private readonly HashSet<PictureRowContainer> _rows = [];
    private readonly ScrollLoadingPolicy _scroll = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _idle;
    private ScrollViewer? _scroller;

    public ThumbnailService Thumbnails { get; } = new();
    public bool IsLoadingDeferred => _scroll.IsDeferred;
    public int CreatedRowCount { get; private set; }
    protected override Type StyleKeyOverride => typeof(ListBox);

    public PictureListBox()
    {
        _idle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _idle.Tick += (_, _) =>
        {
            _scroll.ResumeIfIdle(_clock.Elapsed);
            RefreshRows();
            if (!IsLoadingDeferred) _idle.Stop();
        };
        AddHandler(PointerWheelChangedEvent, (_, _) => DeferOnInput(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) DeferOnInput();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (IsScrollBarInput(e)) DeferOnInput();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && IsScrollBarInput(e)) DeferOnInput();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static bool IsScrollBarInput(PointerEventArgs e) => e.Source is Control source &&
        (source is ScrollBar || source.GetVisualAncestors().OfType<ScrollBar>().Any());

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_scroller is not null) _scroller.ScrollChanged -= ScrollChanged;
        base.OnApplyTemplate(e);
        _scroller = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        if (_scroller is not null) _scroller.ScrollChanged += ScrollChanged;
    }

    private void DeferOnInput()
    {
        _scroll.RecordInput(_clock.Elapsed);
        RefreshRows();
        _idle.Start();
    }

    private void ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y == 0) return;
        _scroll.RecordScroll(Math.Abs(e.OffsetDelta.Y), _clock.Elapsed);
        RefreshRows();
        _idle.Start();
    }

    private void RefreshRows()
    {
        foreach (var row in _rows) row.RowPresenter.Refresh();
    }

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = typeof(PictureRowContainer);
        return true;
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        CreatedRowCount++;
        return new PictureRowContainer();
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        var row = (PictureRowContainer)container;
        var picture = (Picture)item!;
        row.RowPresenter.Bind(picture, this);
        ToolTip.SetTip(row, picture.Path);
        _rows.Add(row);
        // Keep the same control tree as Avalonia pools/rebinds each ListBoxItem.
        base.PrepareContainerForItemOverride(container, row.RowPresenter, index);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        var row = (PictureRowContainer)container;
        _rows.Remove(row);
        row.RowPresenter.Unbind();
        ToolTip.SetTip(row, null);
        base.ClearContainerForItemOverride(container);
        row.DataContext = null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroll.Reset();
        RefreshRows();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _idle.Stop();
        _scroll.Reset();
        base.OnDetachedFromVisualTree(e);
    }

    // Called after the window closes, once the visual tree has released its row leases.
    public void ReleaseResources() => Thumbnails.Dispose();
}

public sealed class PictureRowContainer : ListBoxItem
{
    protected override Type StyleKeyOverride => typeof(ListBoxItem);
    public PictureRow RowPresenter { get; } = new();
}
