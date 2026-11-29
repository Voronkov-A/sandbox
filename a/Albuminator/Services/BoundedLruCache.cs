namespace Albuminator.Services;

// Owned by the UI thread. Background workers never access the caches.
public sealed class BoundedLruCache<TKey, TValue>(long capacity, Action<TValue>? release = null) : IDisposable
    where TKey : notnull
{
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _recent = [];
    public long Size { get; private set; }
    public int Count => _entries.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (!_entries.TryGetValue(key, out var node)) { value = default!; return false; }
        _recent.Remove(node);
        _recent.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public void Set(TKey key, TValue value, long size)
    {
        if (_entries.Remove(key, out var existing)) Remove(existing);
        var node = _recent.AddFirst(new Entry(key, value, size));
        _entries.Add(key, node);
        Size += size;
        while (Size > capacity && _recent.Last is { } last)
        {
            _entries.Remove(last.Value.Key);
            Remove(last);
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _recent.Remove(node);
        Size -= node.Value.Size;
        release?.Invoke(node.Value.Value);
    }

    public void Dispose()
    {
        foreach (var entry in _recent) release?.Invoke(entry.Value);
        _recent.Clear();
        _entries.Clear();
        Size = 0;
    }

    private sealed record Entry(TKey Key, TValue Value, long Size);
}
