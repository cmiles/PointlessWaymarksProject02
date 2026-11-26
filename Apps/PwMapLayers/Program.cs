using PwMapLayers.Configuration;
using PwMapLayers.Services;
using PwMapLayers.UI;
using Spectre.Console;

// Ensure PwMapLayers runs in its own dedicated terminal window
if (!TerminalLauncher.EnsureRunningInDedicatedWindow(args))
{
    return; // Parent process exits as dedicated window has launched
}

Console.Title = "PwMapLayers - PointlessWaymarks Map Processing Suite";

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (s, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    AnsiConsole.MarkupLine("\n[yellow]Cancellation requested. Exiting...[/]");
};

try
{
    var settings = AppSettings.Load();
    await MainMenu.RunAsync(settings, cts.Token);
}
catch (OperationCanceledException)
{
    // Clean exit
}
catch (Exception ex)
{
    AnsiConsole.WriteException(ex);
    Console.WriteLine("\nAn error occurred. Press any key to close this window...");
    try
    {
        if (!Console.IsInputRedirected)
        {
            Console.ReadKey(true);
        }
    }
    catch { }
}
