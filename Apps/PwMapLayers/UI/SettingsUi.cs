using PwMapLayers.Configuration;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class SettingsUi
{
    public static void Show(AppSettings settings)
    {
        while (true)
        {
            AnsiConsole.Clear();
            AnsiConsole.Write(new Rule("[bold cyan]Working Directories & Settings[/]").LeftJustified());

            var table = new Table().Border(TableBorder.Rounded);
            table.AddColumn("[bold]Setting[/]");
            table.AddColumn("[bold]Current Path / Value[/]");

            table.AddRow("Output Directory (.pmtiles)", Markup.Escape(settings.OutputDir));
            table.AddRow("DEM Directory (.hgt elevation tiles)", Markup.Escape(settings.DemDir));
            table.AddRow("OSM Directory (.osm.pbf extracts)", Markup.Escape(settings.OsmDir));
            table.AddRow("Temp / Scratch Directory", Markup.Escape(settings.TempDir));
            table.AddRow("Default Max Zoom", settings.DefaultMaxZoom.ToString());
            table.AddRow("Contour Interval (meters)", $"{settings.DefaultContourIntervalMeters} m (40 ft)");

            AnsiConsole.Write(table);

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("Choose an option:")
                    .AddChoices(
                        "Change Output Directory",
                        "Change DEM Directory",
                        "Change OSM Directory",
                        "Change Temp / Scratch Directory",
                        "Save and Return to Main Menu",
                        "Cancel"));

            if (choice == "Cancel" || choice == "Save and Return to Main Menu")
            {
                settings.Save();
                break;
            }

            switch (choice)
            {
                case "Change Output Directory":
                    settings.OutputDir = PromptDirectory("Enter new Output Directory:", settings.OutputDir);
                    break;
                case "Change DEM Directory":
                    settings.DemDir = PromptDirectory("Enter new DEM Directory:", settings.DemDir);
                    break;
                case "Change OSM Directory":
                    settings.OsmDir = PromptDirectory("Enter new OSM Directory:", settings.OsmDir);
                    break;
                case "Change Temp / Scratch Directory":
                    settings.TempDir = PromptDirectory("Enter new Temp Directory:", settings.TempDir);
                    break;
            }
        }
    }

    private static string PromptDirectory(string prompt, string current)
    {
        var input = AnsiConsole.Ask(prompt, current).Trim('"', '\'');
        if (!Directory.Exists(input))
        {
            if (AnsiConsole.Confirm($"Directory '{input}' does not exist. Create it?", true))
            {
                try
                {
                    Directory.CreateDirectory(input);
                }
                catch (Exception ex)
                {
                    AnsiConsole.MarkupLine($"[red]Failed to create directory:[/] {Markup.Escape(ex.Message)}");
                    Console.ReadKey(true);
                    return current;
                }
            }
        }
        return input;
    }
}
