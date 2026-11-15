using System.Collections.ObjectModel;

namespace PointlessFossil.Common;

public static class CollectionExtensions
{
    public static async Task AddOnUiThread<T>(this ObservableCollection<T> collection, T item)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        collection.Add(item);
    }

    public static async Task AddOnUiThread<T>(this ObservableCollection<T> collection, IEnumerable<T> items)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        foreach (var item in items)
        {
            collection.Add(item);
        }
    }

    public static async Task ClearOnUiThread<T>(this ObservableCollection<T> collection)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        collection.Clear();
    }

    public static async Task RemoveOnUiThread<T>(this ObservableCollection<T> collection, T item)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        collection.Remove(item);
    }
}
