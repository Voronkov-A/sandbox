using Avalonia;
using SkiaSharp;

namespace Picshare.Services;

public sealed partial class ImageCacheService
{
    private PixelSize _viewerViewport;
    private bool _viewerStretchToFit;
    private CancellationTokenSource _viewerBitmapLifetime = new();
    private long _viewerBitmapGeneration;

    public PixelSize PhotoViewerViewport
    {
        get { lock (_memoryCacheSync) return _viewerViewport; }
    }

    /// <summary>Invalidates decoded originals, including work already in flight. Encoded caches remain usable.</summary>
    public bool SetPhotoViewerViewport(PixelSize viewport, bool stretchToFit = false)
    {
        CancellationTokenSource previous;
        lock (_memoryCacheSync)
        {
            if (_viewerViewport == viewport && _viewerStretchToFit == stretchToFit) return false;
            _viewerViewport = viewport;
            _viewerStretchToFit = stretchToFit;
            _viewerBitmapGeneration++;
            previous = _viewerBitmapLifetime;
            _viewerBitmapLifetime = new CancellationTokenSource();
            foreach (var key in _bitmapCache.Keys.Where(key => key.Kind == AlbumImageCacheKind.OriginalImage).ToArray())
                RemoveBitmapCacheNoLock(key);
        }
        previous.Cancel();
        previous.Dispose();
        return true;
    }

    public async Task<AlbumImageBitmapLease> LoadPhotoViewerBitmapAsync(
        string albumId, string cacheFileName, string downloadUrl, HttpClient httpClient,
        AlbumImageCacheReadMode readMode, int cachePriority, int rotationDegrees,
        CancellationToken cancellationToken, bool fullResolution = false)
    {
        return (await LoadPhotoViewerBitmapCoreAsync(albumId, cacheFileName, downloadUrl, httpClient,
            readMode, cachePriority, rotationDegrees, cancellationToken, fullResolution, warmOnly: false).ConfigureAwait(false))!;
    }

    private async Task<AlbumImageBitmapLease?> LoadPhotoViewerBitmapCoreAsync(
        string albumId, string cacheFileName, string downloadUrl, HttpClient httpClient,
        AlbumImageCacheReadMode readMode, int cachePriority, int rotationDegrees,
        CancellationToken cancellationToken, bool fullResolution, bool warmOnly)
    {
        PixelSize viewport;
        bool stretchToFit;
        long generation;
        CancellationTokenSource cancellation;
        var variant = 1 + (Math.Abs(rotationDegrees % 180) == 90 ? 1 : 0);
        lock (_memoryCacheSync)
        {
            cancellationToken.ThrowIfCancellationRequested();
            viewport = _viewerViewport;
            stretchToFit = _viewerStretchToFit;
            generation = _viewerBitmapGeneration;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _viewerBitmapLifetime.Token);
            if (!fullResolution && TryGetBitmapCache(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage,
                    readMode, out var cached, variant))
            {
                cancellation.Dispose();
                return cached;
            }
        }
        using (cancellation)
        {
            var token = cancellation.Token;
            for (var attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                using var encoded = await GetEncodedImageBytesAsync(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage,
                    readMode, cachePriority, () => OpenSeekableSourceStreamAsync(downloadUrl, httpClient, token), token);
                AlbumImageBitmapLease? decoded;
                try
                {
                    await DecodeGate.WaitAsync(token);
                    try
                    {
                        decoded = await Task.Run(() =>
                        {
                            using var stream = encoded.Bytes.OpenReadStream();
                            using var input = new SKManagedStream(stream, disposeManagedStream: false);
                            using var codec = SKCodec.Create(input) ?? throw new InvalidOperationException("The photo could not be decoded.");
                            if (warmOnly && !CanWarmViewerBitmap(albumId, PhotoImageDecoder.GetViewerDecodeSize(codec, viewport,
                                    rotationDegrees, stretchToFit), readMode, cachePriority)) return null;
                            var result = PhotoImageDecoder.DecodeViewer(codec, fullResolution ? default : viewport,
                                rotationDegrees, stretchToFit, token);
                            return AlbumImageBitmapLease.CreateEphemeral(result.Bitmap, result.ExifOrientation, result.OriginalPixelSize);
                        }, token);
                    }
                    finally { DecodeGate.Release(); }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (encoded.IsCached)
                {
                    RemoveCacheEntry(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage);
                    if (readMode != AlbumImageCacheReadMode.Lookup && attempt == 0) continue;
                    throw new AlbumImageCacheEntryInvalidException(AlbumImageCacheKind.OriginalImage, ex);
                }

                lock (_memoryCacheSync)
                {
                    if (token.IsCancellationRequested || generation != _viewerBitmapGeneration)
                    {
                        decoded?.Dispose();
                        throw new OperationCanceledException(token);
                    }
                    if (decoded is null) return null;
                    // A lookup may decode cached bytes; retain that small bitmap too.
                    if (!fullResolution && TryAddBitmapCache(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage,
                            decoded.Bitmap, readMode == AlbumImageCacheReadMode.Lookup ? AlbumImageCacheReadMode.Eager : readMode,
                            cachePriority, out var cached, decoded.ExifOrientation, decoded.OriginalPixelSize, variant))
                        return cached;
                    return decoded;
                }
            }
        }
    }

    public async Task<bool> WarmPhotoViewerBitmapAsync(
        string albumId, string cacheFileName, string downloadUrl, HttpClient httpClient,
        AlbumImageCacheReadMode readMode, int cachePriority, int rotationDegrees, CancellationToken cancellationToken)
    {
        if (PhotoViewerViewport.Width > 0 && Limits.OriginalImageBitmapMemoryBytes > 0)
        {
            using var bitmap = await LoadPhotoViewerBitmapCoreAsync(albumId, cacheFileName, downloadUrl, httpClient,
                readMode, cachePriority, rotationDegrees, cancellationToken, fullResolution: false, warmOnly: true);
            var variant = 1 + (Math.Abs(rotationDegrees % 180) == 90 ? 1 : 0);
            lock (_memoryCacheSync)
            {
                if (_bitmapCache.ContainsKey(new MemoryCacheKey(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage, variant)))
                    return true;
            }
            return IsEncodedMemoryCacheStored(albumId, cacheFileName, AlbumImageCacheKind.OriginalImage) ||
                GetCachedPath(albumId, cacheFileName) is not null;
        }
        return await WarmOriginalAsync(albumId, cacheFileName, downloadUrl, httpClient, readMode, cachePriority, cancellationToken);
    }

    private bool CanWarmViewerBitmap(string albumId, PixelSize size, AlbumImageCacheReadMode readMode, int priority)
    {
        var bytes = (long)size.Width * size.Height * 4;
        lock (_memoryCacheSync)
        {
            var limit = Limits.OriginalImageBitmapMemoryBytes;
            if (bytes > limit || limit <= 0) return false;
            var occupied = GetBitmapCacheSizeNoLock(albumId, AlbumImageCacheKind.OriginalImage);
            var reclaimable = readMode == AlbumImageCacheReadMode.Lazy ? 0 : _bitmapCache
                .Where(item => item.Key.AlbumId == albumId && item.Key.Kind == AlbumImageCacheKind.OriginalImage &&
                    item.Value.ReferenceCount == 0 && CanEvictForIncomingPriorityNoLock(item.Key, priority))
                .Sum(item => item.Value.EstimatedBytes);
            return occupied - reclaimable + bytes <= limit;
        }
    }
}
