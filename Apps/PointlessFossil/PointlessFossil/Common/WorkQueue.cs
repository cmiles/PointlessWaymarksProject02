using System.Collections.Concurrent;

namespace PointlessFossil.Common;

public class WorkQueue<T>
{
    private readonly BlockingCollection<(DateTime created, T job)> _jobs = new();
    private readonly List<(DateTime created, T job)> _pausedQueue = [];

    public WorkQueue(bool suspended = false)
    {
        Suspended = suspended;
        var thread = new Thread(OnStart) { IsBackground = true };
        thread.Start();
    }

    public Func<T, Task>? Processor { get; set; }
    public bool Suspended { get; private set; }

    public void Enqueue(T job)
    {
        if (Suspended) _pausedQueue.Add((DateTime.Now, job));
        else _jobs.Add((DateTime.Now, job));
    }

    private void OnStart()
    {
        foreach (var job in _jobs.GetConsumingEnumerable(CancellationToken.None))
        {
            try
            {
                if (Suspended)
                    _pausedQueue.Add(job);
                else
                    Processor?.Invoke(job.job).Wait();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WorkQueue] Error: {ex.Message}");
            }
        }
    }

    public void Suspend(bool suspend)
    {
        Suspended = suspend;
        if (!Suspended && _pausedQueue.Count != 0)
        {
            _pausedQueue.OrderBy(x => x.created).ToList().ForEach(x => _jobs.Add(x));
            _pausedQueue.Clear();
        }
    }
}
