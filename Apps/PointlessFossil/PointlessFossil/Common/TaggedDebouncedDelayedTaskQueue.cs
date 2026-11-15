using System.Collections.Concurrent;

namespace PointlessFossil.Common;

public class TaggedDebouncedDelayedTaskQueue
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _debounceTokens = new();
    private readonly List<TaggedDebouncedDelayedRequest> _pausedQueue = [];
    private readonly BlockingCollection<TaggedDebouncedDelayedRequest> _requests = [];
    private bool _suspended;

    public TaggedDebouncedDelayedTaskQueue(bool suspended = false)
    {
        _suspended = suspended;
        var requestThread = new Thread(OnRequestQueueStart) { IsBackground = true };
        requestThread.Start();
    }

    public LimitedConcurrentQueue<string> DebouncedRecord { get; set; } = new(255);
    public int DebounceMilliseconds { get; set; } = 350;
    public LimitedConcurrentQueue<string> RunRecord { get; set; } = new(255);

    public void Enqueue(TaggedDebouncedDelayedRequest job)
    {
        if (_suspended) _pausedQueue.Add(job);
        else _requests.Add(job);
    }

    private void ScheduleJob(int millisecondsDelay, TaggedDebouncedDelayedRequest job)
    {
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(millisecondsDelay);
                var runTime = DateTimeOffset.Now;
                if (job.TaskFunc != null)
                {
                    await job.TaskFunc.Invoke($"{job.Source} - Created {job.CreatedOn}, Run {runTime}");
                    RunRecord.Enqueue($"{job.Source} - Created {job.CreatedOn}, Run {runTime}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TaggedDebouncedQueue] ScheduleJob error: {ex.Message}");
            }
        });
    }

    private void OnRequestQueueStart()
    {
        foreach (var job in _requests.GetConsumingEnumerable(CancellationToken.None))
        {
            try
            {
                var runTime = DateTimeOffset.Now;

                if (_debounceTokens.TryGetValue(job.Tag, out var existingTime))
                {
                    if (existingTime > runTime)
                    {
                        DebouncedRecord.Enqueue($"{job.Source} - Requested {job.CreatedOn}, Debounced {runTime}");
                        continue;
                    }

                    ScheduleJob(DebounceMilliseconds, job);
                    _debounceTokens[job.Tag] = runTime.AddMilliseconds(DebounceMilliseconds);
                }
                else
                {
                    ScheduleJob(DebounceMilliseconds, job);
                    _debounceTokens.TryAdd(job.Tag, runTime.AddMilliseconds(DebounceMilliseconds));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TaggedDebouncedQueue] OnRequestQueueStart error: {ex.Message}");
            }
        }
    }

    public void Suspend(bool suspend)
    {
        _suspended = suspend;
        if (!_suspended && _pausedQueue.Any())
        {
            _pausedQueue.ForEach(x => _requests.Add(x));
            _pausedQueue.Clear();
        }
    }
}
