using System.Reflection;
using Albuminator.Services;
using Albuminator.ViewModels;
using Albuminator.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Input.Raw;
using Pointer = Avalonia.Input.Pointer;

namespace Albuminator.Tests;

public sealed class ViewerTouchTests
{
    [AvaloniaFact]
    public async Task PinchUsesCumulativeScaleAndNextSingleTapStillTogglesControls()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model); var window = new Window { Content = viewer, Width = 800, Height = 600 };
        try
        {
            window.Show(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            var picture = viewer.FindControl<Image>("Picture")!;
            await GalleryViewTests.WaitUntil(() => picture.Source is not null);
            var fitWidth = picture.Width;
            var host = viewer.FindControl<Grid>("Viewport")!;
            var pinch = host.GestureRecognizers.OfType<PinchGestureRecognizer>().Single();
            var scroll = host.GestureRecognizers.OfType<ScrollGestureRecognizer>().Single();
            using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
            using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
            Send(pinch, "PointerPressedInternal", Press(host, first, new Point(350, 250)));
            Send(scroll, "PointerPressedInternal", Press(host, first, new Point(350, 250)));
            Send(pinch, "PointerPressedInternal", Press(host, second, new Point(450, 250)));
            Send(scroll, "PointerPressedInternal", Press(host, second, new Point(450, 250)));
            Send(pinch, "PointerMovedInternal", Move(host, second, new Point(470, 250)));
            Assert.Equal(1.2, viewer.FindControl<Slider>("Zoom")!.Value, 3);
            Send(pinch, "PointerMovedInternal", Move(host, second, new Point(490, 250)));
            Assert.Equal(1.4, viewer.FindControl<Slider>("Zoom")!.Value, 3);
            Assert.Equal(fitWidth * 1.4, picture.Width, 3);
            Assert.False(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            foreach (var pointer in new[] { first, second })
            {
                Send(pinch, "PointerReleasedInternal", Release(host, pointer, new Point(400, 250)));
                Send(scroll, "PointerReleasedInternal", Release(host, pointer, new Point(400, 250)));
            }
            using var tap = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
            var press = Press(host, tap, new Point(400, 250));
            Send(pinch, "PointerPressedInternal", press); Send(scroll, "PointerPressedInternal", press); host.RaiseEvent(press);
            var release = Release(host, tap, new Point(400, 250));
            Send(pinch, "PointerReleasedInternal", release); Send(scroll, "PointerReleasedInternal", release); host.RaiseEvent(release);
            Assert.False(viewer.FindControl<Grid>("Overlays")!.IsVisible);
            Assert.Equal("p2", model.CurrentPhoto!.Id);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task ShortTouchTapsToggleOverlaysAndPinchContactsSuppressSwipeAndTap()
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model);
        var window = new Window { Content = viewer, Width = 800, Height = 600 };
        try
        {
            window.Show(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            await GalleryViewTests.WaitUntil(() => viewer.FindControl<Image>("Picture")!.Source is not null);
            var host = viewer.FindControl<Grid>("Viewport")!;
            var pinch = host.GestureRecognizers.OfType<PinchGestureRecognizer>().Single();
            var scroll = host.GestureRecognizers.OfType<ScrollGestureRecognizer>().Single();
            for (var tap = 0; tap < 2; tap++)
            {
                using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
                var pressed = Press(host, pointer, new Point(400, 250));
                Send(pinch, "PointerPressedInternal", pressed); Send(scroll, "PointerPressedInternal", pressed); host.RaiseEvent(pressed);
                var released = Release(host, pointer, new Point(400, 250));
                Send(pinch, "PointerReleasedInternal", released); Send(scroll, "PointerReleasedInternal", released); host.RaiseEvent(released);
                Assert.Equal(tap == 1, viewer.FindControl<Grid>("Overlays")!.IsVisible);
            }
            using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
            using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
            var begin = Press(host, first, new Point(400, 250));
            Send(pinch, "PointerPressedInternal", begin); Send(scroll, "PointerPressedInternal", begin);
            Send(scroll, "PointerMovedInternal", Move(host, first, new Point(380, 250)));
            Assert.True(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            var next = Press(host, second, new Point(410, 250));
            Send(pinch, "PointerPressedInternal", next); Send(scroll, "PointerPressedInternal", next);
            Assert.False(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            foreach (var pointer in new[] { first, second })
            {
                var end = Release(host, pointer, new Point(380, 250));
                Send(pinch, "PointerReleasedInternal", end); Send(scroll, "PointerReleasedInternal", end);
            }
            Assert.Equal("p2", model.CurrentPhoto!.Id);
            Assert.True(viewer.FindControl<Grid>("Overlays")!.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TouchSwipeUsesFullShortDisplacementAndCaptureLossCancels(bool cancel)
    {
        using var directory = new TestDirectory(); var album = GalleryTestAlbum.Create(directory, images: true);
        var model = new AlbumGalleryViewModel(await AlbumGalleryStore.OpenAsync(album));
        using var viewer = new PhotoViewer(model); var window = new Window { Content = viewer, Width = 800, Height = 600 };
        try
        {
            window.Show(); model.Open(model.VisibleItems[0].Best); window.UpdateLayout();
            await GalleryViewTests.WaitUntil(() => viewer.FindControl<Image>("Picture")!.Source is not null);
            var host = viewer.FindControl<Grid>("Viewport")!;
            var scroll = host.GestureRecognizers.OfType<ScrollGestureRecognizer>().Single();
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
            Send(scroll, "PointerPressedInternal", Press(host, pointer, new Point(400, 250)));
            Send(scroll, "PointerMovedInternal", Move(host, pointer, new Point(394, 250)));
            Assert.True(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            if (cancel) scroll.GetType().GetMethod("PointerCaptureLost", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scroll, [pointer]);
            Send(scroll, "PointerReleasedInternal", Release(host, pointer, new Point(394, 250)));
            Assert.False(viewer.FindControl<Canvas>("SwipeLayer")!.IsVisible);
            Assert.Equal(cancel ? "p2" : "p3", model.CurrentPhoto!.Id);
        }
        finally { window.Close(); }
    }
    private static PointerPressedEventArgs Press(Control host, Pointer pointer, Point point) => new(host, pointer, host, point, 100,
        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None);
    private static PointerReleasedEventArgs Release(Control host, Pointer pointer, Point point) => new(host, pointer, host, point, 200,
        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left);
    private static PointerEventArgs Move(Control host, Pointer pointer, Point point) => new(InputElement.PointerMovedEvent, host, pointer, host, point, 150,
        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None);
    private static void Send(GestureRecognizer recognizer, string method, PointerEventArgs args) => typeof(GestureRecognizer)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(recognizer, [args]);
}
