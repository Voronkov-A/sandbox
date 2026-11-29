using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Albuminator.Collections;

public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    public void AddRange(IEnumerable<T> items)
    {
        CheckReentrancy();
        foreach (var item in items) Items.Add(item);
        NotifyReset();
    }

    public void RemoveRange(IEnumerable<T> items)
    {
        CheckReentrancy();
        var removed = items.ToHashSet();
        for (var i = Items.Count - 1; i >= 0; i--)
            if (removed.Contains(Items[i])) Items.RemoveAt(i);
        NotifyReset();
    }

    private void NotifyReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
