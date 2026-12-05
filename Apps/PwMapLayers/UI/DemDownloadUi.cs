using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class DemDownloadUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold springgreen2]Download US Elevation DEM Tiles (.hgt)[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Downloads public 1-arc-second (~30m, 3601x3601) SRTM/NED .hgt elevation tiles from AWS Open Data (Skadi / Mapzen),[/]");
        AnsiConsole.MarkupLine("[grey]automatically unzips each .hgt.gz to a ready-to-use .hgt file matching PwMapLayers' DEM format.[/]\n");

        var pickerResult = await MapPickerService.PickAreaAsync(
            title: "Download US Elevation DEM Tiles (.hgt) — Select Area",
            instruction: "Drag or draw a rectangle over the US region you need elevation tiles for.",
            initialBox: new BoundingBox(-112.0, 31.5, -109.5, 34.0),
            isFsTopoMode: false,
            ct: ct,
            maxAreaSqDeg: DemDownloadService.MaxSelectionAreaSqDeg,
            isUsgsQuadMode: false,
            isDemHgtMode: true);

        if (pickerResult == null)
        {
            AnsiConsole.MarkupLine("[yellow]Area selection cancelled.[/]");
            AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
            Console.ReadKey(true);
            return;
        }

        var bbox = pickerResult.BBox;
        if (bbox.AreaSqDeg > DemDownloadService.MaxSelectionAreaSqDeg + 1e-6)
        {
            AnsiConsole.MarkupLine($"[red]Selected area ({bbox.AreaSqDeg:F2} sq deg) exceeds the maximum allowed {DemDownloadService.MaxSelectionAreaSqDeg:F2} sq deg.[/]");
            Console.ReadKey(true);
            return;
        }

        var tileKeys = DemDownloadService.GetTileKeysForBoundingBox(bbox);
        if (tileKeys.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No 1-degree .hgt tiles intersect the selected bounding box.[/]");
            Console.ReadKey(true);
            return;
        }

        var defaultDir = settings.DemDir;
        string? initialDirForDialog = null;
        try
        {
            if (!Directory.Exists(defaultDir))
            {
                Directory.CreateDirectory(defaultDir);
            }
            initialDirForDialog = defaultDir;
        }
        catch
        {
            if (Directory.Exists(defaultDir))
            {
                initialDirForDialog = defaultDir;
            }
        }

        AnsiConsole.MarkupLine($"[cyan]Selected bounding box:[/] Lon [{bbox.MinLon:F4}, {bbox.MaxLon:F4}], Lat [{bbox.MinLat:F4}, {bbox.MaxLat:F4}] ({tileKeys.Count} tile(s))");
        AnsiConsole.MarkupLine($"[cyan]Default DEM directory:[/] {Markup.Escape(defaultDir)}");
        AnsiConsole.MarkupLine("[grey]Opening folder picker to choose destination directory (default DEM folder is pre-selected)...[/]\n");

        var folderResult = FileDialogService.PickFolder(
            "Choose Destination Folder for Unzipped .hgt DEM Files",
            initialDirForDialog);

        string destinationDir;
        if (folderResult.IsCancelled)
        {
            AnsiConsole.MarkupLine("[yellow]Destination folder selection cancelled.[/]");
            AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
            Console.ReadKey(true);
            return;
        }
        else if (folderResult.Failed || folderResult.Paths.Count == 0)
        {
            destinationDir = AnsiConsole.Ask(
                "Folder picker unavailable. Enter destination folder for unzipped .hgt files:",
                defaultDir).Trim();
        }
        else
        {
            destinationDir = folderResult.Paths[0];
        }

        if (string.IsNullOrWhiteSpace(destinationDir))
        {
            AnsiConsole.MarkupLine("[yellow]No destination folder provided. Cancelled.[/]");
            Console.ReadKey(true);
            return;
        }

        try
        {
            Directory.CreateDirectory(destinationDir);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Could not access or create destination directory '{Markup.Escape(destinationDir)}':[/] {Markup.Escape(ex.Message)}");
            Console.ReadKey(true);
            return;
        }

        var existingTiles = tileKeys
            .Where(k =>
            {
                var path = Path.Combine(destinationDir, $"{k}.hgt");
                return File.Exists(path) && new FileInfo(path).Length > 0;
            })
            .ToList();

        var missingCount = tileKeys.Count - existingTiles.Count;

        var summaryTable = new Table().Border(TableBorder.Rounded);
        summaryTable.AddColumn("Setting");
        summaryTable.AddColumn("Value");
        summaryTable.AddRow("Destination Folder", Markup.Escape(destinationDir));
        summaryTable.AddRow("1° × 1° Tiles in Selection", tileKeys.Count.ToString());
        summaryTable.AddRow("Tile Preview", tileKeys.Count <= 24
            ? string.Join(", ", tileKeys)
            : $"{string.Join(", ", tileKeys.Take(16))} ... (+{tileKeys.Count - 16} more)");
        summaryTable.AddRow("Already Existing (.hgt)", existingTiles.Count > 0
            ? $"[yellow]{existingTiles.Count}[/] ({(existingTiles.Count <= 12 ? string.Join(", ", existingTiles) : $"{existingTiles.Count} files")})"
            : "[green]0[/]");
        summaryTable.AddRow("New / Missing Tiles", missingCount.ToString());
        AnsiConsole.Write(summaryTable);
        AnsiConsole.WriteLine();

        const string optSkip = "Skip existing .hgt files — download missing tiles only (Recommended)";
        const string optOverwrite = "Overwrite existing .hgt files — download and unzip all tiles";
        const string optCancel = "Cancel and return to main menu";

        var actionChoice = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[bold]How should existing .hgt files be handled?[/]")
                .AddChoices(optSkip, optOverwrite, optCancel));

        if (actionChoice == optCancel)
        {
            AnsiConsole.MarkupLine("[yellow]Download cancelled.[/]");
            AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
            Console.ReadKey(true);
            return;
        }

        var overwriteExisting = actionChoice == optOverwrite;

        AnsiConsole.MarkupLine($"\n[cyan]Downloading and unzipping {tileKeys.Count} .hgt tile(s) into[/] {Markup.Escape(destinationDir)} [cyan]...[/]");

        List<DemTileDownloadResult> results = [];
        try
        {
            results = await DemDownloadService.DownloadAndExtractTilesAsync(
                tileKeys,
                destinationDir,
                overwriteExisting,
                onTileCompleted: (completed, total, item) =>
                {
                    var prefix = $"[grey][[{completed}/{total}]][/]";
                    switch (item.Status)
                    {
                        case DemTileStatus.Downloaded:
                            var mb = item.UncompressedBytes / (1024.0 * 1024.0);
                            AnsiConsole.MarkupLine($"{prefix} [green]Downloaded & unzipped[/] {item.TileKey}.hgt ({mb:F1} MB)");
                            break;
                        case DemTileStatus.SkippedExisting:
                            AnsiConsole.MarkupLine($"{prefix} [yellow]Skipped existing[/] {item.TileKey}.hgt");
                            break;
                        case DemTileStatus.NoDataOcean:
                            AnsiConsole.MarkupLine($"{prefix} [grey]No elevation data (ocean/outside coverage):[/] {item.TileKey}");
                            break;
                        case DemTileStatus.Failed:
                            AnsiConsole.MarkupLine($"{prefix} [red]Failed[/] {item.TileKey}: {Markup.Escape(item.Message ?? "Unknown error")}");
                            break;
                    }
                },
                ct: ct);
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.MarkupLine("\n[yellow]Download cancelled.[/]");
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"\n[red]Unexpected error during DEM download:[/] {Markup.Escape(ex.Message)}");
        }

        var downloadedCount = results.Count(r => r.Status == DemTileStatus.Downloaded);
        var skippedCount = results.Count(r => r.Status == DemTileStatus.SkippedExisting);
        var noDataCount = results.Count(r => r.Status == DemTileStatus.NoDataOcean);
        var failedCount = results.Count(r => r.Status == DemTileStatus.Failed);

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[bold]DEM Download Summary[/]").LeftJustified());
        AnsiConsole.MarkupLine($"[green]Downloaded & unzipped:[/] {downloadedCount}");
        AnsiConsole.MarkupLine($"[yellow]Skipped existing:[/] {skippedCount}");
        if (noDataCount > 0)
        {
            AnsiConsole.MarkupLine($"[grey]Ocean / no data:[/] {noDataCount}");
        }
        if (failedCount > 0)
        {
            AnsiConsole.MarkupLine($"[red]Failed:[/] {failedCount}");
        }
        AnsiConsole.MarkupLine($"[cyan]Destination:[/] {Markup.Escape(destinationDir)}");
        AnsiConsole.MarkupLine("[grey]Attribution: Elevation tiles from AWS Open Data Terrain Tiles (Mapzen/Skadi; USGS 3DEP/SRTM sources).[/]");

        AnsiConsole.MarkupLine("\n[grey]Press any key to return to the main menu...[/]");
        Console.ReadKey(true);
    }
}
