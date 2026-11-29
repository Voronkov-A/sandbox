using Albuminator.Models;
using Albuminator.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Albuminator.Controls;

public sealed class PictureRow : Decorator
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _placeholder = new()
    {
        Text = "—", FontSize = 11, Opacity = 0.6,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private Picture? _picture;
    private PictureListBox? _owner;
    private ThumbnailService.BitmapLease? _lease;
    private CancellationTokenSource? _request;
    private bool _attached;
    private bool _failed;

    public PictureRow()
    {
        Height = 64;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsHitTestVisible = false;
        var preview = new Grid { Width = 80, Height = 56 };
        preview.Children.Add(_placeholder);
        preview.Children.Add(_image);
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("80,*"), ColumnSpacing = 16 };
        layout.Children.Add(preview);
        Grid.SetColumn(_name, 1);
        layout.Children.Add(_name);
        Child = layout;
    }

    internal void Bind(Picture picture, PictureListBox owner)
    {
        Unbind();
        _picture = picture;
        _owner = owner;
        _name.Text = picture.FileName;
        ToolTip.SetTip(this, picture.Path);
        Refresh();
    }

    internal void Unbind()
    {
        ReleaseImage();
        _picture = null;
        _owner = null;
        _failed = false;
        _name.Text = "";
        _placeholder.Text = "—";
        ToolTip.SetTip(this, null);
    }

    internal void Refresh()
    {
        if (!_attached || _picture is null || _owner is null) return;
        if (_owner.IsLoadingDeferred) CancelRequest();
        if (_lease is not null || _request is not null || _failed) return;
        if (_owner.Thumbnails.TryAcquireCached(_picture.Path) is { } cached) SetImage(cached);
        else if (!_owner.IsLoadingDeferred)
        {
            var request = new CancellationTokenSource();
            _request = request;
            _ = LoadAsync(_picture.Path, request);
        }
    }

    private async Task LoadAsync(string path, CancellationTokenSource request)
    {
        try
        {
            var lease = await _owner!.Thumbnails.LoadAsync(path, request.Token);
            if (_request != request || !_attached || _owner is null || _owner.IsLoadingDeferred)
                lease.Dispose();
            else SetImage(lease);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            if (_request == request)
            {
                _failed = true;
                _placeholder.Text = "Unavailable";
            }
        }
        finally
        {
            if (_request == request) _request = null;
            request.Dispose();
        }
    }

    private void SetImage(ThumbnailService.BitmapLease lease)
    {
        _lease = lease;
        _image.Source = lease.Bitmap;
        _placeholder.IsVisible = false;
    }

    private void CancelRequest()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
    }

    private void ReleaseImage()
    {
        CancelRequest();
        _image.Source = null; // Release the control's reference before its lease.
        _lease?.Dispose();
        _lease = null;
        _placeholder.IsVisible = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        ReleaseImage();
        base.OnDetachedFromVisualTree(e);
    }
}
