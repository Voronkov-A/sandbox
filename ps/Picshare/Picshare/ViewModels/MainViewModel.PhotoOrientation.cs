using Avalonia.Media;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel
{
    public ITransform PhotoViewerImageTransform => PhotoDisplayTransform.Create(_photoViewerImageLease?.ExifOrientation ?? 1, PhotoViewerRotationDegrees);
    public bool PhotoViewerImageSwapsAxes => PhotoDisplayTransform.SwapsAxes(_photoViewerImageLease?.ExifOrientation ?? 1, PhotoViewerRotationDegrees);
    public ITransform PreviousRecentPhotoIconTransform => PhotoDisplayTransform.Create(_previousRecentPhotoIconImageLease?.ExifOrientation ?? 1,
        RecentPhotos is { Count: > 1 } ? RecentPhotos[1].Photo.RotationDegrees : 0);
}
