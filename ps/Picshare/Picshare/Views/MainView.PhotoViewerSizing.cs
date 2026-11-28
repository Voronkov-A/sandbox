using Avalonia.Controls;
using Picshare.ViewModels;

namespace Picshare.Views;

public partial class MainView
{
    private TopLevel? _photoViewerSizingTopLevel;

    private void InitializePhotoViewerSizing()
    {
        RootLayout.SizeChanged += (_, _) => UpdatePhotoViewerViewportSize();
        AttachedToVisualTree += (_, _) =>
        {
            _photoViewerSizingTopLevel = TopLevel.GetTopLevel(this);
            if (_photoViewerSizingTopLevel is not null)
                _photoViewerSizingTopLevel.ScalingChanged += PhotoViewerScalingChanged;
            UpdatePhotoViewerViewportSize();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_photoViewerSizingTopLevel is not null)
                _photoViewerSizingTopLevel.ScalingChanged -= PhotoViewerScalingChanged;
            _photoViewerSizingTopLevel = null;
        };
    }

    private void PhotoViewerScalingChanged(object? sender, EventArgs e) => UpdatePhotoViewerViewportSize();

    private void UpdatePhotoViewerViewportSize()
    {
        if (DataContext is not MainViewModel model || RootLayout is null) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = RootLayout.Bounds.Size;
        if (size.Width > 0 && size.Height > 0 && double.IsFinite(scale))
            model.SetPhotoViewerViewportSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
    }
}
