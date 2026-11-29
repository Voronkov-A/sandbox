using Albuminator.Controls;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.ViewModels;
using Albuminator.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Albuminator.Tests;

public sealed class GalleryViewTests
{
    [AvaloniaFact]
    public async Task SavingAnEditDoesNotReopenAClosedViewerOrUndoNavigation()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        var group = model.VisibleItems[0];
        model.Open(group.Photos[1]);
        var edit = model.EditCurrentGroupAsync(true); model.CloseViewer(); await edit;
        Assert.Null(model.CurrentPhoto); Assert.False(model.IsSaving); Assert.Empty(model.Error);
        model.Open(group.Photos[2]);
        edit = model.EditCurrentGroupAsync(true); model.Navigate(1);
        Assert.Equal("p3", model.CurrentPhoto!.Id);
        await edit; Assert.Equal("p3", model.CurrentPhoto!.Id); Assert.Empty(model.Error);
    }
    [AvaloniaFact]
    public async Task LargeDuplicateStripRealizesOnlyVisibleThumbnailsAndAllowsOpeningMembers()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, 3000, 3000);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model); var window = new Window { Content = viewer, Width = 800, Height = 600 };
        try
        {
            window.Show(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            var strip = viewer.FindControl<PhotoStrip>("Strip")!;
            Assert.IsType<VirtualizingStackPanel>(strip.ItemsPanelRoot);
            Assert.InRange(strip.GetRealizedContainers().Count(), 1, 16);
            strip.Scroll(150000); window.UpdateLayout();
            Assert.InRange(strip.GetRealizedContainers().Count(), 1, 16);
            var button = Assert.IsType<StripPhotoButton>(strip.GetRealizedContainers().First());
            var id = button.GetVisualDescendants().OfType<TextBlock>().Single().Text!.Split(' ')[0];
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(id, model.CurrentPhoto!.ImageId);
            Assert.True(viewer.FindControl<Button>("BestButton")!.IsEnabled);
            Assert.True(viewer.FindControl<Button>("DetachButton")!.IsEnabled);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task ThreeThousandPhotosAreVirtualizedInReusedRowsWithoutSelection()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, 3000, 0);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var view = new AlbumGalleryView(model);
        var window = new Window { Width = 1000, Height = 600, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            var list = view.FindControl<GalleryList>("Photos")!;
            Assert.IsNotType<ListBox>(list);
            Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 12);
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height * 100);
            foreach (var row in new[] { 200, 500, 749, 10, 650, 0 })
            {
                scroll.Offset = new Vector(0, row * 234); window.UpdateLayout();
                Assert.InRange(list.GetRealizedContainers().Count(), 1, 12);
                var labels = list.GetVisualDescendants().OfType<TextBlock>().Where(text => text.FontSize == 12 && text.FontWeight == Avalonia.Media.FontWeight.SemiBold);
                Assert.All(labels.Where(text => text.Text?.Length > 0), text => Assert.Matches("^[0-9]{4}$", text.Text!));
            }
            Assert.InRange(list.CreatedRowCount, 1, 24);
            Assert.True(list.IsLoadingDeferred);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ScrollingCardsKeepIdsAndDuplicateBadgesAndDoNotScheduleMissingImages()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var view = new AlbumGalleryView(model);
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            var list = view.FindControl<GalleryList>("Photos")!;
            await WaitUntil(() => list.GetVisualDescendants().OfType<Image>().Any(image => image.Source is not null));
            var controls = list.GetVisualDescendants().OfType<GalleryCard>().ToArray();
            Assert.NotEmpty(controls);
            Assert.Contains(controls.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()), text => text.Text == "3");
            Assert.Contains(controls.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()), text => text.Text == "Title 2");
            window.MouseWheel(new Point(200, 250), new Vector(0, -1));
            Assert.True(list.IsLoadingDeferred);
            Assert.DoesNotContain(controls.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()), text => text.Text == "Title 2");
            Assert.Contains(controls.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()), text => text.Text == "0002");
            Assert.Contains(controls.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()), text => text.Text == "3");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ViewerLoadsFitThenFullOnZoomAndReleasesFullWhenFitOrNavigating()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        directory.CreateImage(Path.Combine("Album", "img", "0003.jpg"), 2400, 1200);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model);
        var window = new Window { Width = 640, Height = 480, Content = viewer };
        try
        {
            window.Show(); window.UpdateLayout(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            var picture = viewer.FindControl<Image>("Picture")!;
            await WaitUntil(() => picture.Source is not null);
            var fit = Assert.IsAssignableFrom<Avalonia.Media.Imaging.Bitmap>(picture.Source);
            Assert.InRange(fit.PixelSize.Width, 640, 1200);
            var fitWidth = picture.Width; var fitHeight = picture.Height;
            var slider = viewer.FindControl<Slider>("Zoom")!; slider.Value = 2;
            Assert.Equal(fitWidth * 2, picture.Width, 3); Assert.Equal(fitHeight * 2, picture.Height, 3);
            var left = Canvas.GetLeft(picture); var top = Canvas.GetTop(picture);
            await WaitUntil(() => !ReferenceEquals(picture.Source, fit));
            Assert.Equal(2400, Assert.IsAssignableFrom<Avalonia.Media.Imaging.Bitmap>(picture.Source).PixelSize.Width);
            Assert.Equal(left, Canvas.GetLeft(picture)); Assert.Equal(top, Canvas.GetTop(picture));
            slider.Value = 1; Assert.Same(fit, picture.Source); Assert.Equal(fitWidth, picture.Width, 3);
            Assert.True(viewer.FindControl<Border>("StripPanel")!.IsVisible);
            model.Navigate(1); window.UpdateLayout(); await WaitUntil(() => picture.Source is not null);
            Assert.Equal(1, slider.Value); Assert.False(viewer.FindControl<Border>("StripPanel")!.IsVisible);
            model.CloseViewer(); Assert.Null(picture.Source); Assert.False(viewer.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ViewerClickTogglesControlsAndHorizontalSwipeNavigatesWithCircleAtOrigin()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model);
        var window = new Window { Width = 800, Height = 600, Content = viewer };
        try
        {
            window.Show(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            await WaitUntil(() => viewer.FindControl<Image>("Picture")!.Source is not null);
            var overlays = viewer.FindControl<Grid>("Overlays")!;
            window.MouseDown(new Point(400, 250), MouseButton.Left); window.MouseUp(new Point(400, 250), MouseButton.Left);
            Assert.False(overlays.IsVisible);
            window.MouseDown(new Point(400, 250), MouseButton.Left); window.MouseUp(new Point(400, 250), MouseButton.Left);
            Assert.True(overlays.IsVisible);
            var origin = new Point(400, 250);
            window.MouseDown(origin, MouseButton.Left); window.MouseMove(new Point(380, 250));
            Assert.True(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            Assert.Equal(328, Canvas.GetLeft(viewer.FindControl<Border>("SwipeCircle")!));
            Assert.Equal(178, Canvas.GetTop(viewer.FindControl<Border>("SwipeCircle")!));
            window.MouseUp(new Point(380, 250), MouseButton.Left);
            Assert.False(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            Assert.Equal("p3", model.CurrentPhoto!.Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MainViewOpensGalleryAfterCreationAndCanReopenACompletedAlbum()
    {
        using var directory = new TestDirectory();
        var creator = new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier());
        var model = new NewAlbumViewModel(creator) { AlbumName = "Trip", ParentDirectory = directory.Path };
        model.AddPictures([directory.CreateImage()]);
        using var view = new MainView(model); var window = new Window { Content = view, Width = 800, Height = 600 };
        try
        {
            window.Show(); await model.CreateAsync();
            await WaitUntil(() => view.FindControl<Border>("GalleryHost")!.Child is AlbumGalleryView);
            Assert.False(view.FindControl<Grid>("MainForm")!.IsVisible);
            Assert.Equal(Path.Combine(directory.Path, "Trip"), model.CompletedAlbumDirectory);
            await view.ShowAlbumAsync(model.CompletedAlbumDirectory!);
            Assert.IsType<AlbumGalleryView>(view.FindControl<Border>("GalleryHost")!.Child);
        }
        finally { window.Close(); }
    }

    internal static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) { await Task.Delay(15, timeout.Token); Dispatcher.UIThread.RunJobs(); }
    }
}
