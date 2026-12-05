using PwMapLayers.Configuration;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class GeoPdfUi
{
    private static readonly (string Name, string Spec)[] GeoFileFilters =
    [
        ("GeoPDF & GeoTIFF Files", "*.pdf;*.tif;*.tiff"),
        ("GeoPDF Files (*.pdf)", "*.pdf"),
        ("GeoTIFF Files (*.tif;*.tiff)", "*.tif;*.tiff"),
        ("All Files (*.*)", "*.*")
    ];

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
                    "Select GeoPDF or GeoTIFF file(s)",
                    "Convert all GeoPDF / GeoTIFF files in a folder (Individual PMTiles)",
                    "Convert all GeoPDF / GeoTIFF files in a folder (Seamless Mosaic PMTiles)",
                    "Cancel"));

        if (mode == "Cancel") return;

        var files = new List<string>();
        string outputName = "map.pmtiles";
        bool isMosaic = mode.Contains("Mosaic");

        if (mode.StartsWith("Select GeoPDF"))
        {
            AnsiConsole.MarkupLine("[grey]Opening file chooser...[/]");
            var dialogResult = FileDialogService.PickFiles(
                "Select GeoPDF or GeoTIFF File(s)",
                GeoFileFilters,
                multiselect: true);

            if (dialogResult.Failed)
            {
                var filePath = AnsiConsole.Ask<string>("Enter full path to the [green]GeoPDF or GeoTIFF[/] file:");
                filePath = filePath.Trim('"', '\'');

                if (!File.Exists(filePath))
                {
                    AnsiConsole.MarkupLine($"[red]File not found:[/] {Markup.Escape(filePath)}");
                    Console.ReadKey(true);
                    return;
                }

                files.Add(filePath);
            }
            else if (dialogResult.IsCancelled || dialogResult.Paths.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No files selected.[/]");
                AnsiConsole.MarkupLine("[grey]Press any key to return...[/]");
                Console.ReadKey(true);
                return;
            }
            else
            {
                files.AddRange(dialogResult.Paths.Where(File.Exists));
            }

            if (files.Count == 0)
            {
                AnsiConsole.MarkupLine("[red]None of the selected files exist.[/]");
                Console.ReadKey(true);
                return;
            }

            if (files.Count == 1)
            {
                AnsiConsole.MarkupLine($"[cyan]Selected file:[/] {Markup.Escape(files[0])}");
                outputName = Path.GetFileNameWithoutExtension(files[0]) + ".pmtiles";
            }
            else
            {
                AnsiConsole.MarkupLine($"[cyan]Selected [bold]{files.Count}[/] map files:[/]");
                foreach (var f in files.Take(10))
                {
                    AnsiConsole.MarkupLine($"  [grey]• {Markup.Escape(Path.GetFileName(f))}[/]");
                }
                if (files.Count > 10)
                {
                    AnsiConsole.MarkupLine($"  [grey]... and {files.Count - 10} more[/]");
                }
                AnsiConsole.WriteLine();

                var multiChoice = AnsiConsole.Prompt(
                    new SelectionPrompt<string>()
                        .Title($"How should the {files.Count} selected files be converted?")
                        .AddChoices(
                            "Individual PMTiles (one .pmtiles file per input file)",
                            "Seamless Mosaic PMTiles (combine all selected files into one archive)",
                            "Cancel"));

                if (multiChoice == "Cancel") return;
                isMosaic = multiChoice.StartsWith("Seamless Mosaic");

                if (isMosaic)
                {
                    outputName = PromptMosaicOutputName();
                }
            }
        }
        else
        {
            string? folderPath = null;
            AnsiConsole.MarkupLine("[grey]Opening folder chooser...[/]");
            var folderResult = FileDialogService.PickFolder("Select Folder Containing GeoPDF / GeoTIFF Files");

            if (folderResult.Failed)
            {
                folderPath = AnsiConsole.Ask<string>("Enter full path to the folder containing map files:").Trim('"', '\'');
            }
            else if (folderResult.IsCancelled || folderResult.Paths.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No folder selected.[/]");
                AnsiConsole.MarkupLine("[grey]Press any key to return...[/]");
                Console.ReadKey(true);
                return;
            }
            else
            {
                folderPath = folderResult.Paths[0];
            }

            if (!Directory.Exists(folderPath))
            {
                AnsiConsole.MarkupLine($"[red]Directory not found:[/] {Markup.Escape(folderPath)}");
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

            AnsiConsole.MarkupLine($"[cyan]Found [bold]{files.Count}[/] map files in[/] {Markup.Escape(folderPath)}");

            if (isMosaic)
            {
                outputName = PromptMosaicOutputName();
            }
        }

        int maxZoom = 16;
        if (isMosaic)
        {
            var zoomChoice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("Select Maximum Detail Zoom Level:")
                    .AddChoices(
                        "Zoom 16 (Recommended - Native 1:24k detail, ~2.4m/px)",
                        "Zoom 15 (Faster / Compact - Great for large regional coverage, ~4.8m/px)",
                        "Zoom 17 (Ultra high resolution - 4x file size, ~1.2m/px)"));

            maxZoom = zoomChoice.StartsWith("Zoom 15") ? 15 : (zoomChoice.StartsWith("Zoom 17") ? 17 : 16);
        }

        AnsiConsole.WriteLine();
        var success = await GeoPdfService.ConvertAsync(files, outputName, settings, isMosaic, maxZoom, ct);

        AnsiConsole.WriteLine();
        if (success)
        {
            AnsiConsole.MarkupLine($"[green]✓ Process completed successfully.[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]✗ Process encountered errors. Check logs above.[/]");
        }
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }

    private static string PromptMosaicOutputName()
    {
        var outputName = AnsiConsole.Ask<string>("Enter output name for the combined mosaic (e.g. [green]my_mosaic.pmtiles[/]):");
        if (!outputName.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase))
        {
            outputName += ".pmtiles";
        }
        return outputName;
    }
}
