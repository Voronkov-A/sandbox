using Albuminator.Models;
using Albuminator.ViewModels;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Albuminator.Views;

public partial class AlbumGalleryView : UserControl, IDisposable
{
    private readonly AlbumGalleryViewModel _model;
    private readonly Grid _root;
    private readonly PhotoViewer _viewer;
    private bool _disposed;
    public event EventHandler? CloseRequested;
    public AlbumGalleryView() : this(new AlbumGalleryViewModel()) { }
    public AlbumGalleryView(AlbumGalleryViewModel model)
    {
        _model = model; InitializeComponent(); DataContext = model;
        _root = (Grid)Content!;
        _viewer = new PhotoViewer(model) { IsVisible = false };
        Grid.SetRowSpan(_viewer, 3); _viewer.Margin = new Avalonia.Thickness(-16); _root.Children.Add(_viewer);
        Photos.PhotoOpened += model.Open;
        Photos.SizeChanged += (_, e) => model.SetColumns(Math.Max(1, (int)(e.NewSize.Width / 220)));
        var sorts = new[] { "Variety", "Quality", "Image ID", "Capture time" };
        SortBox.ItemsSource = sorts; SortBox.SelectedIndex = 0;
        SortBox.SelectionChanged += (_, _) => { if (SortBox.SelectedIndex >= 0) model.Sort = (GallerySort)SortBox.SelectedIndex; };
        var dimensions = new[] { "Main subject", "Scene type", "Visual character", "Conditions" };
        var boxes = new List<ComboBox>();
        for (var index = 0; index < PhotoDimensions.Names.Length; index++)
        {
            var dimension = PhotoDimensions.Names[index];
            var options = new[] { new CategoryOption(null, "All") }.Concat(model.Categories.Where(category => category.Dimension == dimension)
                .OrderBy(category => category.Label, StringComparer.CurrentCulture).Select(category => new CategoryOption(category.Id, category.Label))).ToArray();
            var combo = new ComboBox { ItemsSource = options, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            AutomationProperties.SetName(combo, dimensions[index]);
            combo.SelectionChanged += (_, _) => model.SetFilter(dimension, (combo.SelectedItem as CategoryOption)?.Id);
            FilterPanel.Children.Add(new TextBlock { Text = dimensions[index], FontSize = 12 }); FilterPanel.Children.Add(combo); boxes.Add(combo);
        }
        var clear = new Button { Content = "Clear filters" };
        clear.Click += (_, _) => { model.ClearFilters(); foreach (var box in boxes) box.SelectedIndex = 0; };
        FilterPanel.Children.Add(clear);
    }
    private void CloseClick(object? sender, RoutedEventArgs e) { if (!_model.IsSaving) CloseRequested?.Invoke(this, EventArgs.Empty); }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; Photos.PhotoOpened -= _model.Open; _viewer.Dispose(); Photos.Dispose();
    }
}
