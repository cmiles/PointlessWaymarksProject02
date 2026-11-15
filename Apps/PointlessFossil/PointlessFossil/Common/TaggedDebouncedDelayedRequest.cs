namespace PointlessFossil.Common;

public class TaggedDebouncedDelayedRequest
{
    public DateTimeOffset CreatedOn { get; } = DateTimeOffset.Now;
    public string Source { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public Func<string, Task>? TaskFunc { get; set; }
}
