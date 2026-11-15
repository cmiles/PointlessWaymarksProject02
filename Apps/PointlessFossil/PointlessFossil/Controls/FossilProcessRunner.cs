using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class FossilProcessRunner : ObservableObject
{
    private FauxFossilConsoleOutputItem? _activeError;
    private FauxFossilConsoleOutputItem? _activeOutput;
    private Process? _fossilProcess;
    private FauxFossilConsoleOutputItem? _selectedItem;

    public FauxFossilConsoleOutputItem? ActiveError
    {
        get => _activeError;
        set => SetProperty(ref _activeError, value);
    }

    public FauxFossilConsoleOutputItem? ActiveOutput
    {
        get => _activeOutput;
        set => SetProperty(ref _activeOutput, value);
    }

    public ObservableCollection<FossilProcessRunnerHistory> ConsoleHistoryItems { get; set; } = [];

    public Process? FossilProcess
    {
        get => _fossilProcess;
        set => SetProperty(ref _fossilProcess, value);
    }

    public ObservableCollection<FauxFossilConsoleOutputItem> Items { get; set; } = [];

    public FauxFossilConsoleOutputItem? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    public async Task WriteAsync(string input)
    {
        if (FossilProcess is null || FossilProcess.HasExited) return;

        if (ActiveOutput is not null && !string.IsNullOrWhiteSpace(ActiveOutput.Text))
            ActiveOutput = null;
        if (ActiveError is not null && !string.IsNullOrWhiteSpace(ActiveError.Text))
            ActiveError = null;

        var toAdd = new FauxFossilConsoleOutputItem { OutputType = "Input", Text = input };
        await Items.AddOnUiThread(toAdd);
        SelectedItem = toAdd;

        await FossilProcess.StandardInput.WriteLineAsync(input);
        await FossilProcess.StandardInput.FlushAsync();
    }

    public async Task<int> RunAsync(string fileName, string arguments, string workingDirectory)
    {
        FossilProcess = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        if (Items.Any())
        {
            var historyContent = string.Join(Environment.NewLine,
                Items.OrderBy(x => x.CreatedOn).Select(x =>
                    x.OutputType.Equals("Input", StringComparison.OrdinalIgnoreCase) ? "Redacted User Input" : x.Text));

            var historyToAdd = new FossilProcessRunnerHistory
            {
                HistoryContent = historyContent,
                HistoryCreatedOn = Items.Min(x => x.CreatedOn)
            };

            await AddOutputHistoryItem(historyToAdd);
        }

        await Items.ClearOnUiThread();
        ActiveOutput = null;
        ActiveError = null;

        FossilProcess.Start();

        var startToAdd = new FauxFossilConsoleOutputItem
            { OutputType = "Start", Text = $"Started Process Id {FossilProcess.Id}" };
        await Items.AddOnUiThread(startToAdd);
        SelectedItem = startToAdd;

        var commandToAdd = new FauxFossilConsoleOutputItem
            { OutputType = "Start", Text = $"{workingDirectory}  {fileName} {arguments}" };
        await Items.AddOnUiThread(commandToAdd);
        SelectedItem = commandToAdd;

        var outputTask = ReadStandardOutputAsync(FossilProcess.StandardOutput);
        var errorTask = ReadErrorOutputAsync(FossilProcess.StandardError);

        await FossilProcess.WaitForExitAsync();
        await Task.WhenAll(outputTask, errorTask);

        var exitToAdd = new FauxFossilConsoleOutputItem
            { OutputType = "Exit", Text = $"Exit Code {FossilProcess.ExitCode}" };
        await Items.AddOnUiThread(exitToAdd);
        SelectedItem = exitToAdd;

        return FossilProcess.ExitCode;
    }

    private async Task AddOutputHistoryItem(FossilProcessRunnerHistory toAdd)
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        ConsoleHistoryItems.Add(toAdd);
        var index = ConsoleHistoryItems.IndexOf(toAdd);
        if (index > 0) ConsoleHistoryItems.Move(index, 0);

        if (ConsoleHistoryItems.Count > 512)
        {
            for (var i = ConsoleHistoryItems.Count - 1; i >= 512; i--)
                ConsoleHistoryItems.RemoveAt(i);
        }
    }

    private async Task ReadStandardOutputAsync(StreamReader reader)
    {
        var buffer = new byte[1024];
        var charBuffer = new char[1024];
        var decoder = Encoding.UTF8.GetDecoder();
        int bytesRead;

        while ((bytesRead = await reader.BaseStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            var charsDecoded = decoder.GetChars(buffer, 0, bytesRead, charBuffer, 0);
            for (var i = 0; i < charsDecoded; i++)
            {
                if (charBuffer[i] == '\n')
                {
                    ActiveOutput = null;
                    continue;
                }

                if (ActiveOutput == null)
                {
                    ActiveOutput = new FauxFossilConsoleOutputItem
                        { OutputType = "Output", Text = charBuffer[i].ToString() };
                    await Items.AddOnUiThread(ActiveOutput);
                    SelectedItem = ActiveOutput;
                }
                else
                {
                    ActiveOutput.Text += charBuffer[i];
                }
            }
        }
    }

    private async Task ReadErrorOutputAsync(StreamReader reader)
    {
        var buffer = new byte[1024];
        var charBuffer = new char[1024];
        var decoder = Encoding.UTF8.GetDecoder();
        int bytesRead;

        while ((bytesRead = await reader.BaseStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            var charsDecoded = decoder.GetChars(buffer, 0, bytesRead, charBuffer, 0);
            for (var i = 0; i < charsDecoded; i++)
            {
                if (charBuffer[i] == '\n')
                {
                    ActiveError = null;
                    continue;
                }

                if (ActiveError == null)
                {
                    ActiveError = new FauxFossilConsoleOutputItem
                        { OutputType = "Error", Text = charBuffer[i].ToString() };
                    await Items.AddOnUiThread(ActiveError);
                    SelectedItem = ActiveError;
                }
                else
                {
                    ActiveError.Text += charBuffer[i];
                }
            }
        }
    }
}
