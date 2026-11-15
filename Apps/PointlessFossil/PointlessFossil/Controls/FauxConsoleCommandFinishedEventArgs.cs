namespace PointlessFossil.Controls;

public class FauxConsoleCommandFinishedEventArgs(string command, string arguments, string workingDirectory) : EventArgs
{
    public string Arguments { get; } = arguments;
    public string Command { get; } = command;
    public string WorkingDirectory { get; } = workingDirectory;
}
