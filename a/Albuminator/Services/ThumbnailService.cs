using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Albuminator.Services;

public sealed class ThumbnailService : IDisposable
{
    private readonly BoundedLruCache<string, byte[]> _thumbnails;
    private readonly BoundedLruCache<string, SharedBitmap> _bitmaps;
    private readonly SemaphoreSlim _workers = new(2);
    private bool _disposed;
    private readonly int _maximumSide;

    public ThumbnailService(long thumbnailBytes = 16 * 1024 * 1024, long bitmapBytes = 32 * 1024 * 1024, int maximumSide = 128)
    {
        _maximumSide = maximumSide;
        _thumbnails = new(thumbnailBytes);
        _bitmaps = new(bitmapBytes, bitmap => bitmap.Release());
    }

    // This fast path does no I/O, decoding, waiting, or background scheduling.
    public BitmapLease? TryAcquireCached(string path, int relativeRotation = 0)
    {
        Dispatcher.UIThread.VerifyAccess();
        return !_disposed && _bitmaps.TryGet(Key(path, relativeRotation), out var bitmap) ? bitmap.Acquire() : null;
    }

    public async Task<BitmapLease> LoadAsync(string path, CancellationToken cancellationToken, int relativeRotation = 0)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var key = Key(path, relativeRotation);
        if (TryAcquireCached(path, relativeRotation) is { } cached) return cached;

        await _workers.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (TryAcquireCached(path, relativeRotation) is { } alreadyLoaded) return alreadyLoaded;
            _thumbnails.TryGet(key, out var encoded);
            var result = await Task.Run(() =>
            {
                var bytes = encoded ?? ThumbnailDecoder.Create(path, cancellationToken, _maximumSide, relativeRotation);
                cancellationToken.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(bytes, writable: false);
                return (Bytes: bytes, Bitmap: new Bitmap(stream));
            }, cancellationToken);

            // A canceled/recycled row must never receive a late result, including after shutdown.
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                result.Bitmap.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
                throw new ObjectDisposedException(nameof(ThumbnailService));
            }
            if (TryAcquireCached(path, relativeRotation) is { } duplicate)
            {
                result.Bitmap.Dispose();
                return duplicate;
            }
            _thumbnails.Set(key, result.Bytes, result.Bytes.Length);
            var shared = new SharedBitmap(result.Bitmap);
            var lease = shared.Acquire();
            _bitmaps.Set(key, shared, (long)result.Bitmap.PixelSize.Width * result.Bitmap.PixelSize.Height * 4);
            return lease;
        }
        finally { _workers.Release(); }
    }

    private static string Key(string path, int rotation) => rotation == 0 ? path : path + "\0" + rotation;

    public void Dispose()
    {
        Dispatcher.UIThread.VerifyAccess();
        _disposed = true;
        _bitmaps.Dispose();
        _thumbnails.Dispose();
    }

    internal sealed class SharedBitmap(Bitmap bitmap)
    {
        private int _references = 1; // cache ownership
        public Bitmap Bitmap { get; } = bitmap;
        public BitmapLease Acquire() { _references++; return new BitmapLease(this); }
        public void Release() { if (--_references == 0) Bitmap.Dispose(); }
    }

    public sealed class BitmapLease : IDisposable
    {
        private SharedBitmap? _owner;
        internal BitmapLease(SharedBitmap owner) => _owner = owner;
        public Bitmap Bitmap => (_owner ?? throw new ObjectDisposedException(nameof(BitmapLease))).Bitmap;
        public void Dispose() { var owner = _owner; _owner = null; owner?.Release(); }
    }
}
