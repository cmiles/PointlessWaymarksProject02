using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class FsTopoUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold darkorange]USDA Forest Service FSTopo Map Clearinghouse[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Visual map chooser & search for official USFS 7.5-minute topographic quads.[/]");
        AnsiConsole.MarkupLine("[grey]Automatically downloads GeoTIFFs and converts them into a seamless raster mosaic PMTiles.[/]\n");

        var selectionMethod = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("How would you like to select FSTopo maps?")
                .AddChoices(
                    "Interactive Map Popup (View Quad Boundaries & Drag Rectangle)",
                    "Search Quads by Name or Keyword",
                    "Enter Coordinates Manually (Bounding Box)",
                    "Cancel and Return"));

        if (selectionMethod.StartsWith("Cancel")) return;

        List<FsTopoQuad> selectedQuads = new();

        if (selectionMethod.StartsWith("Interactive Map Popup"))
        {
            var result = await MapPickerService.PickAreaAsync(
                "FSTopo Quad Selector & Mosaic Builder",
                "View official FSTopo quad boundaries and adjust the rectangle. Any quad boundary or center even partially picked is included.",
                isFsTopoMode: true,
                ct: ct);

            if (result == null)
            {
                AnsiConsole.MarkupLine("[yellow]Selection cancelled.[/]");
                Console.ReadKey(true);
                return;
            }

            if (result.SelectedQuadIds.Count > 0)
            {
                var idSet = result.SelectedQuadIds.ToHashSet();
                selectedQuads = FsTopoService.GetAllQuads().Where(q => idSet.Contains(q.FullIdentifier)).ToList();
            }
            else
            {
                selectedQuads = FsTopoService.GetQuadsInBoundingBox(result.BBox);
            }
        }
        else if (selectionMethod.StartsWith("Search Quads"))
        {
            var query = AnsiConsole.Ask<string>("Enter search term (e.g. [green]Lemmon, Bigelow, Sedona, Sawtooth, Yosemite, Shasta[/]):").Trim();
            var matches = FsTopoService.SearchQuads(query);

            if (matches.Count == 0)
            {
                AnsiConsole.MarkupLine($"[yellow]No FSTopo quads found matching '{query}'.[/]");
                Console.ReadKey(true);
                return;
            }

            var quadPrompt = new MultiSelectionPrompt<FsTopoQuad>()
                .Title($"Select quads matching '{query}' to include in the seamless mosaic:")
                .PageSize(15)
                .WrapAround()
                .UseConverter(q => $"{q.CleanName,-32} [grey]Block {q.BlockId}[/]");

            foreach (var q in matches)
            {
                quadPrompt.AddChoice(q);
                quadPrompt.Select(q);
            }

            selectedQuads = AnsiConsole.Prompt(quadPrompt);
        }
        else
        {
            double minLon = AnsiConsole.Ask<double>("Min Longitude (West, e.g. [green]-111.0[/]):");
            double minLat = AnsiConsole.Ask<double>("Min Latitude (South, e.g. [green]32.0[/]):");
            double maxLon = AnsiConsole.Ask<double>("Max Longitude (East, e.g. [green]-110.0[/]):");
            double maxLat = AnsiConsole.Ask<double>("Max Latitude (North, e.g. [green]33.0[/]):");

            var bbox = new BoundingBox(minLon, minLat, maxLon, maxLat);
            selectedQuads = FsTopoService.GetQuadsInBoundingBox(bbox);
        }

        if (selectedQuads.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No FSTopo quads selected.[/]");
            Console.ReadKey(true);
            return;
        }

        // Display selected quads table
        AnsiConsole.WriteLine();
        var table = new Table().Border(TableBorder.Rounded).Title($"[bold green]Selected FSTopo Quads ({selectedQuads.Count} total)[/]");
        table.AddColumn("[bold]Quad Name[/]");
        table.AddColumn("[bold]Block ID[/]");
        table.AddColumn("[bold]Coordinates (S, W to N, E)[/]");

        foreach (var q in selectedQuads.Take(15))
        {
            table.AddRow(q.CleanName, q.BlockId, $"{q.South:F3}°N, {-q.West:F3}°W to {q.North:F3}°N, {-q.East:F3}°W");
        }

        if (selectedQuads.Count > 15)
        {
            table.AddRow($"[grey]... and {selectedQuads.Count - 15} more quads[/]", "", "");
        }

        AnsiConsole.Write(table);

        // Prompt for output mosaic PMTiles name
        string defaultName = selectedQuads.Count == 1
            ? $"{selectedQuads[0].QuadName.ToLowerInvariant()}_fstopo.pmtiles"
            : $"fstopo_mosaic_{selectedQuads[0].BlockId}.pmtiles";

        string outName = AnsiConsole.Ask("Enter file name for the Seamless Mosaic PMTiles:", defaultName);
        if (!outName.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase))
        {
            outName += ".pmtiles";
        }

        var downloadDir = Path.Combine(settings.TempDir, "fstopo_downloads");
        Directory.CreateDirectory(downloadDir);

        var downloadedFiles = new List<string>();

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[bold]Downloading GeoTIFFs for {selectedQuads.Count} quad(s)...[/]");

        for (int i = 0; i < selectedQuads.Count; i++)
        {
            var quad = selectedQuads[i];
            AnsiConsole.MarkupLine($"[cyan][{i + 1}/{selectedQuads.Count}][/] Downloading GeoTIFF: {quad.CleanName}...");
            try
            {
                var downloaded = await FsTopoService.DownloadQuadAsync(quad, isTiff: true, downloadDir, ct);
                downloadedFiles.Add(downloaded);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]Failed to download {quad.CleanName}:[/] {Markup.Escape(ex.Message)}");
            }
        }

        if (downloadedFiles.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]No GeoTIFFs were downloaded successfully.[/]");
            Console.ReadKey(true);
            return;
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[cyan]Generating seamless mosaic PMTiles [bold]{outName}[/]...[/]");

        await GeoPdfService.ConvertAsync(downloadedFiles, outName, settings, mosaic: true, ct: ct);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[green]✓ Mosaic generated successfully:[/] [bold]{Path.Combine(settings.OutputDir, outName)}[/]");
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }
}
