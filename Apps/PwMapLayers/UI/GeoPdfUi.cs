using PwMapLayers.Configuration;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class GeoPdfUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold magenta]Convert GeoPDF / GeoTIFF to Raster PMTiles[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Converts geospatial PDF or TIFF map sheets into high-performance raster PMTiles.[/]");
        AnsiConsole.MarkupLine("[grey]Generates Web Mercator tile pyramids with multi-scale overviews automatically.[/]\n");

        var mode = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("Select conversion mode:")
                .AddChoices(
                    "Convert a single GeoPDF or GeoTIFF file",
                    "Convert all GeoPDF / GeoTIFF files in a folder (Individual PMTiles)",
                    "Convert all GeoPDF / GeoTIFF files in a folder (Seamless Mosaic PMTiles)",
                    "Cancel"));

        if (mode == "Cancel") return;

        var files = new List<string>();
        string outputName = "map.pmtiles";
        bool isMosaic = mode.Contains("Mosaic");

        if (mode.StartsWith("Convert a single"))
        {
            var filePath = AnsiConsole.Ask<string>("Enter full path to the [green]GeoPDF or GeoTIFF[/] file:");
            filePath = filePath.Trim('"', '\'');

            if (!File.Exists(filePath))
            {
                AnsiConsole.MarkupLine($"[red]File not found:[/] {filePath}");
                Console.ReadKey(true);
                return;
            }

            files.Add(filePath);
            outputName = Path.GetFileNameWithoutExtension(filePath) + ".pmtiles";
        }
        else
        {
            var folderPath = AnsiConsole.Ask<string>("Enter full path to the folder containing map files:");
            folderPath = folderPath.Trim('"', '\'');

            if (!Directory.Exists(folderPath))
            {
                AnsiConsole.MarkupLine($"[red]Directory not found:[/] {folderPath}");
                Console.ReadKey(true);
                return;
            }

            var exts = new[] { ".pdf", ".tif", ".tiff" };
            files = Directory.GetFiles(folderPath)
                .Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .ToList();

            if (files.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No .pdf or .tif files found in specified folder.[/]");
                Console.ReadKey(true);
                return;
            }

            AnsiConsole.MarkupLine($"[cyan]Found [bold]{files.Count}[/] map files in folder.[/]");

            if (isMosaic)
            {
                outputName = AnsiConsole.Ask<string>("Enter output name for the combined mosaic (e.g. [green]my_mosaic.pmtiles[/]):");
                if (!outputName.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase))
                {
                    outputName += ".pmtiles";
                }
            }
        }

        AnsiConsole.WriteLine();
        await GeoPdfService.ConvertAsync(files, outputName, settings, isMosaic, ct);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }
}
