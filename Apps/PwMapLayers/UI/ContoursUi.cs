using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class ContoursUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold cyan]Generate Contours, Hillshade & 3D Terrain-RGB[/]").LeftJustified());

        var areaMode = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("How would you like to define the generation boundary?")
                .AddChoices(
                    "Select by US State(s)",
                    "Select Rectangular Area on Interactive Map Popup",
                    "Enter Coordinates Manually (Bounding Box)",
                    "Cancel and Return"));

        if (areaMode.StartsWith("Cancel")) return;

        var areasToProcess = new List<(string Key, string Name, BoundingBox BBox)>();

        if (areaMode.StartsWith("Select by US State"))
        {
            var statePrompt = new MultiSelectionPrompt<UsState>()
                .Title("Select one or more [green]States[/] to process:")
                .PageSize(15)
                .WrapAround()
                .UseConverter(s => $"{s.Code} - {s.Name,-20} [grey]({s.BoundingBoxString})[/]");

            foreach (var state in UsStates.All.Where(s => s.IsContiguous))
            {
                statePrompt.AddChoice(state);
            }

            var selectedStates = AnsiConsole.Prompt(statePrompt);
            if (selectedStates.Count == 0) return;

            foreach (var s in selectedStates)
            {
                areasToProcess.Add((s.SnakeCaseName, s.Name, BoundingBox.FromState(s)));
            }
        }
        else if (areaMode.StartsWith("Select Rectangular Area"))
        {
            var bbox = await MapPickerService.PickBoundingBoxAsync(
                "Select Bounding Box for DEM Contours & Shading",
                "Draw or adjust the rectangle to encompass your area of interest in the contiguous USA.",
                ct: ct);

            if (bbox == null)
            {
                AnsiConsole.MarkupLine("[yellow]Selection cancelled.[/]");
                Console.ReadKey(true);
                return;
            }

            if (!ValidateAndConfirmArea(bbox)) return;

            var areaName = AnsiConsole.Ask<string>("Enter a short name for this custom area (e.g. [green]wasatch_range, tucson_mountains[/]):");
            areasToProcess.Add((areaName, areaName, bbox));
        }
        else
        {
            double minLon = AnsiConsole.Ask<double>("Min Longitude (West, e.g. [green]-111.5[/]):");
            double minLat = AnsiConsole.Ask<double>("Min Latitude (South, e.g. [green]31.8[/]):");
            double maxLon = AnsiConsole.Ask<double>("Max Longitude (East, e.g. [green]-110.2[/]):");
            double maxLat = AnsiConsole.Ask<double>("Max Latitude (North, e.g. [green]32.8[/]):");

            var bbox = new BoundingBox(minLon, minLat, maxLon, maxLat);
            if (!ValidateAndConfirmArea(bbox)) return;

            var areaName = AnsiConsole.Ask<string>("Enter a short name for this area:");
            areasToProcess.Add((areaName, areaName, bbox));
        }

        // Select Layers
        var layerPrompt = new MultiSelectionPrompt<string>()
            .Title("Select the [green]Layers[/] to generate:")
            .InstructionsText("[grey](Press [blue]<space>[/] to toggle, [green]<enter>[/] to confirm)[/]")
            .AddChoices(["Contours (40ft / 12.192m Vector)", "Hillshade (Raster Web Mercator)", "Terrain-RGB (3D Elevation Mesh)"])
            .Select("Contours (40ft / 12.192m Vector)")
            .Select("Hillshade (Raster Web Mercator)")
            .Select("Terrain-RGB (3D Elevation Mesh)");

        var selectedLayers = AnsiConsole.Prompt(layerPrompt);

        bool doContours = selectedLayers.Any(l => l.StartsWith("Contours"));
        bool doHillshade = selectedLayers.Any(l => l.StartsWith("Hillshade"));
        bool doTerrainRgb = selectedLayers.Any(l => l.StartsWith("Terrain-RGB"));

        bool overwrite = AnsiConsole.Confirm("Overwrite existing .pmtiles files if found?", false);

        var options = new ContoursAndShadingService.Options(
            Contours: doContours,
            Hillshade: doHillshade,
            TerrainRgb: doTerrainRgb,
            ContourIntervalMeters: settings.DefaultContourIntervalMeters,
            MaxZoom: settings.DefaultMaxZoom,
            TimeoutMinutes: settings.DefaultMaxStateMinutes,
            Overwrite: overwrite);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[bold]Starting generation for {areasToProcess.Count} area(s)...[/]");

        for (int i = 0; i < areasToProcess.Count; i++)
        {
            var area = areasToProcess[i];
            AnsiConsole.Write(new Rule($"[bold cyan][{i + 1}/{areasToProcess.Count}] {area.Name}[/]").LeftJustified());

            await ContoursAndShadingService.GenerateAreaAsync(area.Key, area.Name, area.BBox, settings, options, ct);
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[green]✓ All requested layers processed.[/]");
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }

    private static bool ValidateAndConfirmArea(BoundingBox bbox)
    {
        if (!bbox.IsWithinContiguousUsa())
        {
            AnsiConsole.MarkupLine("[yellow]Warning: Selected coordinates extend beyond the contiguous USA (Lat 24°-50°, Lon -125° to -66°).[/]");
        }

        if (bbox.AreaSqDeg > 20.0)
        {
            AnsiConsole.MarkupLine($"[yellow]Warning: Selected area is {bbox.Width:F2}° × {bbox.Height:F2}° ([bold]{bbox.AreaSqDeg:F1} sq degrees[/]).[/]");
            AnsiConsole.MarkupLine("[grey]For comparison, an entire mountain range is typically 1-4 sq degrees. Very large areas require substantial processing time.[/]");

            if (!AnsiConsole.Confirm("Do you wish to proceed with this boundary size?", false))
            {
                return false;
            }
        }

        return true;
    }
}
