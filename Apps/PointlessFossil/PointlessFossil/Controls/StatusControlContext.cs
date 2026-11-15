using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class StatusControlContext : ObservableObject
{
    private bool _blockUi;
    private string _blockUiMessage = "Working...";
    private bool _toastVisible;
    private string _toastMessage = string.Empty;
    private string _toastType = "Info";
    private int _countOfRunningBlockingTasks;
    private CancellationTokenSource? _toastCts;

    // Message box
    private bool _messageBoxVisible;
    private string _messageBoxTitle = string.Empty;
    private string _messageBoxMessage = string.Empty;
    private TaskCompletionSource<string>? _messageBoxTcs;

    // String entry
    private bool _stringEntryVisible;
    private string _stringEntryTitle = string.Empty;
    private string _stringEntryMessage = string.Empty;
    private string _stringEntryUserText = string.Empty;
    private TaskCompletionSource<(bool, string)>? _stringEntryTcs;

    public StatusControlContext()
    {
        UserMessageBoxResponseCommand = new RelayCommand<string>(response =>
        {
            MessageBoxVisible = false;
            _messageBoxTcs?.TrySetResult(response ?? "OK");
        });

        UserStringEntryApprovedResponseCommand = new RelayCommand(() =>
        {
            StringEntryVisible = false;
            _stringEntryTcs?.TrySetResult((true, StringEntryUserText));
        });

        UserStringEntryCancelledResponseCommand = new RelayCommand(() =>
        {
            StringEntryVisible = false;
            _stringEntryTcs?.TrySetResult((false, string.Empty));
        });
    }

    public bool BlockUi
    {
        get => _blockUi;
        set => SetProperty(ref _blockUi, value);
    }

    public string BlockUiMessage
    {
        get => _blockUiMessage;
        set => SetProperty(ref _blockUiMessage, value);
    }

    public bool ToastVisible
    {
        get => _toastVisible;
        set => SetProperty(ref _toastVisible, value);
    }

    public string ToastMessage
    {
        get => _toastMessage;
        set => SetProperty(ref _toastMessage, value);
    }

    public string ToastType
    {
        get => _toastType;
        set => SetProperty(ref _toastType, value);
    }

    public bool MessageBoxVisible
    {
        get => _messageBoxVisible;
        set => SetProperty(ref _messageBoxVisible, value);
    }

    public string MessageBoxTitle
    {
        get => _messageBoxTitle;
        set => SetProperty(ref _messageBoxTitle, value);
    }

    public string MessageBoxMessage
    {
        get => _messageBoxMessage;
        set => SetProperty(ref _messageBoxMessage, value);
    }

    public bool StringEntryVisible
    {
        get => _stringEntryVisible;
        set => SetProperty(ref _stringEntryVisible, value);
    }

    public string StringEntryTitle
    {
        get => _stringEntryTitle;
        set => SetProperty(ref _stringEntryTitle, value);
    }

    public string StringEntryMessage
    {
        get => _stringEntryMessage;
        set => SetProperty(ref _stringEntryMessage, value);
    }

    public string StringEntryUserText
    {
        get => _stringEntryUserText;
        set => SetProperty(ref _stringEntryUserText, value);
    }

    public RelayCommand<string> UserMessageBoxResponseCommand { get; }
    public RelayCommand UserStringEntryApprovedResponseCommand { get; }
    public RelayCommand UserStringEntryCancelledResponseCommand { get; }

    public void Progress(string message)
    {
        BlockUiMessage = message;
    }

    public async Task ToastSuccess(string message)
    {
        await ShowToast(message, "Success");
    }

    public async Task ToastError(string message)
    {
        await ShowToast(message, "Error");
    }

    public async Task ToastWarning(string message)
    {
        await ShowToast(message, "Warning");
    }

    public async Task ToastInfo(string message)
    {
        await ShowToast(message, "Info");
    }

    private async Task ShowToast(string message, string type)
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastMessage = message;
        ToastType = type;
        ToastVisible = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, token);
                if (!token.IsCancellationRequested)
                {
                    await ThreadSwitcher.ResumeForegroundAsync();
                    ToastVisible = false;
                }
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    public async Task RunBlockingTask(Func<Task> toRun)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        _countOfRunningBlockingTasks++;
        BlockUi = true;

        try
        {
            await Task.Run(toRun);
        }
        catch (Exception ex)
        {
            await ToastError($"Error: {ex.Message}");
        }
        finally
        {
            await ThreadSwitcher.ResumeForegroundAsync();
            _countOfRunningBlockingTasks--;
            if (_countOfRunningBlockingTasks <= 0)
            {
                _countOfRunningBlockingTasks = 0;
                BlockUi = false;
            }
        }
    }

    public void RunBlockingAction(Action toRun)
    {
        _ = RunBlockingTask(() =>
        {
            toRun();
            return Task.CompletedTask;
        });
    }

    public void RunNonBlockingAction(Action toRun)
    {
        Task.Run(() =>
        {
            try
            {
                toRun();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RunNonBlockingAction] error: {ex.Message}");
            }
        });
    }

    public void RunNonBlockingTask(Func<Task> toRun)
    {
        Task.Run(async () =>
        {
            try
            {
                await toRun();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RunNonBlockingTask] error: {ex.Message}");
            }
        });
    }

    public void RunFireAndForgetBlockingTask(Func<Task> toRun)
    {
        _ = RunBlockingTask(toRun);
    }

    public async Task ShowMessageWithOkButton(string title, string message)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        MessageBoxTitle = title;
        MessageBoxMessage = message;
        _messageBoxTcs = new TaskCompletionSource<string>();
        MessageBoxVisible = true;

        await _messageBoxTcs.Task;
    }

    public async Task<(bool, string)> ShowStringEntry(string title, string message, string defaultText)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        StringEntryTitle = title;
        StringEntryMessage = message;
        StringEntryUserText = defaultText ?? string.Empty;
        _stringEntryTcs = new TaskCompletionSource<(bool, string)>();
        StringEntryVisible = true;

        return await _stringEntryTcs.Task;
    }
}
