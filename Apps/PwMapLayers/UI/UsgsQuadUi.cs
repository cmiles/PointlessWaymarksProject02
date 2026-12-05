using System.Globalization;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class UsgsQuadUi
{
    private sealed record UsgsScaleYearChoice(bool IsCancel, int ScaleDenominator, int Year, string DisplayText);

    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold springgreen2]USGS Topo PMTiles Assembler (Historic and US Topo)[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Queries the USGS The National Map REST API across all available scales (Historic & US Topo),[/]");
        AnsiConsole.MarkupLine("[grey]groups maps by scale and year, picks editions closest to your chosen year, strips collars, and assembles a PMTiles mosaic.[/]\n");

        var pickerResult = await MapPickerService.PickAreaAsync(
            title: "USGS Topo PMTiles Assembler (Historic and US Topo) — Select Area",
            instruction: "Position the rectangle over your target area.",
            initialBox: new BoundingBox(-111.0, 32.125, -110.5, 32.625),
            isFsTopoMode: false,
            ct: ct,
            maxAreaSqDeg: UsgsQuadService.MaxSelectionAreaSqDeg,
            isUsgsQuadMode: true);

        if (pickerResult == null)
        {
            AnsiConsole.MarkupLine("[yellow]Area selection cancelled.[/]");
            Console.ReadKey(true);
            return;
        }

        var bbox = pickerResult.BBox;
        if (bbox.AreaSqDeg > UsgsQuadService.MaxSelectionAreaSqDeg + 1e-6)
        {
            AnsiConsole.MarkupLine($"[red]Selected area ({bbox.AreaSqDeg:F2} sq deg) exceeds the maximum allowed {UsgsQuadService.MaxSelectionAreaSqDeg:F2} sq deg.[/]");
            Console.ReadKey(true);
            return;
        }

        List<UsgsScaleGroup> scaleGroups = [];
        try
        {
            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync("Querying USGS TNM REST API across all scales and editions...", async _ =>
                {
                    scaleGroups = await UsgsQuadService.QueryMapsGroupedByScaleAsync(bbox, ct);
                });
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to query USGS TNM REST API:[/] {Markup.Escape(ex.Message)}");
            AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
            Console.ReadKey(true);
            return;
        }

        if (scaleGroups.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No USGS topographic maps were found inside the selected rectangle.[/]");
            AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
            Console.ReadKey(true);
            return;
        }

        int totalQuads = scaleGroups.Sum(g => g.Quads.Count);
        int totalEditions = scaleGroups.Sum(g => g.Quads.Sum(q => q.Editions.Count));

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[green]Found [bold]{scaleGroups.Count}[/] scale group(s), [bold]{totalQuads}[/] quad sheet(s), and [bold]{totalEditions}[/] total map editions.[/]\n");

        var scaleOverviewTable = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold cyan]Available USGS Map Scales in Selection (Most to Least Detailed)[/]");
        scaleOverviewTable.AddColumn("[bold]Scale[/]");
        scaleOverviewTable.AddColumn("[bold]Map Extent[/]");
        scaleOverviewTable.AddColumn("[bold]Quads in Area[/]");
        scaleOverviewTable.AddColumn("[bold]Total Editions[/]");
        scaleOverviewTable.AddColumn("[bold]Year Range[/]");

        foreach (var sg in scaleGroups)
        {
            var allYears = sg.Quads.SelectMany(q => q.Editions).Select(e => e.Year).ToList();
            string yearRange = allYears.Count > 0 ? $"{allYears.Min()} – {allYears.Max()}" : "--";
            scaleOverviewTable.AddRow(
                $"[bold yellow]{Markup.Escape(sg.ScaleLabel)}[/]",
                Markup.Escape(sg.ExtentLabel),
                $"{sg.Quads.Count}",
                $"{allYears.Count}",
                yearRange);
        }

        AnsiConsole.Write(scaleOverviewTable);
        AnsiConsole.WriteLine();

        var prompt = new SelectionPrompt<UsgsScaleYearChoice>()
            .Title("Select target [bold]scale[/] & [bold]map year[/] (each quad will use its closest available edition):")
            .PageSize(18)
            .MoreChoicesText("[grey](Move up and down to reveal more scales and years)[/]")
            .UseConverter(c => c.DisplayText);

        foreach (var sg in scaleGroups)
        {
            var header = new UsgsScaleYearChoice(
                IsCancel: false,
                ScaleDenominator: sg.ScaleDenominator,
                Year: 0,
                DisplayText: $"[bold springgreen2]{Markup.Escape(sg.ScaleLabel)} ({Markup.Escape(sg.ExtentLabel)}) — {sg.Quads.Count} quad(s)[/]");

            var subChoices = sg.TopYears.Select(yf =>
            {
                int pct = (int)Math.Round(100.0 * yf.ExactQuadCount / yf.TotalQuadsInArea);
                string label = $"{yf.Year}  -  {yf.ExactQuadCount}/{yf.TotalQuadsInArea} exact quads ({pct}%), avg gap ±{yf.AverageYearGap:F1} yrs";
                return new UsgsScaleYearChoice(false, sg.ScaleDenominator, yf.Year, Markup.Escape(label));
            });

            prompt.AddChoiceGroup(header, subChoices);
        }

        prompt.AddChoices(new UsgsScaleYearChoice(true, 0, 0, "[grey]Cancel and Return[/]"));

        var selectedChoice = AnsiConsole.Prompt(prompt);
        if (selectedChoice.IsCancel) return;

        var selectedScaleGroup = scaleGroups.First(g => g.ScaleDenominator == selectedChoice.ScaleDenominator);
        int targetYear = selectedChoice.Year;

        // Resolve closest edition per quad in the selected scale
        var chosenSheets = new List<(UsgsQuadCell Quad, UsgsQuadEdition Edition)>();
        foreach (var quad in selectedScaleGroup.Quads)
        {
            var closest = quad.FindClosestEdition(targetYear);
            if (closest != null)
            {
                chosenSheets.Add((quad, closest));
            }
        }

        AnsiConsole.WriteLine();
        var planTable = new Table()
            .Border(TableBorder.Rounded)
            .Title($"[bold green]Selected {Markup.Escape(selectedScaleGroup.ScaleLabel)} Editions Closest to {targetYear} ({chosenSheets.Count} quads)[/]");
        planTable.AddColumn("[bold]Quad Name[/]");
        planTable.AddColumn("[bold]Picked Year[/]");
        planTable.AddColumn("[bold]Format[/]");
        planTable.AddColumn("[bold]Bounds (S, W to N, E)[/]");
        planTable.AddColumn("[bold]Size[/]");

        foreach (var (quad, ed) in chosenSheets.Take(20))
        {
            int delta = ed.Year - targetYear;
            string deltaStr = delta == 0
                ? "[green]exact[/]"
                : $"[yellow]{(delta > 0 ? $"+{delta}" : delta.ToString())} yr{(Math.Abs(delta) == 1 ? "" : "s")}[/]";

            string sizeStr = ed.SizeInBytes > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", ed.SizeInBytes / (1024.0 * 1024.0))
                : "--";

            planTable.AddRow(
                Markup.Escape(quad.DisplayName),
                $"{ed.Year} ({deltaStr})",
                ed.FormatLabel,
                $"{ed.MinLat:F3}°, {ed.MinLon:F3}° to {ed.MaxLat:F3}°, {ed.MaxLon:F3}°",
                sizeStr);
        }

        if (chosenSheets.Count > 20)
        {
            planTable.AddRow($"[grey]... and {chosenSheets.Count - 20} more quads[/]", "", "", "", "");
        }

        AnsiConsole.Write(planTable);

        long knownBytes = chosenSheets.Sum(x => Math.Max(0L, x.Edition.SizeInBytes));
        if (knownBytes > 0)
        {
            AnsiConsole.MarkupLine($"[grey]Total download size: ~{knownBytes / (1024.0 * 1024.0):F1} MB[/]");
        }
        AnsiConsole.WriteLine();

        if (!AnsiConsole.Confirm($"Download {chosenSheets.Count} {selectedScaleGroup.ScaleLabel} quad(s), strip collars, and assemble PMTiles?", defaultValue: true))
        {
            return;
        }

        string scaleFileTag = selectedScaleGroup.ScaleDenominator % 1000 == 0
            ? $"{selectedScaleGroup.ScaleDenominator / 1000}k"
            : selectedScaleGroup.ScaleDenominator.ToString(CultureInfo.InvariantCulture);

        string defaultOutName = chosenSheets.Count == 1
            ? $"usgs_{scaleFileTag}_{targetYear}_{SanitizeName(chosenSheets[0].Quad.DisplayName)}.pmtiles"
            : $"usgs_{scaleFileTag}_{targetYear}_{chosenSheets.Count}quads.pmtiles";

        Directory.CreateDirectory(settings.OutputDir);
        AnsiConsole.MarkupLine("[grey]Opening Save File dialog for output PMTiles...[/]");
        var saveDialogResult = FileDialogService.PickSaveFile(
            title: $"Save Assembled USGS {selectedScaleGroup.ScaleLabel} PMTiles",
            defaultFileName: defaultOutName,
            defaultExtension: "pmtiles",
            filters: [("PMTiles Archive (*.pmtiles)", "*.pmtiles"), ("All Files (*.*)", "*.*")],
            initialDirectory: settings.OutputDir);

        string outPath;
        if (saveDialogResult.Failed)
        {
            outPath = AnsiConsole.Ask("Enter output PMTiles filename:", defaultOutName);
            if (!Path.IsPathRooted(outPath))
            {
                outPath = Path.Combine(settings.OutputDir, outPath);
            }
        }
        else if (saveDialogResult.IsCancelled || saveDialogResult.Paths.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]Save cancelled.[/]");
            Console.ReadKey(true);
            return;
        }
        else
        {
            outPath = saveDialogResult.Paths[0];
        }

        if (!outPath.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase))
        {
            outPath += ".pmtiles";
        }
        AnsiConsole.MarkupLine($"[cyan]Output PMTiles:[/] {Markup.Escape(outPath)}");

        var zoomChoices = GetZoomOptionsForScale(selectedScaleGroup.ScaleDenominator, selectedScaleGroup.ScaleLabel);
        var zoomChoice = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("Select Maximum Detail Zoom Level:")
                .AddChoices(zoomChoices.Select(z => z.Label)));

        int maxZoom = zoomChoices.First(z => z.Label == zoomChoice).Zoom;

        var downloadDir = Path.Combine(settings.TempDir, "usgs_topo_downloads");
        Directory.CreateDirectory(downloadDir);

        var downloadedSheets = new List<(UsgsQuadCell Quad, UsgsQuadEdition Edition, string LocalFilePath)>();
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[bold]Downloading {chosenSheets.Count} USGS {Markup.Escape(selectedScaleGroup.ScaleLabel)} sheet(s)...[/]");

        for (int i = 0; i < chosenSheets.Count; i++)
        {
            var (quad, ed) = chosenSheets[i];
            AnsiConsole.MarkupLine($"[cyan][[{i + 1}/{chosenSheets.Count}]][/] {Markup.Escape(quad.DisplayName)} ({ed.Year} {ed.FormatLabel})");
            try
            {
                var localPath = await UsgsQuadService.DownloadQuadEditionAsync(quad, ed, downloadDir, ct);
                downloadedSheets.Add((quad, ed, localPath));
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]  ✗ Failed to download {Markup.Escape(quad.DisplayName)}:[/] {Markup.Escape(ex.Message)}");
            }
        }

        if (downloadedSheets.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]No quad files were downloaded successfully.[/]");
            Console.ReadKey(true);
            return;
        }

        AnsiConsole.WriteLine();
        bool ok = await UsgsQuadService.AssembleCollarlessPmTilesAsync(downloadedSheets, outPath, settings, maxZoom, ct);

        AnsiConsole.WriteLine();
        if (ok)
        {
            AnsiConsole.MarkupLine($"[green]✓ Collar-free USGS {Markup.Escape(selectedScaleGroup.ScaleLabel)} PMTiles ready:[/] [bold]{Markup.Escape(outPath)}[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[red]✗ Assembly failed. Check error messages above.[/]");
        }

        AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
        Console.ReadKey(true);
    }

    private static List<(int Zoom, string Label)> GetZoomOptionsForScale(int scaleDenominator, string scaleLabel)
    {
        int recommendedZoom = scaleDenominator switch
        {
            <= 30000 => 16,
            <= 75000 => 15,
            <= 150000 => 14,
            _ => 13
        };

        static string ApproxRes(int zoom)
        {
            double mPerPx = 40075016.68557849 / (256.0 * Math.Pow(2, zoom));
            return $"{mPerPx:F1}m/px";
        }

        return
        [
            (recommendedZoom, $"Zoom {recommendedZoom} (Recommended - Native {scaleLabel} detail, ~{ApproxRes(recommendedZoom)})"),
            (recommendedZoom - 1, $"Zoom {recommendedZoom - 1} (Faster / Compact - Great for large regional mosaics, ~{ApproxRes(recommendedZoom - 1)})"),
            (recommendedZoom + 1, $"Zoom {recommendedZoom + 1} (Ultra high resolution - 4x file size, ~{ApproxRes(recommendedZoom + 1)})")
        ];
    }

    private static string SanitizeName(string name)
    {
        var chars = name.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray();
        return chars.Length > 0 ? new string(chars).ToLowerInvariant() : "quad";
    }
}
