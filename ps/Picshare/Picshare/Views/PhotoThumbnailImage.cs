using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Picshare.Views;

/// <summary>Sizes thumbnails after orientation, without creating another raster.</summary>
public sealed class PhotoThumbnailImage : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<PhotoThumbnailImage, IImage?>(nameof(Source));

    public static readonly StyledProperty<ITransform?> OrientationProperty =
        AvaloniaProperty.Register<PhotoThumbnailImage, ITransform?>(nameof(Orientation));

    public static readonly AttachedProperty<bool> StretchThumbnailToFitProperty =
        AvaloniaProperty.RegisterAttached<PhotoThumbnailImage, Control, bool>(nameof(StretchThumbnailToFit), false, inherits: true);

    static PhotoThumbnailImage()
    {
        AffectsRender<PhotoThumbnailImage>(SourceProperty, OrientationProperty, StretchThumbnailToFitProperty);
        AffectsMeasure<PhotoThumbnailImage>(SourceProperty);
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsFinite(availableSize.Width) ? availableSize.Width : Source?.Size.Width ?? 0,
        double.IsFinite(availableSize.Height) ? availableSize.Height : Source?.Size.Height ?? 0);

    public ITransform? Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public bool StretchThumbnailToFit
    {
        get => GetValue(StretchThumbnailToFitProperty);
        set => SetValue(StretchThumbnailToFitProperty, value);
    }

    public static bool GetStretchThumbnailToFit(Control control) => control.GetValue(StretchThumbnailToFitProperty);
    public static void SetStretchThumbnailToFit(Control control, bool value) => control.SetValue(StretchThumbnailToFitProperty, value);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != OrientationProperty) return;
        if (change.OldValue is IMutableTransform oldTransform) oldTransform.Changed -= OrientationChanged;
        if (change.NewValue is IMutableTransform newTransform) newTransform.Changed += OrientationChanged;
    }

    private void OrientationChanged(object? sender, EventArgs args) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var source = Source;
        if (source is null || source.Size.Width <= 0 || source.Size.Height <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var orientation = Orientation?.Value ?? Matrix.Identity;
        var width = Math.Abs(orientation.M11) * source.Size.Width + Math.Abs(orientation.M21) * source.Size.Height;
        var height = Math.Abs(orientation.M12) * source.Size.Width + Math.Abs(orientation.M22) * source.Size.Height;
        if (width <= 0 || height <= 0) return;
        var scaleX = Bounds.Width / width;
        var scaleY = Bounds.Height / height;
        if (!StretchThumbnailToFit) scaleX = scaleY = Math.Min(scaleX, scaleY);
        var transform = Matrix.CreateTranslation(-source.Size.Width / 2, -source.Size.Height / 2) * orientation *
            Matrix.CreateScale(scaleX, scaleY) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2);
        using (context.PushClip(new Rect(Bounds.Size)))
        using (context.PushTransform(transform))
            context.DrawImage(source, new Rect(source.Size));
    }
}
