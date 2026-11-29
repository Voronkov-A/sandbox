using Avalonia;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Albuminator.Services;

namespace Albuminator.Views;

public partial class PhotoViewer
{
    private bool _pinching;
    private double _pinchZoom;
    private Vector _pinchPan;
    private Point _pinchAnchor;
    private Point _touchStart;

    private void ConfigureTouch()
    {
        var pinch = new TapFriendlyPinch { Multiple = () => { CancelSwipe(); _dragged = true; } };
        Viewport.GestureRecognizers.Add(pinch);
        Viewport.GestureRecognizers.Add(new SwipeScroll
        {
            CanHorizontallyScroll = true, CanVerticallyScroll = true, IsScrollInertiaEnabled = false,
            Start = e => { if (pinch.HadMultiple) return; _touchStart = e.GetPosition(Viewport); _dragged = false; BeginSwipe(_touchStart); },
            Move = e =>
            {
                if (pinch.HadMultiple) { CancelSwipe(); return; }
                Vector delta = e.GetPosition(Viewport) - _touchStart;
                _dragged |= delta.Length >= 6; if (_zoom <= 1) UpdateSwipe(delta);
            },
            Cancel = CancelSwipe,
            Release = e =>
            {
                if (pinch.HadMultiple) { CancelSwipe(); return; }
                if (_dragged) { e.PreventGestureRecognition(); e.Handled = true; }
                CompleteSwipe();
            }
        });
        Viewport.AddHandler(Gestures.PinchEvent, (_, e) =>
        {
            if (_fit is null) return;
            if (!_pinching)
            { _pinching = true; CancelSwipe(); _pinchZoom = _zoom; _pinchPan = _pan; _pinchAnchor = e.ScaleOrigin; }
            if (!double.IsFinite(e.Scale) || e.Scale <= 0) return;
            var zoom = Math.Clamp(_pinchZoom * e.Scale, 1, 8);
            _pan = ViewerGeometry.AnchoredPan(_pinchPan, _pinchAnchor, Viewport.Bounds.Size, _pinchZoom, zoom)
                + (e.ScaleOrigin - _pinchAnchor);
            _zoom = zoom;
            if (zoom <= 1) { _pan = default; ReleaseFull(); }
            else EnsureFullResolution();
            ApplyGeometry(); e.Handled = true;
        });
        Viewport.AddHandler(Gestures.PinchEndedEvent, (_, _) => _pinching = false);
        Viewport.AddHandler(Gestures.ScrollGestureEvent, (_, e) =>
        { if (!_pinching && _zoom > 1) { _pan -= e.Delta; ApplyGeometry(); } e.Handled = true; });
        Viewport.Tapped += (_, e) => { if (!_mouseInput && !_pinching && !_dragged && !pinch.HadMultiple) ToggleActions(); e.Handled = true; };
    }

    // A one-contact release must remain eligible for a tap. The stock pinch recognizer claims it.
    private sealed class TapFriendlyPinch : PinchGestureRecognizer
    {
        private readonly HashSet<IPointer> _contacts = [];
        public bool HadMultiple { get; private set; }
        public Action? Multiple { get; init; }
        protected override void PointerPressed(PointerPressedEventArgs e)
        {
            if (e.Pointer.Type is PointerType.Touch or PointerType.Pen)
            { _contacts.Add(e.Pointer); HadMultiple |= _contacts.Count > 1; if (HadMultiple) Multiple?.Invoke(); }
            base.PointerPressed(e);
        }
        protected override void PointerReleased(PointerReleasedEventArgs e)
        {
            if (HadMultiple) { base.PointerReleased(e); e.PreventGestureRecognition(); }
            else base.PointerCaptureLost(e.Pointer);
            Remove(e.Pointer);
        }
        protected override void PointerCaptureLost(IPointer pointer) { base.PointerCaptureLost(pointer); Remove(pointer); }
        private void Remove(IPointer pointer) { _contacts.Remove(pointer); if (_contacts.Count == 0) HadMultiple = false; }
    }
    private sealed class SwipeScroll : ScrollGestureRecognizer
    {
        private readonly HashSet<IPointer> _contacts = [];
        public Action<PointerPressedEventArgs>? Start { get; init; }
        public Action<PointerEventArgs>? Move { get; init; }
        public Action? Cancel { get; init; }
        public Action<PointerReleasedEventArgs>? Release { get; init; }
        protected override void PointerPressed(PointerPressedEventArgs e)
        {
            Cancel?.Invoke();
            if (e.Pointer.Type is PointerType.Touch or PointerType.Pen) _contacts.Add(e.Pointer);
            base.PointerPressed(e); if (_contacts.Count == 1) Start?.Invoke(e);
        }
        protected override void PointerMoved(PointerEventArgs e) { base.PointerMoved(e); if (_contacts.Contains(e.Pointer)) Move?.Invoke(e); }
        protected override void PointerReleased(PointerReleasedEventArgs e)
        {
            if (_contacts.Contains(e.Pointer)) { Move?.Invoke(e); Release?.Invoke(e); }
            base.PointerReleased(e); _contacts.Remove(e.Pointer);
        }
        protected override void PointerCaptureLost(IPointer pointer) { Cancel?.Invoke(); base.PointerCaptureLost(pointer); _contacts.Remove(pointer); }
    }
}
