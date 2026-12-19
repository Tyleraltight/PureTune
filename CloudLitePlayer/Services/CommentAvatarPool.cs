using System.IO;
using System.Windows.Media.Imaging;

namespace CloudLitePlayer.Services;

/// <summary>
/// Ephemeral, tightly bounded LRU avatar pool scoped to an open comments overlay.
/// Keeps comment avatars isolated from ImageCacheService cover pools and disk cache.
/// </summary>
public sealed class CommentAvatarPool : IDisposable
{
    public const int MaxEntries = 28;
    public const int DecodeSize = 32;

    private readonly Func<string, CancellationToken, Task<byte[]?>>? _fetchBytes;
    private readonly Dictionary<string, LinkedListNode<(string Key, BitmapImage Image)>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, BitmapImage Image)> _lru = new();
    private readonly SemaphoreSlim _gate = new(3, 3);
    private readonly object _lock = new();
    private bool _disposed;

    public CommentAvatarPool(Func<string, CancellationToken, Task<byte[]?>>? fetchBytes = null)
    {
        _fetchBytes = fetchBytes;
    }

    public int CachedCount
    {
        get
        {
            lock (_lock) return _map.Count;
        }
    }

    public static string NormalizeAvatarUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url[7..];
        if (url.Contains("music.126.net", StringComparison.OrdinalIgnoreCase) &&
            !url.Contains("param=", StringComparison.OrdinalIgnoreCase))
        {
            url += (url.Contains('?') ? "&" : "?") + "param=64y64";
        }
        return url;
    }

    public BitmapImage? TryGet(string? url)
    {
        var key = NormalizeAvatarUrl(url ?? string.Empty);
        if (key.Length == 0) return null;
        lock (_lock)
        {
            if (_disposed || !_map.TryGetValue(key, out var node))
                return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Image;
        }
    }

    public void Put(string url, BitmapImage image)
    {
        var key = NormalizeAvatarUrl(url);
        if (key.Length == 0) return;
        lock (_lock)
        {
            if (_disposed) return;
            if (_map.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                existing.Value = (key, image);
                _lru.AddFirst(existing);
                return;
            }
            var node = _lru.AddFirst((key, image));
            _map[key] = node;
            while (_lru.Count > MaxEntries)
            {
                var last = _lru.Last!;
                _map.Remove(last.Value.Key);
                _lru.RemoveLast();
            }
        }
    }

    public async Task<BitmapImage?> GetOrLoadAsync(string? url, CancellationToken ct)
    {
        var key = NormalizeAvatarUrl(url ?? string.Empty);
        if (key.Length == 0 || _fetchBytes == null) return null;
        if (TryGet(key) is { } hit) return hit;

        bool acquired = false;
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            if (ct.IsCancellationRequested) return null;
            if (TryGet(key) is { } ready) return ready;

            var bytes = await _fetchBytes(key, ct).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0 || ct.IsCancellationRequested) return null;

            var bmp = DecodeAvatar(bytes);
            if (bmp == null) return null;
            Put(key, bmp);
            return bmp;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try { _gate.Release(); }
                catch (ObjectDisposedException) { }
            }
        }
    }

    private static BitmapImage? DecodeAvatar(byte[] bytes)
    {
        try
        {
            using var stream = new TransientStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = DecodeSize;
            bmp.DecodePixelHeight = DecodeSize;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _map.Clear();
            _lru.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _map.Clear();
            _lru.Clear();
        }
        _gate.Dispose();
    }

    // Releases the backing byte array immediately once BitmapImage finishes OnLoad decoding.
    private sealed class TransientStream(byte[] bytes) : Stream
    {
        private MemoryStream? _inner = new(bytes, writable: false);
        private MemoryStream Inner => _inner ?? throw new ObjectDisposedException(nameof(TransientStream));
        public override bool CanRead => _inner != null;
        public override bool CanSeek => _inner != null;
        public override bool CanWrite => false;
        public override long Length => Inner.Length;
        public override long Position { get => Inner.Position; set => Inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => Inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => Inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner?.Dispose();
            _inner = null;
            base.Dispose(disposing);
        }
    }
}
