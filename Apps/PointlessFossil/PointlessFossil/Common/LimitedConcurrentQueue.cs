using System.Collections.Concurrent;

namespace PointlessFossil.Common;

public class LimitedConcurrentQueue<T>(int limit) : ConcurrentQueue<T>
{
    private readonly object _lockObject = new();

    public int Limit { get; set; } = limit;

    public new void Enqueue(T item)
    {
        if (Limit <= 0) return;

        base.Enqueue(item);
        lock (_lockObject)
        {
            while (Count > Limit) TryDequeue(out _);
        }
    }
}
