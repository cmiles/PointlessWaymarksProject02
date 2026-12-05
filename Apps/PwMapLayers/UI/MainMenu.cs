using PwMapLayers.Configuration;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class MainMenu
{
    private static Task<AppUpdateCheckResult>? _backgroundUpdateCheck;

    public static async Task RunAsync(AppSettings settings, CancellationToken ct = default)
    {
        var diagnostics = new SystemDiagnostics();

        // Start non-blocking background update check
        _backgroundUpdateCheck = Task.Run(() => AppUpdateService.CheckForUpdatesAsync(ct), ct);

        var installed = AppUpdateService.GetInstalledVersion();
        var versionLabel = installed.VersionString != null ? $"v{installed.VersionString}" : "Dev Build";

        while (!ct.IsCancellationRequested)
        {
            AnsiConsole.Clear();

            // Header Banner
            AnsiConsole.Write(
                new FigletText("PW Map Layers")
                    .LeftJustified()
                    .Color(Color.DeepSkyBlue1));

            AnsiConsole.MarkupLine($"[bold grey]PointlessWaymarks Offline Map Processing Suite[/] [cyan]{versionLabel}[/]");
            AnsiConsole.MarkupLine("[grey]Cloud-Optimized PMTiles (Vector Basemaps, Contours, Hillshades, 3D Mesh, FSTopo)[/]\n");

            // Check if background update found a release
            if (_backgroundUpdateCheck != null && _backgroundUpdateCheck.IsCompletedSuccessfully)
            {
                var updateRes = _backgroundUpdateCheck.Result;
                if (updateRes.HasUpdate && updateRes.AvailableRelease != null)
                {
                    AnsiConsole.MarkupLine($"[bold yellow]★ Update Available: {updateRes.AvailableRelease.ApplicationVersion} - Select 'Check for Software Updates' below to install.[/]\n");
                }
            }

            // Diagnostic Check
            await diagnostics.RunCheckAsync(settings, ct);
            diagnostics.RenderSummary(settings);
            AnsiConsole.WriteLine();

            const string optContours = "Generate Contours, Hillshade & 3D Terrain-RGB";
            const string optBasemap = "Generate Outdoor Vector Basemaps (Planetiler)";
            const string optDemPeaks = "Extract DEM Peaks & Summits to GPX";
            const string optGeoPdf = "Convert GeoPDF / GeoTIFF to PMTiles";
            const string optFsTopo = "USDA Forest Service FSTopo Maps (Download & Convert)";
            const string optUsgsQuad = "USGS Topo PMTiles Assembler (Historic and US Topo)";
            const string optDownloadDem = "Download US Elevation DEM Tiles (.hgt)";
            const string optSettings = "Working Directories & Settings";
            const string optAbout = "About PW Map Layers";
            const string optHelp = "Help & Documentation";
            const string optExit = "Exit";

            var updateMenuTitle = (_backgroundUpdateCheck?.IsCompletedSuccessfully == true && _backgroundUpdateCheck.Result.HasUpdate)
                ? "Check for Software Updates [bold yellow](Update Available!)[/]"
                : "Check for Software Updates";

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[bold]Main Menu[/] (Use arrow keys, press [green]<Enter>[/]):")
                    .PageSize(13)
                    .AddChoices(
                        optBasemap,
                        optGeoPdf,
                        optFsTopo,
                        optUsgsQuad,
                        optDownloadDem,
                        optContours,
                        optDemPeaks,
                        optSettings,
                        optAbout,
                        optHelp,
                        updateMenuTitle,
                        optExit));

            if (choice == optExit)
            {
                AnsiConsole.MarkupLine("[cyan]Goodbye![/]");
                break;
            }

            if (choice == optContours)
            {
                if (!diagnostics.DockerAvailable)
                {
                    AnsiConsole.MarkupLine("[red]Error: Docker is required for Contours and Hillshade generation. Please start Docker Desktop.[/]");
                    Console.ReadKey(true);
                    continue;
                }
                await ContoursUi.ShowAsync(settings, ct);
            }
            else if (choice == optBasemap)
            {
                if (!diagnostics.DockerAvailable)
                {
                    AnsiConsole.MarkupLine("[red]Error: Docker is required for Planetiler Basemap generation. Please start Docker Desktop.[/]");
                    Console.ReadKey(true);
                    continue;
                }
                await BasemapUi.ShowAsync(settings, ct);
            }
            else if (choice == optDemPeaks)
            {
                await DemPeaksUi.ShowAsync(settings, ct);
            }
            else if (choice == optGeoPdf)
            {
                if (!diagnostics.DockerAvailable)
                {
                    AnsiConsole.MarkupLine("[red]Error: Docker is required for GDAL GeoPDF conversion. Please start Docker Desktop.[/]");
                    Console.ReadKey(true);
                    continue;
                }
                await GeoPdfUi.ShowAsync(settings, ct);
            }
            else if (choice == optFsTopo)
            {
                await FsTopoUi.ShowAsync(settings, ct);
            }
            else if (choice == optUsgsQuad)
            {
                if (!diagnostics.DockerAvailable)
                {
                    AnsiConsole.MarkupLine("[red]Error: Docker is required to remove collars and assemble PMTiles. Please start Docker Desktop.[/]");
                    Console.ReadKey(true);
                    continue;
                }
                await UsgsQuadUi.ShowAsync(settings, ct);
            }
            else if (choice == optDownloadDem)
            {
                await DemDownloadUi.ShowAsync(settings, ct);
            }
            else if (choice == optSettings)
            {
                SettingsUi.Show(settings);
            }
            else if (choice == optAbout)
            {
                AboutUi.Show();
            }
            else if (choice == optHelp)
            {
                HelpUi.Show();
            }
            else if (choice.StartsWith("Check for Software Updates"))
            {
                await AppUpdateUi.ShowAsync(ct);
                _backgroundUpdateCheck = Task.Run(() => AppUpdateService.CheckForUpdatesAsync(ct), ct);
            }
        }
    }
}
