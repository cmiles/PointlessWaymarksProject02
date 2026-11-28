using System.Diagnostics;
using Spectre.Console;

namespace PwMapLayers.UI;

public static class AboutUi
{
    public static void Show()
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold cyan]About PW Map Layers & Pointed Horizons[/]").LeftJustified());
        AnsiConsole.WriteLine();

        var panel = new Panel("""
[bold deepskyblue1]PW Map Layers - Offline Map Processing Suite[/]
PW Map Layers is an offline map processing suite and clearinghouse that generates cloud-optimized PMTiles (v3) archives for Pointed Horizons and outdoor GIS mapping, including 40 ft vector contour lines, Web Mercator hillshades, 3D terrain elevation meshes (Mapbox Terrain-RGB), custom outdoor vector basemaps via Planetiler, and USDA Forest Service FSTopo quad mosaics. Built with C#/.NET with code generation and assistance from Google's Gemini in Antigravity.

[bold deepskyblue1]Pointed Horizons[/]
Pointed Horizons is the companion cross-platform mobile and desktop map viewer featuring topo maps, offline PMTiles support, GPS tracking, sun/moon/sunset celestial times, and ray-traced horizons with labeled peaks. Pointed Horizons is a mashup of features that I have found useful using a combination of Garmin, Backcountry Navigator, Gaia, OnX, CalTopo, OruxNG, and PeakFinder over the past 20 years during my hiking, running, and adventures in the Southwest United States.

[bold deepskyblue1]About the Author[/]
App written and maintained by Charles Miles. A long time hiker, runner, photographer and explorer in Southern Arizona with over two decades of experience in software development, data management, and inventory control. I run the Thermo Fisher Unity Lab Services Vendor Managed Inventory program at Roche Tissue Diagnostics and am pursuing an AAS in Health Information Technology at Pima Community College to expand my skills into healthcare. I can be found outside in the Rincon Valley southeast of Tucson when not studying.
""")
        {
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.DarkSlateGray1),
            Padding = new Padding(2, 1, 2, 1)
        };

        AnsiConsole.Write(panel);
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.DarkSlateGray1)
            .AddColumn(new TableColumn("[bold yellow]Option / Resource[/]").NoWrap())
            .AddColumn(new TableColumn("[bold yellow]Details / URL[/]"));

        table.AddRow("[bold cyan][[1]][/] [bold]Resume:[/] Charles Miles", "[link=https://cmiles.info/Posts/Career/resume/resume.html]https://cmiles.info/Posts/Career/resume/resume.html[/]");
        table.AddRow("[bold cyan][[2]][/] [bold]Personal Website:[/] cmiles.info", "[link=https://cmiles.info/]https://cmiles.info/[/]");
        table.AddRow("[bold cyan][[3]][/] [bold]Photography:[/] Pointless Waymarks", "[link=https://pointlesswaymarks.com/]https://pointlesswaymarks.com/[/]");
        table.AddRow("[bold cyan][[4]][/] [bold]Source Code:[/] PointlessWaymarksProject02", "[link=https://github.com/cmiles/PointlessWaymarksProject02]https://github.com/cmiles/PointlessWaymarksProject02[/]");
        table.AddRow("[bold cyan][[5]][/] [bold]LinkedIn:[/] Charles Miles", "[link=https://www.linkedin.com/in/charlesamiles/]https://www.linkedin.com/in/charlesamiles/[/]");
        table.AddRow("    [bold]License:[/] MIT License", "Pointless Waymarks Project - Copyright (c) 2026 Charles Miles");

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu (or press 1-5 to open link in browser)...[/]");

        var key = Console.ReadKey(true);
        string? url = key.KeyChar switch
        {
            '1' => "https://cmiles.info/Posts/Career/resume/resume.html",
            '2' => "https://cmiles.info/",
            '3' => "https://pointlesswaymarks.com/",
            '4' => "https://github.com/cmiles/PointlessWaymarksProject02",
            '5' => "https://www.linkedin.com/in/charlesamiles/",
            _ => null
        };

        if (url != null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
