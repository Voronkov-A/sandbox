using System.Diagnostics;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;
using SkiaSharp;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed class AlbumDetailedThumbnailIntegrationTests
{
    static AlbumDetailedThumbnailIntegrationTests() => TestRenderingPlatform.EnsureInitialized();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SmallAlbum_UpgradesEveryVisiblePhotoToDetailed_AfterCacheWarmupAndViewportReentry(bool warmFirst)
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-detailed-upgrades", Guid.NewGuid().ToString("N"));
        var cache = new ImageCacheService(root);
        using var original = new SKBitmap(800, 600);
        original.Erase(SKColors.CornflowerBlue);
        using var originalImage = SKImage.FromBitmap(original);
        using var jpeg = originalImage.Encode(SKEncodedImageFormat.Jpeg, 90);
        using var small = original.Resize(new SKImageInfo(64, 48), SKFilterQuality.Medium);
        using var smallImage = SKImage.FromBitmap(small);
        using var smallJpeg = smallImage.Encode(SKEncodedImageFormat.Jpeg, 85);
        var handler = new Handler(jpeg.ToArray(), smallJpeg.ToArray());
        using var client = new HttpClient(handler);
        var photos = Enumerable.Range(0, 5).Select(index => new AlbumPhotoViewModel("album", "photo" + index, "photo.jpg",
            "https://example.invalid/original/" + index, "https://example.invalid/fast/" + index)).ToArray();
        var summaries = new List<string>();
        using var loader = new AlbumImageListLoader(cache, client, summaries.Add);
        try
        {
            if (warmFirst)
            {
                await Task.Run(async () =>
                {
                    foreach (var photo in photos)
                    {
                        await cache.WarmFastThumbnailAsync(photo.AlbumId, photo.PhotoId, photo.ThumbnailDownloadUrl, client, AlbumImageCacheReadMode.Eager, default);
                        await cache.WarmDetailedThumbnailAsync(photo.AlbumId, photo.PhotoId, photo.PhotoId + "-full.jpg", photo.DownloadUrl, client,
                            AlbumImageCacheReadMode.Eager, AlbumImageCacheReadMode.Eager, default);
                    }
                });
                handler.ForbidRequests = true;
            }
            loader.SetPhotos(photos, 8);
            var view = new MainView();
            var template = (IDataTemplate)view.Resources["AlbumHeavyRowTemplate"]!;
            var row = new AlbumPhotoRowViewModel("Uncommitted", photos);
            var presenter = new AlbumPhotoRowPresenter();
            presenter.Bind(row);
            presenter.Measure(new Size(1400, 600));
            Assert.True(presenter.ShowHeavy(template));
            var full = (ItemsControl)presenter.Child!;
            var theme = new FluentTheme();
            full.Styles.Add(theme);
            full.Theme = (Avalonia.Styling.ControlTheme)theme.Resources[typeof(ItemsControl)]!;
            full.ApplyStyling();
            full.Measure(new Size(1400, 600));
            foreach (var item in full.GetVisualDescendants().OfType<ContentPresenter>().ToArray()) item.UpdateChild();
            presenter.Measure(new Size(1400, 600));
            Assert.Equal(photos.Length, full.Items.Count);
            Assert.True(full.GetVisualDescendants().OfType<PhotoThumbnailImage>().Any(), "No thumbnails before worker startup");
            loader.UpdateViewport(photos);
            await PumpUntilDetailed(loader, photos);
            AssertControlsAreDetailed(full, photos);
            GC.KeepAlive(view);
            var diagnosticsDeadline = Stopwatch.StartNew();
            while (!summaries.Any(summary => summary.Contains("detailed=5")) && diagnosticsDeadline.Elapsed < TimeSpan.FromSeconds(5))
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(5);
            }
            Assert.Contains(summaries, summary => summary.Contains("detailed=5") && summary.Contains("220x150"));
            Assert.All(summaries, summary => Assert.DoesNotContain("photo0", summary));
            loader.SetListLoadingPaused(true);
            loader.UpdateViewport([]);
            foreach (var photo in photos) photo.ReleaseCachedImage();
            loader.UpdateViewport(photos);
            loader.SetListLoadingPaused(false);
            await PumpUntilDetailed(loader, photos);
            AssertControlsAreDetailed(full, photos);
        }
        finally
        {
            var stopped = loader.ClearAndWaitAsync();
            while (!stopped.IsCompleted)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(5);
            }
            await stopped;
            foreach (var photo in photos) photo.ReleaseCachedImage();
            await cache.ClearAlbumAsync("album");
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertControlsAreDetailed(ItemsControl full, AlbumPhotoViewModel[] photos)
    {
        full.Measure(new Size(1400, 600));
        full.Arrange(new Rect(0, 0, 1400, 600));
        foreach (var presenter in full.GetVisualDescendants().OfType<ContentPresenter>().ToArray()) presenter.UpdateChild();
        foreach (var photo in photos)
        {
            var controls = full.GetVisualDescendants().OfType<PhotoThumbnailImage>().Where(image => image.Name != "DuplicateStackImage").ToList();
            Assert.True(controls.Count == photos.Length, "Realized thumbnail controls: " + controls.Count +
                "; items=" + full.Items.Count + "; context=" + full.DataContext?.GetType().Name +
                "; visuals=" + string.Join(",", full.GetVisualDescendants().Select(control => control.GetType().Name).Take(15)));
            var control = controls.Single(image => ReferenceEquals(image.DataContext, photo));
            Assert.Same(photo.Image, control.Source);
        }
    }

    private static async Task PumpUntilDetailed(AlbumImageListLoader loader, AlbumPhotoViewModel[] photos)
    {
        var timer = Stopwatch.StartNew();
        while (!photos.All(photo => photo.IsFullImageLoaded && photo.Image?.PixelSize.Width > 64) && timer.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        Assert.True(photos.All(photo => photo.IsFullImageLoaded && photo.Image?.PixelSize.Width > 64),
            string.Join(Environment.NewLine, photos.Select(loader.DescribePhotoImageLoadState)));
    }

    private sealed class Handler(byte[] original, byte[] small) : HttpMessageHandler
    {
        public bool ForbidRequests { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (ForbidRequests) throw new InvalidOperationException("Warm-cache tests must not access the network.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.Contains("/fast/") ? small : original)
            });
        }
    }
}
