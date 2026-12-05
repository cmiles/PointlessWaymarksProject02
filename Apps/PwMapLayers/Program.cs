using PwMapLayers.Configuration;
using PwMapLayers.Services;
using PwMapLayers.UI;
using Spectre.Console;

// Ensure UTF-8 output encoding for proper terminal character rendering and border alignment
Console.OutputEncoding = System.Text.Encoding.UTF8;

// Ensure PwMapLayers runs in its own dedicated terminal window
if (!TerminalLauncher.EnsureRunningInDedicatedWindow(args))
{
    return; // Parent process exits as dedicated window has launched
}

Console.Title = "PW Map Layers - PointlessWaymarks Map Processing Suite";
TerminalLauncher.EnsureMinimumWindowSize();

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
