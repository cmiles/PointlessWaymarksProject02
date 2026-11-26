using System.Diagnostics;
using System.Text;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public class ContoursAndShadingService
{
    public record Options(
        bool Contours = true,
        bool Hillshade = true,
        bool TerrainRgb = true,
        double ContourIntervalMeters = 12.192,
        int MaxZoom = 12,
        int TimeoutMinutes = 180,
        bool Overwrite = false);

    public static Task GenerateAsync(
        UsState state,
        AppSettings settings,
        Options options,
        CancellationToken ct = default)
    {
        return GenerateAreaAsync(state.SnakeCaseName, state.Name, BoundingBox.FromState(state), settings, options, ct);
    }

    public static async Task GenerateAreaAsync(
        string areaKey,
        string displayName,
        BoundingBox bbox,
        AppSettings settings,
        Options options,
        CancellationToken ct = default)
    {
        var absDemDir = Path.GetFullPath(settings.DemDir);
        var absOutputDir = Path.GetFullPath(settings.OutputDir);
        var absScratchDir = Path.Combine(absOutputDir, ".tmp_scratch");

        if (!Directory.Exists(absDemDir))
        {
            AnsiConsole.MarkupLine($"[red]Error: DEM directory not found at:[/] {absDemDir}");
            return;
        }

        Directory.CreateDirectory(absOutputDir);
        Directory.CreateDirectory(absScratchDir);

        var snake = areaKey.ToLowerInvariant().Replace(" ", "_").Replace("-", "_");
        var contoursOut = Path.Combine(absOutputDir, $"{snake}_contours.pmtiles");
        var hillshadeOut = Path.Combine(absOutputDir, $"{snake}_hillshade.pmtiles");
        var terrainRgbOut = Path.Combine(absOutputDir, $"{snake}_terrain_rgb.pmtiles");

        bool needContours = options.Contours && (options.Overwrite || !File.Exists(contoursOut));
        bool needHillshade = options.Hillshade && (options.Overwrite || !File.Exists(hillshadeOut));
        bool needTerrainRgb = options.TerrainRgb && (options.Overwrite || !File.Exists(terrainRgbOut));

        if (!needContours && !needHillshade && !needTerrainRgb)
        {
            AnsiConsole.MarkupLine($"[yellow]  -> All requested layers already exist for {displayName}. Skipping (use Overwrite to re-generate).[/]");
            return;
        }

        // Calculate tile bounds in EPSG:3857
        var (tMinX, tMinY, tMaxX, tMaxY, res) = CalculateTileAlignedBounds(bbox, options.MaxZoom);

        var containerName = $"ph_dem_{snake}_{Guid.NewGuid():N}"[..24];

        var bashScript = new StringBuilder();
        bashScript.AppendLine("set -e");
        bashScript.AppendLine($"echo \"  [$(date +%T)] [Step 1/4] Building Virtual Raster (VRT) clipped to {snake}...\"");
        bashScript.AppendLine($"gdalbuildvrt -te {bbox.MinLon} {bbox.MinLat} {bbox.MaxLon} {bbox.MaxLat} /tmp/{snake}_dem.vrt /dems/*.hgt");
        bashScript.AppendLine($"if ! grep -q '/dems/' /tmp/{snake}_dem.vrt; then echo \"ERROR: No overlapping .hgt files found in /dems\"; rm -f /tmp/{snake}_dem.vrt; exit 2; fi");

        // Contours
        if (needContours)
        {
            bashScript.AppendLine($"echo \"  [$(date +%T)] [Step 2/4] Generating {options.ContourIntervalMeters}m Contours & Packaging Vector PMTiles...\"");
            bashScript.AppendLine("mkdir -p /tmp/tippecanoe_tmp");
            bashScript.AppendLine($"gdal_contour -f GeoJSONSeq -a ele -i {options.ContourIntervalMeters} --config GDAL_CACHEMAX 1024 /tmp/{snake}_dem.vrt /vsistdout/ | \\");
            bashScript.AppendLine($"tippecanoe --force -t /tmp/tippecanoe_tmp -o /tmp/{snake}_contours.mbtiles -l \"contours\" -Z10 -z13 --simplify-only-low-zooms --no-tile-size-limit");
            bashScript.AppendLine($"pmtiles convert --force /tmp/{snake}_contours.mbtiles /out/{snake}_contours.pmtiles");
            bashScript.AppendLine($"rm -f /tmp/{snake}_contours.mbtiles");
            bashScript.AppendLine("rm -rf /tmp/tippecanoe_tmp");
            bashScript.AppendLine($"echo \"  [$(date +%T)]            -> Saved /out/{snake}_contours.pmtiles\"");
        }
        else
        {
            bashScript.AppendLine("echo \"  [Step 2/4] Contours skipped.\"");
        }

        // Hillshade
        if (needHillshade)
        {
            bashScript.AppendLine("echo \"  [$(date +%T)] [Step 3/4] Generating Raster Hillshade...\"");
            bashScript.AppendLine($"gdalwarp -t_srs EPSG:3857 -te {tMinX:F4} {tMinY:F4} {tMaxX:F4} {tMaxY:F4} -tr {res:F14} {res:F14} -r bilinear -multi --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES -co BLOCKXSIZE=256 -co BLOCKYSIZE=256 /tmp/{snake}_dem.vrt /tmp/{snake}_dem_3857.tif");
            bashScript.AppendLine($"gdaldem hillshade /tmp/{snake}_dem_3857.tif /tmp/{snake}_hillshade.tif --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES -co BLOCKXSIZE=256 -co BLOCKYSIZE=256");
            bashScript.AppendLine($"rm -f /tmp/{snake}_dem_3857.tif");
            bashScript.AppendLine($"gdal_translate -of MBTiles --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF /tmp/{snake}_hillshade.tif /tmp/{snake}_hillshade.mbtiles");
            bashScript.AppendLine($"rm -f /tmp/{snake}_hillshade.tif");
            bashScript.AppendLine($"gdaladdo --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF -r average /tmp/{snake}_hillshade.mbtiles 2 4 8 16 32 64 128");
            bashScript.AppendLine($"pmtiles convert --force /tmp/{snake}_hillshade.mbtiles /out/{snake}_hillshade.pmtiles");
            bashScript.AppendLine($"rm -f /tmp/{snake}_hillshade.mbtiles");
            bashScript.AppendLine($"echo \"  [$(date +%T)]            -> Saved /out/{snake}_hillshade.pmtiles\"");
        }
        else
        {
            bashScript.AppendLine("echo \"  [Step 3/4] Hillshade skipped.\"");
        }

        // 3D Terrain-RGB
        if (needTerrainRgb)
        {
            bashScript.AppendLine("echo \"  [$(date +%T)] [Step 4/4] Generating 3D Terrain-RGB...\"");
            bashScript.AppendLine($"gdalwarp -t_srs EPSG:3857 -te {tMinX:F4} {tMinY:F4} {tMaxX:F4} {tMaxY:F4} -tr {res:F14} {res:F14} -r bilinear -multi --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES -co BLOCKXSIZE=256 -co BLOCKYSIZE=256 /tmp/{snake}_dem.vrt /tmp/{snake}_dem_3857.tif");
            bashScript.AppendLine($$"""
python3 -c "
import numpy as np
from osgeo import gdal
gdal.UseExceptions()
src = gdal.Open('/tmp/{{snake}}_dem_3857.tif')
band = src.GetRasterBand(1)
xs, ys = src.RasterXSize, src.RasterYSize
driver = gdal.GetDriverByName('GTiff')
out = driver.Create('/tmp/{{snake}}_terrain_rgb.tif', xs, ys, 3, gdal.GDT_Byte, options=['COMPRESS=DEFLATE', 'TILED=YES', 'BIGTIFF=YES', 'BLOCKXSIZE=256', 'BLOCKYSIZE=256'])
out.SetGeoTransform(src.GetGeoTransform())
out.SetProjection(src.GetProjection())
bs = 2048
for y in range(0, ys, bs):
    h = min(bs, ys - y)
    for x in range(0, xs, bs):
        w = min(bs, xs - x)
        elev = band.ReadAsArray(x, y, w, h).astype(np.float32)
        elev[elev < -1000] = 0.0
        v = np.clip(np.round((elev + 10000.0) * 10.0), 0, 16777215).astype(np.uint32)
        r = ((v >> 16) & 0xFF).astype(np.uint8)
        g = ((v >> 8) & 0xFF).astype(np.uint8)
        b = (v & 0xFF).astype(np.uint8)
        out.GetRasterBand(1).WriteArray(r, x, y)
        out.GetRasterBand(2).WriteArray(g, x, y)
        out.GetRasterBand(3).WriteArray(b, x, y)
out.FlushCache()
"
""");
            bashScript.AppendLine($"rm -f /tmp/{snake}_dem_3857.tif");
            bashScript.AppendLine($"gdal_translate -of MBTiles --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF /tmp/{snake}_terrain_rgb.tif /tmp/{snake}_terrain_rgb.mbtiles");
            bashScript.AppendLine($"rm -f /tmp/{snake}_terrain_rgb.tif");
            bashScript.AppendLine($"gdaladdo --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF -r nearest /tmp/{snake}_terrain_rgb.mbtiles 2 4 8 16 32 64 128");
            bashScript.AppendLine($"pmtiles convert --force /tmp/{snake}_terrain_rgb.mbtiles /out/{snake}_terrain_rgb.pmtiles");
            bashScript.AppendLine($"rm -f /tmp/{snake}_terrain_rgb.mbtiles");
            bashScript.AppendLine($"echo \"  [$(date +%T)]            -> Saved /out/{snake}_terrain_rgb.pmtiles\"");
        }
        else
        {
            bashScript.AppendLine("echo \"  [Step 4/4] Terrain-RGB skipped.\"");
        }

        bashScript.AppendLine($"rm -f /tmp/{snake}_dem.vrt");

        var dockerArgs = new[]
        {
            "run", "--rm",
            "--name", containerName,
            "--shm-size=2g",
            "-v", $"{absDemDir}:/dems:ro",
            "-v", $"{absOutputDir}:/out",
            "jimmyrocks/gdaltippe:latest",
            "bash", "-c", bashScript.ToString()
        };

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (options.TimeoutMinutes > 0)
        {
            cts.CancelAfter(TimeSpan.FromMinutes(options.TimeoutMinutes));
        }

        var sw = Stopwatch.StartNew();
        AnsiConsole.MarkupLine($"[cyan]Running DEM processing container for[/] [bold]{displayName}[/] ({bbox.ToBBoxString()})...");

        try
        {
            var resCmd = await DockerRunner.RunContainerAsync(
                dockerArgs,
                line => AnsiConsole.MarkupLine($"[grey]{Markup.Escape(line)}[/]"),
                err => AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(err)}[/]"),
                cts.Token);

            sw.Stop();
            if (resCmd.ExitCode == 0)
            {
                AnsiConsole.MarkupLine($"[green]✓ Successfully completed {displayName} in {sw.Elapsed:mm\\:ss}[/]");
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✗ Container exited with code {resCmd.ExitCode} for {displayName}[/]");
            }
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.MarkupLine($"[red]✗ Processing timed out for {displayName} after {options.TimeoutMinutes} minutes![/]");
            try { await DockerRunner.RunContainerAsync(["kill", containerName]); } catch { }
        }
    }

    private static (double MinX, double MinY, double MaxX, double MaxY, double Res) CalculateTileAlignedBounds(BoundingBox bbox, int maxZoom)
    {
        static (double X, double Y) LonLatTo3857(double lon, double lat)
        {
            double x = lon * 20037508.342789244 / 180.0;
            double y = Math.Log(Math.Tan((90.0 + lat) * Math.PI / 360.0)) / (Math.PI / 180.0);
            y = y * 20037508.342789244 / 180.0;
            return (x, y);
        }

        var (x1, y1) = LonLatTo3857(bbox.MinLon, bbox.MinLat);
        var (x2, y2) = LonLatTo3857(bbox.MaxLon, bbox.MaxLat);

        double minX = Math.Min(x1, x2);
        double maxX = Math.Max(x1, x2);
        double minY = Math.Min(y1, y2);
        double maxY = Math.Max(y1, y2);

        double worldMinX = -20037508.342789244;
        double worldMaxY = 20037508.342789244;
        double tileW = 40075016.68557849 / Math.Pow(2, maxZoom);
        double res = tileW / 256.0;

        int tileXMin = (int)Math.Floor((minX - worldMinX) / tileW);
        int tileXMax = (int)Math.Ceiling((maxX - worldMinX) / tileW);
        int tileYMin = (int)Math.Floor((worldMaxY - maxY) / tileW);
        int tileYMax = (int)Math.Ceiling((worldMaxY - minY) / tileW);

        double targetMinX = worldMinX + tileXMin * tileW;
        double targetMaxX = worldMinX + tileXMax * tileW;
        double targetMinY = worldMaxY - tileYMax * tileW;
        double targetMaxY = worldMaxY - tileYMin * tileW;

        return (targetMinX, targetMinY, targetMaxX, targetMaxY, res);
    }
}
