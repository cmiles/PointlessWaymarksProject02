using Spectre.Console;

namespace PwMapLayers.UI;

public static class HelpUi
{
    public static void Show()
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold cyan]PW Map Layers Help & Documentation[/]").LeftJustified());

        var panel = new Panel("""
[bold yellow]PW Map Layers - Offline Map Processing Suite[/]

This tool wraps all offline map layer generation for PointedHorizons and outdoor GIS mapping, producing standard cloud-optimized PMTiles (v3) archives.

[bold green]1. Contours, Hillshade & 3D Terrain-RGB[/]
* [bold]Contours:[/] Generates 40 ft (12.192m) vector contour lines from SRTM 1-arc-second (.hgt) DEM tiles via GDAL & Tippecanoe. Output: [cyan][[state]]_contours.pmtiles[/] (zooms 10-13).
* [bold]Hillshade:[/] Generates Web Mercator multidirectional raster hillshades with pyramid overviews. Output: [cyan][[state]]_hillshade.pmtiles[/] (zooms 0-12).
* [bold]Terrain-RGB:[/] Encodes elevation into 24-bit Mapbox Terrain-RGB format for 3D terrain mesh rendering in MapLibre/Mapbox. Output: [cyan][[state]]_terrain_rgb.pmtiles[/] (zooms 5-12).

[bold green]2. Outdoor Vector Basemaps (Planetiler)[/]
* Compiles Geofabrik OpenStreetMap extracts (.osm.pbf) into ultra-fast vector PMTiles basemaps using our custom [cyan]protomaps-basemap-outdoor[/] Planetiler profile.
* Key features: hiking trails, footways, cycleways, dirt roads, trailheads, campgrounds, wilderness huts, water sources, and mountain peaks are rendered at zoom 8+ (instead of being hidden until zoom 13-15).

[bold green]3. DEM Peaks & Summits Extractor[/]
* Scans .hgt elevation files in your DEM directory and extracts named mountain peaks, summits, and volcanoes from OpenStreetMap Overpass API.
* Automatically reads elevations directly from the binary .hgt grid when an OSM peak lacks an elevation tag.
* Outputs standard GPX 1.1 files ([cyan][[TileKey]].peaks.gpx[/]) that can be viewed and edited in any GPS/GIS software.

[bold green]4. GeoPDF to PMTiles Converter[/]
* Converts USGS 7.5-minute topographic GeoPDFs or general GeoTIFFs into Web Mercator raster PMTiles.
* Supports cropping map collars and neatlines, building pyramid overviews, and mosaicing multiple map sheets into one seamless PMTiles layer.

[bold green]5. USDA Forest Service FSTopo Clearinghouse[/]
* Connects directly to the USDA Forest Service Primary Base Series (PBS) raster gateway.
* Lets you browse by state, search by quad name, or enter coordinates to download official FSTopo 7.5-minute GeoTIFFs and GeoPDFs.
* Downloaded quads can be automatically converted into individual PMTiles or combined into a multi-quad seamless mosaic.

[bold green]6. USGS Topo PMTiles Assembler (Historic and US Topo)[/]
* Select an area rectangle on a web map (capped to a practical regional size).
* Queries the USGS The National Map (TNM) REST API across all available scales (Historical Topographic Maps & US Topo).
* Groups available maps by scale (most to least detailed) and shows top map years per scale, downloads each quad's closest edition, strips collars via GDAL neatline cropping, and builds a seamless PMTiles mosaic.

[bold green]7. Download US Elevation DEM Tiles (.hgt)[/]
* Select an area rectangle on a US overview web map with live 1°×1° DEM tile grid preview.
* Choose the destination folder in a folder picker (pre-selected to your configured DEM directory) and opt to skip or overwrite existing .hgt files.
* Downloads 1-arc-second (~30m, 3601×3601) .hgt.gz elevation tiles from AWS Open Data Terrain Tiles (Skadi) and unzips them into ready-to-use .hgt files.

[bold yellow]Prerequisites:[/]
* Docker Desktop must be running for GDAL/Tippecanoe and Planetiler container tasks.
* DEM .hgt files are expected in your DEM Directory (default [cyan]M:\PointlessWaymarksPublications\dem[/]).
""")
        {
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.DarkSlateGray1),
            Padding = new Padding(2, 1, 2, 1)
        };

        AnsiConsole.Write(panel);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]Press any key to return to the main menu...[/]");
        Console.ReadKey(true);
    }
}
