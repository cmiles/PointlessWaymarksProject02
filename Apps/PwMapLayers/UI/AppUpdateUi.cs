#nullable enable
using System.Diagnostics;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class AppUpdateUi
{
    public static async Task ShowAsync(CancellationToken ct = default)
    {
        AnsiConsole.Clear();

        AnsiConsole.Write(
            new Rule("[bold DeepSkyBlue1]PwMapLayers Software Updates[/]")
                .LeftJustified()
                .RuleStyle("grey"));
        AnsiConsole.WriteLine();

        var installed = AppUpdateService.GetInstalledVersion();
        var currentVerDisplay = installed.VersionString ?? "(Development / Unpackaged Build)";

        AnsiConsole.MarkupLine($"[grey]Current Version:[/] [bold cyan]{currentVerDisplay}[/]");
        if (!string.IsNullOrEmpty(installed.FoundDirectory))
        {
            AnsiConsole.MarkupLine($"[grey]Install Directory:[/] [grey]{installed.FoundDirectory}[/]");
        }
        AnsiConsole.WriteLine();

        AppUpdateCheckResult? checkResult = null;

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse("cyan"))
            .StartAsync("Connecting to Pointless Waymarks software update catalog...", async ctx =>
            {
                checkResult = await AppUpdateService.CheckForUpdatesAsync(ct);
            });

        if (checkResult == null)
        {
            AnsiConsole.MarkupLine("[red]Failed to perform update check.[/]");
            WaitForKey();
            return;
        }

        if (checkResult.HasUpdate && checkResult.AvailableRelease != null)
        {
            var rel = checkResult.AvailableRelease;
            var panel = new Panel(
                new Rows(
                    new Markup("[bold green]A new software update is available![/]\n"),
                    new Markup($"[grey]Installed Version:[/]  [white]{currentVerDisplay}[/]"),
                    new Markup($"[grey]New Version:[/]        [bold yellow]{rel.ApplicationVersion}[/]"),
                    new Markup($"[grey]Package Name:[/]       [cyan]{rel.InstallerFileName}[/]"),
                    new Markup($"[grey]Package SHA-1:[/]      [darkgrey]{rel.InstallerFileSha1 ?? "N/A"}[/]\n"),
                    new Markup("[bold white]Selecting 'Download and Install' will download the update, launch the installer, and exit PwMapLayers automatically.[/]")
                ))
            {
                Header = new PanelHeader("[bold yellow]★ Update Available[/]"),
                Border = BoxBorder.Rounded,
                BorderStyle = Style.Parse("yellow"),
                Padding = new Padding(2, 1, 2, 1)
            };

            AnsiConsole.Write(panel);
            AnsiConsole.WriteLine();

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[bold]How would you like to proceed?[/]")
                    .AddChoices(
                        "1. Download and Install Update Now (Automatic)",
                        "2. Open Release URL in Web Browser",
                        "3. Return to Main Menu"));

            if (choice.StartsWith("1"))
            {
                await RunDownloadAndInstallAsync(rel, ct);
            }
            else if (choice.StartsWith("2") && !string.IsNullOrWhiteSpace(rel.InstallerUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = rel.InstallerUrl,
                        UseShellExecute = true
                    });
                    AnsiConsole.MarkupLine($"[green]Opened:[/] {rel.InstallerUrl}");
                }
                catch (Exception ex)
                {
                    AnsiConsole.MarkupLine($"[red]Could not open browser:[/] {ex.Message}");
                }
                WaitForKey();
            }
        }
        else if (checkResult.IsDevelopmentOrPortableMode)
        {
            var panel = new Panel(
                new Rows(
                    new Markup("[bold cyan]Development / Portable Mode[/]\n"),
                    new Markup($"[grey]{checkResult.Message}[/]\n"),
                    new Markup("[grey]If you built from source or ran outside an InnoSetup installation, version tracking markers are absent.[/]")
                ))
            {
                Header = new PanelHeader("[cyan]Notice[/]"),
                Border = BoxBorder.Rounded,
                BorderStyle = Style.Parse("cyan"),
                Padding = new Padding(2, 1, 2, 1)
            };

            AnsiConsole.Write(panel);
            AnsiConsole.WriteLine();

            if (checkResult.AvailableRelease != null)
            {
                var rel = checkResult.AvailableRelease;
                AnsiConsole.MarkupLine($"Latest online release is: [bold yellow]{rel.ApplicationVersion}[/] ({rel.InstallerFileName})");
                var proceed = AnsiConsole.Confirm("Would you like to download and install this latest release anyway?", false);
                if (proceed)
                {
                    await RunDownloadAndInstallAsync(rel, ct);
                    return;
                }
            }

            WaitForKey();
        }
        else
        {
            var isError = checkResult.Message?.StartsWith("Error", StringComparison.OrdinalIgnoreCase) == true;
            var headerStyle = isError ? "red" : "green";
            var headerText = isError ? "Update Check Failed" : "✓ Up to Date";

            var panel = new Panel(
                new Rows(
                    new Markup($"[bold {headerStyle}]{checkResult.Message}[/]\n"),
                    new Markup($"[grey]Current Version:[/] [white]{currentVerDisplay}[/]")
                ))
            {
                Header = new PanelHeader($"[{headerStyle}]{headerText}[/]"),
                Border = BoxBorder.Rounded,
                BorderStyle = Style.Parse(headerStyle),
                Padding = new Padding(2, 1, 2, 1)
            };

            AnsiConsole.Write(panel);
            AnsiConsole.WriteLine();
            WaitForKey();
        }
    }

    private static async Task RunDownloadAndInstallAsync(SoftwareReleaseEntry release, CancellationToken ct)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[cyan]Starting resilient download...[/]");

        try
        {
            await AnsiConsole.Progress()
                .AutoClear(false)
                .HideCompleted(false)
                .Columns(
                    new TaskDescriptionColumn(),
                    new ProgressBarColumn(),
                    new PercentageColumn(),
                    new RemainingTimeColumn(),
                    new SpinnerColumn())
                .StartAsync(async ctx =>
                {
                    var task = ctx.AddTask($"[green]Downloading {release.InstallerFileName}[/]", autoStart: true);
                    var progress = new Progress<(long bytesDownloaded, long totalBytes, double percent)>(p =>
                    {
                        if (p.totalBytes > 0)
                        {
                            task.MaxValue = p.totalBytes;
                            task.Value = p.bytesDownloaded;
                        }
                    });

                    await AppUpdateService.DownloadAndExecuteInstallerAsync(
                        release,
                        progress,
                        status =>
                        {
                            task.Description = $"[green]{status}[/]";
                        },
                        ct);
                });
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.MarkupLine("[yellow]Download canceled by user.[/]");
            WaitForKey();
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Update installation failed:[/] {ex.Message}");
            WaitForKey();
        }
    }

    private static void WaitForKey()
    {
        AnsiConsole.MarkupLine("[grey]Press any key to return to Main Menu...[/]");
        try
        {
            if (!Console.IsInputRedirected)
            {
                Console.ReadKey(true);
            }
        }
        catch { }
    }
}
