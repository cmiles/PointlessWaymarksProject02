using PointlessFossil.Common;
using PointlessFossil.Services;

namespace PointlessFossil.Controls;

public class FauxFossilConsoleContext : ObservableObject
{
    private string _consoleInput = string.Empty;
    private bool _historyVisible;
    private string _targetDirectory = string.Empty;

    public FauxFossilConsoleContext()
    {
        StatusContext = new StatusControlContext();
        ProcessRunner = new FossilProcessRunner();

        SendInputCommand = new RelayCommand(async () => await SendInput());
        SendInputWithEnterCommand = new RelayCommand(async () => await SendInputWithEnter());
        ShowFauxConsoleHistoryCommand = new RelayCommand(() => HistoryVisible = true);
        CloseHistoryCommand = new RelayCommand(() => HistoryVisible = false);
    }

    public string ConsoleInput
    {
        get => _consoleInput;
        set => SetProperty(ref _consoleInput, value);
    }

    public bool HistoryVisible
    {
        get => _historyVisible;
        set => SetProperty(ref _historyVisible, value);
    }

    public FossilProcessRunner ProcessRunner { get; }
    public StatusControlContext StatusContext { get; set; }

    public string TargetDirectory
    {
        get => _targetDirectory;
        set => SetProperty(ref _targetDirectory, value);
    }

    public RelayCommand SendInputCommand { get; }
    public RelayCommand SendInputWithEnterCommand { get; }
    public RelayCommand ShowFauxConsoleHistoryCommand { get; }
    public RelayCommand CloseHistoryCommand { get; }

    public event EventHandler<FauxConsoleCommandFinishedEventArgs>? CommandFinished;

    public async Task SendInput()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        if (ProcessRunner.FossilProcess is null || ProcessRunner.FossilProcess.HasExited)
        {
            var toRun = ConsoleInput;
            if (toRun.StartsWith("fossil", StringComparison.OrdinalIgnoreCase)) toRun = toRun[6..];
            toRun = toRun.Trim();
            ConsoleInput = string.Empty;
            await RunCommand(FossilExecutable.ResolveFossilExecutable(), [toRun], TargetDirectory);
            return;
        }

        await ProcessRunner.WriteAsync(ConsoleInput);
        ConsoleInput = string.Empty;
    }

    public async Task SendInputWithEnter()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var hasExited = true;
        try
        {
            hasExited = ProcessRunner.FossilProcess is null || ProcessRunner.FossilProcess.HasExited;
        }
        catch { }

        if (hasExited)
        {
            var toRun = ConsoleInput;
            if (toRun.StartsWith("fossil", StringComparison.OrdinalIgnoreCase)) toRun = toRun[6..];
            toRun = toRun.Trim();
            ConsoleInput = string.Empty;
            await RunCommand(FossilExecutable.ResolveFossilExecutable(), [toRun], TargetDirectory);
            return;
        }

        ConsoleInput += "\n";
        await ProcessRunner.WriteAsync(ConsoleInput);
        ConsoleInput = string.Empty;
    }

    public async Task<int> RunCommand(string command, List<string> argumentSets, string workingDirectory)
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var result = 1;
        foreach (var loopArgument in argumentSets)
        {
            result = await ProcessRunner.RunAsync(command, loopArgument, workingDirectory);
            CommandFinished?.Invoke(this, new FauxConsoleCommandFinishedEventArgs(command, loopArgument, workingDirectory));
            if (result != 0)
            {
                return result;
            }
        }

        return result;
    }
}
