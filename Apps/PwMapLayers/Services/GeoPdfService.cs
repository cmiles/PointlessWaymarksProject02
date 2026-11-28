using System.Diagnostics;
using System.Globalization;
using System.Text;
using PwMapLayers.Configuration;
using Spectre.Console;

namespace PwMapLayers.Services;

public class GeoPdfService
{
    public static async Task<bool> ConvertAsync(
        List<string> inputFiles,
        string outputPmTilesName,
        AppSettings settings,
        bool mosaic = false,
        int maxZoom = 16,
        CancellationToken ct = default)
    {
        if (inputFiles.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No input files provided for conversion.[/]");
            return false;
        }

        var absOutputDir = Path.GetFullPath(settings.OutputDir);
        Directory.CreateDirectory(absOutputDir);

        if (mosaic)
        {
            return await ConvertMosaicAsync(inputFiles, outputPmTilesName, absOutputDir, maxZoom, ct);
        }
        else
        {
            bool allSuccess = true;
            foreach (var file in inputFiles)
            {
                var outName = Path.GetFileNameWithoutExtension(file) + ".pmtiles";
                var ok = await ConvertSingleAsync(file, outName, absOutputDir, maxZoom, ct);
                if (!ok) allSuccess = false;
            }
            return allSuccess;
        }
    }

    private static async Task<bool> ConvertSingleAsync(
        string inputFile,
        string outputFileName,
        string absOutputDir,
        int maxZoom,
        CancellationToken ct)
    {
        var absInput = Path.GetFullPath(inputFile);
        var inputDir = Path.GetDirectoryName(absInput)!;
        var fileName = Path.GetFileName(absInput);

        var outFile = Path.Combine(absOutputDir, outputFileName);
        AnsiConsole.MarkupLine($"[cyan]Converting[/] [yellow]{Markup.Escape(fileName)}[/] -> [bold]{Markup.Escape(outputFileName)}[/] (Max Zoom: {maxZoom})...");

        double targetRes = 40075016.68557849 / (256.0 * Math.Pow(2, maxZoom));
        string resStr = targetRes.ToString("F6", CultureInfo.InvariantCulture);

        var bash = $$"""
set -e
echo "  [$(date +%T)] Inspecting color palette..."
if gdalinfo "/in/{{fileName}}" | grep -q "ColorInterp=Palette"; then
    echo "  [$(date +%T)] Paletted raster detected -> expanding color table to 32-bit RGBA..."
    gdal_translate -of VRT -expand rgba "/in/{{fileName}}" /tmp/src.vrt
    WARP_SRC="/tmp/src.vrt"
else
    WARP_SRC="/in/{{fileName}}"
fi

echo "  [$(date +%T)] Warping {{fileName}} to Web Mercator (EPSG:3857) at Zoom {{maxZoom}} (~{{targetRes:F2}}m/px)..."
gdalwarp -t_srs EPSG:3857 -tr {{resStr}} {{resStr}} -r bilinear -multi \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 \
    -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
    "$WARP_SRC" /tmp/warped.tif
rm -f /tmp/src.vrt

echo "  [$(date +%T)] Packaging into MBTiles raster archive..."
gdal_translate -of MBTiles -co ZOOM_LEVEL_STRATEGY=LOWER \
    --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    /tmp/warped.tif /tmp/warped.mbtiles
rm -f /tmp/warped.tif

echo "  [$(date +%T)] Generating pyramid overviews..."
gdaladdo --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    -r average /tmp/warped.mbtiles 2 4 8 16 32 64

echo "  [$(date +%T)] Converting MBTiles to PMTiles..."
pmtiles convert --force /tmp/warped.mbtiles "/out/{{outputFileName}}"
rm -f /tmp/warped.mbtiles
echo "  [$(date +%T)] -> Saved /out/{{outputFileName}}"
""";

        var dockerArgs = new[]
        {
            "run", "--rm",
            "--shm-size=2g",
            "-v", $"{inputDir}:/in:ro",
            "-v", $"{absOutputDir}:/out",
            "jimmyrocks/gdaltippe:latest",
            "bash", "-c", bash
        };

        var sw = Stopwatch.StartNew();
        var res = await DockerRunner.RunContainerAsync(
            dockerArgs,
            line => AnsiConsole.MarkupLine($"[grey]  {Markup.Escape(line)}[/]"),
            err => AnsiConsole.MarkupLine($"[yellow]  {Markup.Escape(err)}[/]"),
            ct);

        sw.Stop();
        if (res.ExitCode == 0 && File.Exists(outFile))
        {
            AnsiConsole.MarkupLine($"[green]✓ Converted {Markup.Escape(outputFileName)} in {sw.Elapsed:mm\\:ss}[/]");
            return true;
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]✗ Conversion failed for {Markup.Escape(fileName)} (Exit code: {res.ExitCode})[/]");
            return false;
        }
    }

    private static async Task<bool> ConvertMosaicAsync(
        List<string> inputFiles,
        string outputFileName,
        string absOutputDir,
        int maxZoom,
        CancellationToken ct)
    {
        var firstFile = inputFiles[0];
        var commonDir = Path.GetDirectoryName(Path.GetFullPath(firstFile))!;

        bool allInSameDir = inputFiles.All(f => Path.GetDirectoryName(Path.GetFullPath(f))!.Equals(commonDir, StringComparison.OrdinalIgnoreCase));
        string mountDir = commonDir;

        string? tempStaging = null;
        if (!allInSameDir)
        {
            tempStaging = Path.Combine(Path.GetTempPath(), $"PwMapLayers_Mosaic_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempStaging);
            mountDir = tempStaging;
            foreach (var f in inputFiles)
            {
                var dest = Path.Combine(tempStaging, Path.GetFileName(f));
                File.Copy(f, dest, true);
            }
        }

        try
        {
            var outFile = Path.Combine(absOutputDir, outputFileName);
            AnsiConsole.MarkupLine($"[cyan]Mosaicing and converting [bold]{inputFiles.Count}[/] map sheets -> [bold]{Markup.Escape(outputFileName)}[/] (Max Zoom: {maxZoom})...[/]");

            // Write input file list to avoid shell command-line length limits with large quad counts
            var fileListLines = string.Join("\n", inputFiles.Select(f => $"/in/{Path.GetFileName(f)}"));
            var fileListB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(fileListLines));

            double targetRes = 40075016.68557849 / (256.0 * Math.Pow(2, maxZoom));
            string resStr = targetRes.ToString("F6", CultureInfo.InvariantCulture);

            var bash = $$"""
set -e
echo "{{fileListB64}}" | base64 -d > /tmp/input_files.txt

echo "  [$(date +%T)] Building Virtual Raster Mosaic (VRT)..."
gdalbuildvrt -input_file_list /tmp/input_files.txt /tmp/mosaic.vrt
rm -f /tmp/input_files.txt

echo "  [$(date +%T)] Inspecting color palette..."
if gdalinfo /tmp/mosaic.vrt | grep -q "ColorInterp=Palette"; then
    echo "  [$(date +%T)] Paletted raster detected -> expanding color table to 32-bit RGBA..."
    gdal_translate -of VRT -expand rgba /tmp/mosaic.vrt /tmp/input.vrt
    WARP_INPUT="/tmp/input.vrt"
else
    WARP_INPUT="/tmp/mosaic.vrt"
fi

echo "  [$(date +%T)] Warping Mosaic to Web Mercator (EPSG:3857) at Zoom {{maxZoom}} (~{{targetRes:F2}}m/px)..."
gdalwarp -t_srs EPSG:3857 -tr {{resStr}} {{resStr}} -r bilinear -multi \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 \
    -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
    "$WARP_INPUT" /tmp/warped.tif
rm -f /tmp/mosaic.vrt /tmp/input.vrt

echo "  [$(date +%T)] Packaging into MBTiles raster archive..."
gdal_translate -of MBTiles -co ZOOM_LEVEL_STRATEGY=LOWER \
    --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    /tmp/warped.tif /tmp/warped.mbtiles
rm -f /tmp/warped.tif

echo "  [$(date +%T)] Generating pyramid overviews..."
gdaladdo --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    -r average /tmp/warped.mbtiles 2 4 8 16 32 64

echo "  [$(date +%T)] Converting MBTiles to PMTiles..."
pmtiles convert --force /tmp/warped.mbtiles "/out/{{outputFileName}}"
rm -f /tmp/warped.mbtiles
echo "  [$(date +%T)] -> Saved /out/{{outputFileName}}"
""";

            var dockerArgs = new[]
            {
                "run", "--rm",
                "--shm-size=2g",
                "-v", $"{mountDir}:/in:ro",
                "-v", $"{absOutputDir}:/out",
                "jimmyrocks/gdaltippe:latest",
                "bash", "-c", bash
            };

            var sw = Stopwatch.StartNew();
            var res = await DockerRunner.RunContainerAsync(
                dockerArgs,
                line => AnsiConsole.MarkupLine($"[grey]  {Markup.Escape(line)}[/]"),
                err => AnsiConsole.MarkupLine($"[yellow]  {Markup.Escape(err)}[/]"),
                ct);

            sw.Stop();
            if (res.ExitCode == 0 && File.Exists(outFile))
            {
                AnsiConsole.MarkupLine($"[green]✓ Mosaic generated successfully in {sw.Elapsed:mm\\:ss}:[/] [bold]{Markup.Escape(outputFileName)}[/]");
                return true;
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✗ Mosaic conversion failed (Exit code: {res.ExitCode})[/]");
                return false;
            }
        }
        finally
        {
            if (tempStaging != null && Directory.Exists(tempStaging))
            {
                try { Directory.Delete(tempStaging, true); } catch { }
            }
        }
    }
}
