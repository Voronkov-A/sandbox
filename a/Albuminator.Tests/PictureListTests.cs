using Albuminator.Controls;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.ViewModels;
using Albuminator.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json;

namespace Albuminator.Tests;

public sealed class PictureListTests
{
    [AvaloniaFact]
    public void OnePooledContainerKeepsItsEntireRowControlTreeAcross3000Rebindings()
    {
        var list = new PictureListBox();
        try
        {
            var pictures = Enumerable.Range(0, 3000).Select(i => new Picture($"photo-{i}.jpg")).ToArray();
            list.ItemsSource = pictures;
            var generator = list.ItemContainerGenerator;
            Assert.True(generator.NeedsContainer(pictures[0], 0, out var recycleKey));
            var container = Assert.IsType<PictureRowContainer>(generator.CreateContainer(pictures[0], 0, recycleKey));
            var presenter = container.RowPresenter;
            var controls = presenter.GetVisualDescendants().ToArray();
            for (var i = 0; i < pictures.Length; i++)
            {
                generator.PrepareItemContainer(container, pictures[i], i);
                Assert.Same(presenter, container.Content);
                Assert.Equal(controls, presenter.GetVisualDescendants());
                Assert.Contains(presenter.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == pictures[i].FileName);
                generator.ClearItemContainer(container);
                Assert.Null(container.DataContext);
                Assert.Null(presenter.GetVisualDescendants().OfType<Image>().Single().Source);
            }
            Assert.Equal(1, list.CreatedRowCount);
        }
        finally { list.ReleaseResources(); }
    }

    [AvaloniaFact]
    public void A3000PictureListRealizesOnlyTheViewportAndRecyclesWhileJumping()
    {
        var list = new PictureListBox { ItemsSource = Enumerable.Range(0, 3000).Select(i => new Picture($"missing-{i}.jpg")).ToArray() };
        var window = new Window { Width = 800, Height = 450, Content = list };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 30);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height * 100);
            foreach (var index in new[] { 400, 1200, 2999, 1700, 20, 2999, 0 })
            {
                scroll.Offset = new Vector(0, index * 72);
                window.UpdateLayout();
                Assert.InRange(list.GetRealizedContainers().Count(), 1, 30);
            }
            Assert.InRange(list.CreatedRowCount, 1, 40);
        }
        finally { window.Close(); list.ReleaseResources(); }
    }

    [AvaloniaFact]
    public async Task WarmedBitmapAndEncodedThumbnailCachesDoNotReadTheOriginalAgain()
    {
        using var directory = new TestDirectory();
        var path = directory.CreateImage();
        using var service = new ThumbnailService();
        using (var first = await service.LoadAsync(path, default))
        {
            File.Delete(path);
            using var cached = service.TryAcquireCached(path);
            Assert.NotNull(cached);
            Assert.Same(first.Bitmap, cached.Bitmap);
        }

        var path2 = directory.CreateImage("second.jpg");
        using var encodedOnly = new ThumbnailService(bitmapBytes: 0);
        using (var first = await encodedOnly.LoadAsync(path2, default)) Assert.True(first.Bitmap.PixelSize.Width <= 128);
        Assert.Null(encodedOnly.TryAcquireCached(path2));
        File.Delete(path2);
        using var decodedAgain = await encodedOnly.LoadAsync(path2, default);
        Assert.Equal(new PixelSize(128, 64), decodedAgain.Bitmap.PixelSize);
    }

    [AvaloniaFact]
    public async Task EvictionDoesNotDisposeABitmapThatAVisibleRowStillOwns()
    {
        using var directory = new TestDirectory();
        var path1 = directory.CreateImage("first.jpg");
        var path2 = directory.CreateImage("second.jpg");
        using var service = new ThumbnailService(bitmapBytes: 128 * 64 * 4);
        using var first = await service.LoadAsync(path1, default);
        using var second = await service.LoadAsync(path2, default);
        Assert.Null(service.TryAcquireCached(path1));
        using var output = new MemoryStream();
        first.Bitmap.Save(output); // Still usable after cache eviction.
        Assert.True(output.Length > 0);
        service.Dispose();
        output.SetLength(0);
        second.Bitmap.Save(output); // A lease also survives service shutdown.
        Assert.True(output.Length > 0);
    }

    [AvaloniaFact]
    public async Task FastScrollingDisplaysCachedImagesAndDefersUncachedImagesUntilIdle()
    {
        using var directory = new TestDirectory();
        var cachedPath = directory.CreateImage("cached.jpg");
        var freshPath = directory.CreateImage("fresh.jpg");
        var list = new PictureListBox();
        var window = new Window { Width = 700, Height = 400, Content = list };
        try
        {
            using (await list.Thumbnails.LoadAsync(cachedPath, default)) { }
            window.Show();
            list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.PageDown });
            Assert.True(list.IsLoadingDeferred);
            list.ItemsSource = new[] { new Picture(cachedPath), new Picture(freshPath) };
            window.UpdateLayout();
            var rows = list.GetRealizedContainers().Cast<PictureRowContainer>().OrderBy(list.IndexFromContainer).ToArray();
            Assert.Equal(2, rows.Length);
            Assert.NotNull(RowImage(rows[0]).Source);
            Assert.Null(RowImage(rows[1]).Source);
            await WaitUntil(() => RowImage(rows[1]).Source is not null);
            Assert.False(list.IsLoadingDeferred);
            Assert.All(rows, row => Assert.NotNull(RowImage(row).Source));
            list.ItemsSource = Array.Empty<Picture>();
            window.UpdateLayout();
            Assert.All(rows, row => Assert.Null(RowImage(row).Source));
        }
        finally { window.Close(); list.ReleaseResources(); }
    }

    [AvaloniaFact]
    public async Task RebindingDuringThumbnailWorkCannotAssignThePreviousPicture()
    {
        using var directory = new TestDirectory();
        var previous = new Picture(directory.CreateImage("previous.jpg", 4000, 3000));
        var current = new Picture(directory.CreateImage("current.jpg", 800, 400));
        var list = new PictureListBox { ItemsSource = new[] { previous } };
        var window = new Window { Width = 700, Height = 400, Content = list };
        try
        {
            window.Show();
            window.UpdateLayout();
            // Replace the item while its worker is pending and its container is recycled.
            list.ItemsSource = new[] { current };
            window.UpdateLayout();
            var row = Assert.IsType<PictureRowContainer>(Assert.Single(list.GetRealizedContainers()));
            await WaitUntil(() => RowImage(row).Source is not null);
            await Task.Delay(100);
            Assert.Equal(new PixelSize(128, 64), Assert.IsType<Bitmap>(RowImage(row).Source).PixelSize);
            Assert.Contains(row.RowPresenter.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "current.jpg");
        }
        finally { window.Close(); list.ReleaseResources(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedViewSupportsSelectionRemovalAndCreationInBothHosts(bool desktopHost)
    {
        using var directory = new TestDirectory();
        var sharedView = new MainView(new NewAlbumViewModel(new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier())));
        var window = desktopHost ? new MainWindow(sharedView) : new Window { Content = sharedView, Width = 940, Height = 820 };
        using var view = window is MainWindow desktop ? desktop.View : Assert.IsType<MainView>(window.Content);
        var model = Assert.IsType<NewAlbumViewModel>(view.DataContext);
        var list = view.FindControl<PictureListBox>("PictureList")!;
        try
        {
            window.Show();
            model.AddPictures(Enumerable.Range(0, 3).Select(i => directory.CreateImage($"photo-{i}.jpg")));
            model.AlbumName = "Weekend";
            var prefix = view.FindControl<TextBox>("ImagePrefixInput")!;
            Assert.Equal("img_", prefix.Text);
            prefix.Text = "weekend_";
            Assert.Equal("weekend_", model.ImagePrefix);
            model.ParentDirectory = directory.Path;
            window.UpdateLayout();
            list.SelectedItems!.Add(model.Pictures[0]);
            list.SelectedItems.Add(model.Pictures[2]);
            var remove = view.FindControl<Button>("RemoveButton")!;
            Assert.True(remove.IsEnabled);
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("photo-1.jpg", Assert.Single(model.Pictures).FileName);
            Assert.False(remove.IsEnabled);
            var create = view.FindControl<Button>("CreateButton")!;
            Assert.True(create.IsEnabled);
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !model.IsBusy);
            Assert.False(model.HasError, model.Error);
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(directory.Path, "Weekend", "manifest.json")));
            var entry = Assert.Single(manifest.RootElement.GetProperty("pictures").EnumerateArray());
            Assert.StartsWith("img/weekend_", entry.GetProperty("originalPath").GetString());
            Assert.Equal(model.Pictures[0].Path, System.IO.Path.GetFullPath(System.IO.Path.Combine(directory.Path, "Weekend", entry.GetProperty("originalPath").GetString()!)));
        }
        finally { window.Close(); }
    }

    private static Image RowImage(PictureRowContainer row) => row.RowPresenter.GetVisualDescendants().OfType<Image>().Single();

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            timeout.Token.ThrowIfCancellationRequested();
            await Task.Delay(15, timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
