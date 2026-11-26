using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public class DemPeaksService
{
    private static readonly HttpClient Http = new();
    private static readonly string[] OverpassMirrors =
    [
        "https://overpass-api.de/api/interpreter",
        "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
        "https://overpass.kumi.systems/api/interpreter"
    ];

    public record TileBounds(string TileKey, double South, double West, double North, double East);

    public record PeakItem(string Name, double Lat, double Lon, double? EleMeters, string? Wikidata);

    public static async Task ExtractPeaksAsync(
        List<string>? requestedTiles,
        List<UsState>? filterStates,
        AppSettings settings,
        double minElevationM = 0.0,
        bool overwrite = false,
        CancellationToken ct = default)
    {
        var absDemDir = Path.GetFullPath(settings.DemDir);
        var absOutputDir = Path.GetFullPath(string.IsNullOrWhiteSpace(settings.OutputDir) ? settings.DemDir : settings.OutputDir);

        if (!Directory.Exists(absDemDir))
        {
            AnsiConsole.MarkupLine($"[red]DEM directory not found:[/] {absDemDir}");
            return;
        }

        Directory.CreateDirectory(absOutputDir);

        // Discover tiles
        var tilesToProcess = new List<TileBounds>();
        var hgtFiles = Directory.GetFiles(absDemDir, "*.hgt")
            .Concat(Directory.GetFiles(absDemDir, "*.zip"))
            .ToList();

        var discoveredMap = new Dictionary<string, (TileBounds Bounds, string Path)>();
        foreach (var file in hgtFiles)
        {
            var baseName = Path.GetFileNameWithoutExtension(file);
            if (baseName.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase))
            {
                baseName = Path.GetFileNameWithoutExtension(baseName);
            }

            var tb = ParseTileBounds(baseName);
            if (tb != null)
            {
                discoveredMap[tb.TileKey] = (tb, file);
            }
        }

        // Filter by state or requested tiles
        foreach (var (key, (bounds, path)) in discoveredMap)
        {
            if (requestedTiles != null && requestedTiles.Count > 0)
            {
                if (!requestedTiles.Any(t => t.Equals(key, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            if (filterStates != null && filterStates.Count > 0)
            {
                bool inState = filterStates.Any(s => s.Intersects(bounds.South, bounds.West, bounds.North, bounds.East));
                if (!inState) continue;
            }

            tilesToProcess.Add(bounds);
        }

        tilesToProcess = tilesToProcess.OrderBy(t => t.TileKey).ToList();

        if (tilesToProcess.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No matching DEM tiles found to extract peaks.[/]");
            return;
        }

        AnsiConsole.MarkupLine($"[cyan]Found [bold]{tilesToProcess.Count}[/] tiles to process for DEM peak extraction.[/]");

        int completed = 0;
        int skipped = 0;

        await AnsiConsole.Progress()
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new RemainingTimeColumn(),
                new SpinnerColumn())
            .StartAsync(async ctx =>
            {
                var progressTask = ctx.AddTask("[green]Extracting DEM Peaks[/]", maxValue: tilesToProcess.Count);

                foreach (var tile in tilesToProcess)
                {
                    if (ct.IsCancellationRequested) break;

                    var outGpx = Path.Combine(absOutputDir, $"{tile.TileKey}.peaks.gpx");
                    if (File.Exists(outGpx) && !overwrite)
                    {
                        skipped++;
                        progressTask.Increment(1);
                        continue;
                    }

                    progressTask.Description = $"[green]Querying OSM summits for {tile.TileKey}[/]";

                    try
                    {
                        var peaks = await QuerySummitsForTileAsync(tile, ct);

                        // If peak lacks elevation, read from .hgt file
                        if (discoveredMap.TryGetValue(tile.TileKey, out var val) && File.Exists(val.Path))
                        {
                            for (int i = 0; i < peaks.Count; i++)
                            {
                                if (!peaks[i].EleMeters.HasValue)
                                {
                                    var ele = GetElevationFromHgt(val.Path, tile, peaks[i].Lat, peaks[i].Lon);
                                    if (ele.HasValue)
                                    {
                                        peaks[i] = peaks[i] with { EleMeters = ele.Value };
                                    }
                                }
                            }
                        }

                        // Filter by min elevation
                        if (minElevationM > 0)
                        {
                            peaks = peaks.Where(p => (p.EleMeters ?? 0) >= minElevationM).ToList();
                        }

                        // Write GPX
                        WritePeaksGpx(outGpx, tile, peaks);
                        completed++;
                    }
                    catch (Exception ex)
                    {
                        AnsiConsole.MarkupLine($"[red]Failed {tile.TileKey}: {Markup.Escape(ex.Message)}[/]");
                    }

                    progressTask.Increment(1);
                    await Task.Delay(1000, ct); // Polite API rate limit
                }
            });

        AnsiConsole.MarkupLine($"[green]✓ Peak extraction complete:[/] [bold]{completed}[/] extracted, [bold]{skipped}[/] skipped (already exist).");
    }

    public static TileBounds? ParseTileBounds(string key)
    {
        var match = Regex.Match(key.ToUpperInvariant(), @"^([NS])(\d{2})([EW])(\d{3})$");
        if (!match.Success) return null;

        double lat = double.Parse(match.Groups[2].Value);
        if (match.Groups[1].Value == "S") lat = -lat;

        double lon = double.Parse(match.Groups[4].Value);
        if (match.Groups[3].Value == "W") lon = -lon;

        return new TileBounds(key.ToUpperInvariant(), lat, lon, lat + 1.0, lon + 1.0);
    }

    private static async Task<List<PeakItem>> QuerySummitsForTileAsync(TileBounds bounds, CancellationToken ct)
    {
        var query = $"""
[out:json][timeout:35];
(
  node["natural"="peak"]["name"]({bounds.South:F4},{bounds.West:F4},{bounds.North:F4},{bounds.East:F4});
  node["natural"="volcano"]["name"]({bounds.South:F4},{bounds.West:F4},{bounds.North:F4},{bounds.East:F4});
);
out body;
""";

        foreach (var mirror in OverpassMirrors)
        {
            try
            {
                using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("data", query)]);
                using var response = await Http.PostAsync(mirror, content, ct);
                if (!response.IsSuccessStatusCode) continue;

                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                var list = new List<PeakItem>();
                if (doc.RootElement.TryGetProperty("elements", out var elements))
                {
                    foreach (var elem in elements.EnumerateArray())
                    {
                        double lat = elem.GetProperty("lat").GetDouble();
                        double lon = elem.GetProperty("lon").GetDouble();
                        string name = "";
                        double? ele = null;
                        string? wikidata = null;

                        if (elem.TryGetProperty("tags", out var tags))
                        {
                            if (tags.TryGetProperty("name", out var nameProp)) name = nameProp.GetString() ?? "";
                            if (tags.TryGetProperty("ele", out var eleProp))
                            {
                                var eleStr = eleProp.GetString();
                                if (!string.IsNullOrWhiteSpace(eleStr) && double.TryParse(eleStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
                                {
                                    ele = parsed;
                                }
                            }
                            if (tags.TryGetProperty("wikidata", out var wd)) wikidata = wd.GetString();
                        }

                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            list.Add(new PeakItem(name, lat, lon, ele, wikidata));
                        }
                    }
                }

                return list;
            }
            catch
            {
                // Try next mirror
            }
        }

        throw new Exception($"All Overpass API mirrors failed for tile {bounds.TileKey}");
    }

    private static double? GetElevationFromHgt(string hgtPath, TileBounds bounds, double lat, double lon)
    {
        try
        {
            var fi = new FileInfo(hgtPath);
            int gridSize = fi.Length >= 25000000 ? 3601 : 1201;

            int row = (int)Math.Round((bounds.North - lat) * (gridSize - 1));
            int col = (int)Math.Round((lon - bounds.West) * (gridSize - 1));

            row = Math.Clamp(row, 0, gridSize - 1);
            col = Math.Clamp(col, 0, gridSize - 1);

            long offset = (long)(row * gridSize + col) * 2;
            if (offset + 2 > fi.Length) return null;

            using var fs = File.OpenRead(hgtPath);
            fs.Seek(offset, SeekOrigin.Begin);

            int b0 = fs.ReadByte();
            int b1 = fs.ReadByte();
            if (b0 < 0 || b1 < 0) return null;

            int raw = (b0 << 8) | b1;
            if (raw >= 32768) raw -= 65536;

            if (raw <= -500) return null;
            return raw;
        }
        catch
        {
            return null;
        }
    }

    private static void WritePeaksGpx(string outGpx, TileBounds tile, List<PeakItem> peaks)
    {
        XNamespace gpxNs = "http://www.topografix.com/GPX/1/1";
        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(gpxNs + "gpx",
                new XAttribute("version", "1.1"),
                new XAttribute("creator", "PwMapLayers"),
                new XElement(gpxNs + "metadata",
                    new XElement(gpxNs + "name", $"{tile.TileKey} Summits"),
                    new XElement(gpxNs + "desc", $"Extracted summits and highpoints for 1x1 degree DEM tile {tile.TileKey}"),
                    new XElement(gpxNs + "time", DateTime.UtcNow.ToString("o"))),
                peaks.Select(p =>
                {
                    var wpt = new XElement(gpxNs + "wpt",
                        new XAttribute("lat", p.Lat.ToString("F6", CultureInfo.InvariantCulture)),
                        new XAttribute("lon", p.Lon.ToString("F6", CultureInfo.InvariantCulture)),
                        new XElement(gpxNs + "name", p.Name));

                    if (p.EleMeters.HasValue)
                    {
                        wpt.Add(new XElement(gpxNs + "ele", p.EleMeters.Value.ToString("F1", CultureInfo.InvariantCulture)));
                        wpt.Add(new XElement(gpxNs + "cmt", $"{p.EleMeters.Value:F0} m ({(p.EleMeters.Value * 3.28084):F0} ft)"));
                    }

                    wpt.Add(new XElement(gpxNs + "sym", "Summit"));
                    wpt.Add(new XElement(gpxNs + "type", "Summit"));
                    return wpt;
                })
            )
        );

        doc.Save(outGpx);
    }
}
