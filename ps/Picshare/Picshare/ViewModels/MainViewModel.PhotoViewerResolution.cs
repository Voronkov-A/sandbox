using Avalonia;
using Avalonia.Threading;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel
{
    private bool _photoViewerZoomed;
    private CancellationTokenSource? _photoViewerResolutionCancellation;
    private AlbumImageBitmapLease? _photoViewerFitImageLease;
    public bool IsPhotoViewerResolutionChange { get; private set; }
    public PixelSize PhotoViewerOriginalPixelSize => _photoViewerImageLease?.OriginalPixelSize
        ?? PhotoViewerImage?.PixelSize ?? default;

    public void SetPhotoViewerViewportSize(int pixelWidth, int pixelHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 ||
            !_imageCache.SetPhotoViewerViewport(new PixelSize(pixelWidth, pixelHeight), IsPhotoViewerStretchToFitAspectRatioMode)) return;

        // Cancel UI requests as well as decodes. A completion already queued for the UI
        // must not apply an image from the previous viewport generation.
        CancelPhotoViewerLoad();
        SetPhotoViewerImageLease(null);
        SetPreviousRecentPhotoIconImageLease(null);
        Interlocked.Increment(ref _previousRecentPhotoIconImageLoadVersion);
        _albumImageListLoader.InvalidatePhotoViewerBitmaps(GetMaximumParallelism());
        if (IsPhotoViewerVisible && _selectedViewedPhoto is { } photo)
        {
            _photoViewerCancellation = new CancellationTokenSource();
            _ = ReloadPhotoViewerBitmapAsync(photo, _photoViewerCancellation);
            _ = LoadPreviousRecentPhotoIconImageAsync();
        }
    }

    private async Task ReloadPhotoViewerBitmapAsync(AlbumPhotoViewModel photo, CancellationTokenSource cancellation)
    {
        PhotoViewerStatus = "Loading";
        try
        {
            var image = await LoadPhotoViewerOriginalWithFallbackAsync(photo, cancellation);
            if (!ReferenceEquals(_photoViewerCancellation, cancellation)) { image.Dispose(); return; }
            SetPhotoViewerImageLease(image);
            PhotoViewerStatus = "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_photoViewerCancellation, cancellation)) PhotoViewerStatus = ex.Message;
        }
    }

    public void SetPhotoViewerZoomed(bool zoomed)
    {
        if (_photoViewerZoomed == zoomed || !IsPhotoViewerVisible || _selectedViewedPhoto is not { } photo ||
            _photoViewerImageLease is not { HasOriginalPixelSize: true } || _photoViewerCancellation is null) return;
        _photoViewerZoomed = zoomed;
        CancelPhotoViewerResolutionLoad();
        if (!zoomed)
        {
            // Keep the small fit lease during zoom so returning to fit can release the
            // ephemeral original immediately, even if the cache evicted the fit entry.
            if (_photoViewerFitImageLease is { } fit)
            {
                _photoViewerFitImageLease = null;
                IsPhotoViewerResolutionChange = true;
                try { SetPhotoViewerImageLease(fit); }
                finally { IsPhotoViewerResolutionChange = false; }
            }
            return;
        }
        if (_photoViewerImageLease.Bitmap.PixelSize == _photoViewerImageLease.OriginalPixelSize) return;
        _photoViewerResolutionCancellation = CancellationTokenSource.CreateLinkedTokenSource(_photoViewerCancellation.Token);
        _ = LoadPhotoViewerZoomBitmapAsync(photo, _photoViewerResolutionCancellation);
    }

    private async Task LoadPhotoViewerZoomBitmapAsync(AlbumPhotoViewModel photo, CancellationTokenSource cancellation)
    {
        try
        {
            var image = await _imageCache.LoadPhotoViewerBitmapAsync(photo.AlbumId, GetFullPhotoCacheFileName(photo),
                photo.DownloadUrl, _imageHttpClient, AlbumImageCacheReadMode.Eager, 2, photo.RotationDegrees,
                cancellation.Token, fullResolution: true);
            if (!ReferenceEquals(_photoViewerResolutionCancellation, cancellation) ||
                !ReferenceEquals(_selectedViewedPhoto, photo) || !IsPhotoViewerVisible)
            { image.Dispose(); return; }
            _photoViewerFitImageLease = _photoViewerImageLease;
            _photoViewerImageLease = null; // Transfer the fit lease; the source swap must not dispose it.
            IsPhotoViewerResolutionChange = true;
            try { SetPhotoViewerImageLease(image); }
            finally { IsPhotoViewerResolutionChange = false; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { DiagnosticLogging.LogException(ex); }
    }

    private void CancelPhotoViewerResolutionLoad()
    {
        var cancellation = _photoViewerResolutionCancellation;
        _photoViewerResolutionCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
    }

    partial void OnPhotoViewerRotationDegreesChanged(int value)
    {
        if (_photoViewerCancellation is not { } session || _selectedViewedPhoto is not { } photo ||
            _photoViewerImageLease is null) return;
        // Defer until the rotation command finishes. Opening another photo may set its
        // rotation before replacing the previous image; that case needs no extra load.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsPhotoViewerVisible || !ReferenceEquals(_photoViewerCancellation, session) ||
                !ReferenceEquals(_selectedViewedPhoto, photo) || _photoViewerImageLease is null ||
                PhotoViewerRotationDegrees != value) return;
            CancelPhotoViewerLoad();
            _photoViewerCancellation = new CancellationTokenSource();
            _ = ReloadPhotoViewerBitmapAsync(photo, _photoViewerCancellation);
        }, DispatcherPriority.Background);
    }
}
