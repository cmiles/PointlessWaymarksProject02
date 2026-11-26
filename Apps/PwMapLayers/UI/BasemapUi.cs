using PwMapLayers.Configuration;
using PwMapLayers.Models;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class BasemapUi
{
    public static async Task ShowAsync(AppSettings settings, CancellationToken ct = default)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold cyan]Generate Outdoor Vector Basemaps (Planetiler)[/]").LeftJustified());

        AnsiConsole.MarkupLine("[grey]Builds custom outdoor recreation PMTiles from OpenStreetMap extracts via Planetiler.[/]");
        AnsiConsole.MarkupLine("[grey]Includes hiking paths, cycleways, tracks, trailheads, campgrounds, and water at minzoom 8.[/]\n");

        var statePrompt = new MultiSelectionPrompt<UsState>()
            .Title("Select one or more [green]States[/] to build basemaps for:")
            .PageSize(15)
            .WrapAround()
            .UseConverter(s => $"{s.Code} - {s.Name,-20} [grey]({s.GeofabrikSlug}.osm.pbf)[/]");

        foreach (var state in UsStates.All.Where(s => s.IsContiguous))
        {
            statePrompt.AddChoice(state);
        }

        var selectedStates = AnsiConsole.Prompt(statePrompt);
        if (selectedStates.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No states selected. Returning to main menu.[/]");
            return;
        }

        bool overwrite = AnsiConsole.Confirm("Overwrite existing [state]_basemap.pmtiles files if found?", false);

        for (int i = 0; i < selectedStates.Count; i++)
        {
            var state = selectedStates[i];
            AnsiConsole.Write(new Rule($"[bold cyan][{i + 1}/{selectedStates.Count}] Building Basemap: {state.Name} ({state.Code})[/]").LeftJustified());

            try
            {
                await BasemapService.BuildStateBasemapAsync(state, settings, overwrite, ct);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]Error building basemap for {state.Name}:[/] {Markup.Escape(ex.Message)}");
            }
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[green]✓ Basemap processing complete.[/]");
        AnsiConsole.MarkupLine("[grey]Press any key to return to main menu...[/]");
        Console.ReadKey(true);
    }
}
