using PwMapLayers.Configuration;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class MainMenu
{
    public static async Task RunAsync(AppSettings settings, CancellationToken ct = default)
    {
        var diagnostics = new SystemDiagnostics();

        while (!ct.IsCancellationRequested)
        {
            AnsiConsole.Clear();

            // Header Banner
            AnsiConsole.Write(
                new FigletText("PwMapLayers")
                    .LeftJustified()
                    .Color(Color.DeepSkyBlue1));

            AnsiConsole.MarkupLine("[bold grey]PointlessWaymarks Offline Map Processing Suite[/]");
            AnsiConsole.MarkupLine("[grey]Cloud-Optimized PMTiles (Vector Basemaps, Contours, Hillshades, 3D Mesh, FSTopo)[/]\n");

            // Diagnostic Check
            await diagnostics.RunCheckAsync(settings, ct);
            diagnostics.RenderSummary(settings);
            AnsiConsole.WriteLine();

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[bold]Main Menu[/] (Use arrow keys, press [green]<Enter>[/]):")
                    .PageSize(10)
                    .AddChoices(
                        "1. Generate Contours, Hillshade & 3D Terrain-RGB",
                        "2. Generate Outdoor Vector Basemaps (Planetiler)",
                        "3. Extract DEM Peaks & Summits to GPX",
                        "4. Convert GeoPDF / GeoTIFF to PMTiles",
                        "5. USDA Forest Service FSTopo Maps (Download & Convert)",
                        "6. Working Directories & Settings",
                        "7. Help & Documentation",
                        "8. Exit"));

            if (choice.StartsWith("8. Exit"))
            {
                AnsiConsole.MarkupLine("[cyan]Goodbye![/]");
                break;
            }

            switch (choice[0])
            {
                case '1':
                    if (!diagnostics.DockerAvailable)
                    {
                        AnsiConsole.MarkupLine("[red]Error: Docker is required for Contours and Hillshade generation. Please start Docker Desktop.[/]");
                        Console.ReadKey(true);
                        break;
                    }
                    await ContoursUi.ShowAsync(settings, ct);
                    break;

                case '2':
                    if (!diagnostics.DockerAvailable)
                    {
                        AnsiConsole.MarkupLine("[red]Error: Docker is required for Planetiler Basemap generation. Please start Docker Desktop.[/]");
                        Console.ReadKey(true);
                        break;
                    }
                    await BasemapUi.ShowAsync(settings, ct);
                    break;

                case '3':
                    await DemPeaksUi.ShowAsync(settings, ct);
                    break;

                case '4':
                    if (!diagnostics.DockerAvailable)
                    {
                        AnsiConsole.MarkupLine("[red]Error: Docker is required for GDAL GeoPDF conversion. Please start Docker Desktop.[/]");
                        Console.ReadKey(true);
                        break;
                    }
                    await GeoPdfUi.ShowAsync(settings, ct);
                    break;

                case '5':
                    await FsTopoUi.ShowAsync(settings, ct);
                    break;

                case '6':
                    SettingsUi.Show(settings);
                    break;

                case '7':
                    HelpUi.Show();
                    break;
            }
        }
    }
}
