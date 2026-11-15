using System.Windows;

namespace PointlessFossil.Common;

public static class ThreadSwitcher
{
    public static Task ResumeForegroundAsync()
    {
        var dispatcher = Deployment.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            return Task.CompletedTask;

        var tcs = new TaskCompletionSource<bool>();
        dispatcher.BeginInvoke(() => tcs.SetResult(true));
        return tcs.Task;
    }

    public static Task ResumeBackgroundAsync()
    {
        return Task.Run(() => { });
    }
}
