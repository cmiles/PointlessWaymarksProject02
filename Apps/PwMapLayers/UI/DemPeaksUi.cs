using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class DemPeaksUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold yellow]Extract DEM Peaks & Summits to GPX[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Scans 1°x1° SRTM .hgt tiles in your DEM directory and creates [TileKey].peaks.gpx.[/]");
        AnsiConsole.MarkupLine("[grey]Elevation is queried from Overpass API or read directly from the binary .hgt tile.[/]\n");

        var mode = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("How would you like to select tiles?")
                .AddChoices(
                    "All tiles currently in DEM directory",
                    "Filter tiles by US State(s)",
                    "Specify tile keys manually (e.g. N32W111, N31W110)",
                    "Cancel and return"));

        if (mode.StartsWith("Cancel")) return;

        List<UsState>? filterStates = null;
        List<string>? requestedTiles = null;

        if (mode.Contains("by US State"))
        {
            var statePrompt = new MultiSelectionPrompt<UsState>()
                .Title("Select [green]States[/] to filter DEM tiles:")
                .PageSize(15)
                .UseConverter(s => $"{s.Code} - {s.Name}");

            foreach (var s in UsStates.All.Where(s => s.IsContiguous))
            {
                statePrompt.AddChoice(s);
            }

            var chosen = AnsiConsole.Prompt(statePrompt);
            if (chosen.Count == 0) return;
            filterStates = chosen;
        }
        else if (mode.Contains("manually"))
        {
            var input = AnsiConsole.Ask<string>("Enter tile keys separated by commas (e.g. [green]N32W111, N32W110[/]):");
            requestedTiles = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (requestedTiles.Count == 0) return;
        }

        double minEle = AnsiConsole.Prompt(
            new TextPrompt<double>("Minimum summit elevation in meters (enter 0 for all peaks):")
                .DefaultValue(0.0));

        bool overwrite = AnsiConsole.Confirm("Overwrite existing .peaks.gpx files?", false);

        AnsiConsole.WriteLine();
        await DemPeaksService.ExtractPeaksAsync(requestedTiles, filterStates, settings, minEle, overwrite, ct);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }
}
