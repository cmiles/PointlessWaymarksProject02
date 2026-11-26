using System.Diagnostics;
using System.Text;
using PwMapLayers.Configuration;
using Spectre.Console;

namespace PwMapLayers.Services;

public class GeoPdfService
{
    public static async Task ConvertAsync(
        List<string> inputFiles,
        string outputPmTilesName,
        AppSettings settings,
        bool mosaic = false,
        CancellationToken ct = default)
    {
        if (inputFiles.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No input files provided for conversion.[/]");
            return;
        }

        var absOutputDir = Path.GetFullPath(settings.OutputDir);
        Directory.CreateDirectory(absOutputDir);

        if (mosaic)
        {
            await ConvertMosaicAsync(inputFiles, outputPmTilesName, absOutputDir, ct);
        }
        else
        {
            foreach (var file in inputFiles)
            {
                var outName = Path.GetFileNameWithoutExtension(file) + ".pmtiles";
                await ConvertSingleAsync(file, outName, absOutputDir, ct);
            }
        }
    }

    private static async Task ConvertSingleAsync(
        string inputFile,
        string outputFileName,
        string absOutputDir,
        CancellationToken ct)
    {
        var absInput = Path.GetFullPath(inputFile);
        var inputDir = Path.GetDirectoryName(absInput)!;
        var fileName = Path.GetFileName(absInput);

        var outFile = Path.Combine(absOutputDir, outputFileName);
        AnsiConsole.MarkupLine($"[cyan]Converting[/] [yellow]{fileName}[/] -> [bold]{outputFileName}[/]...");

        var bash = $$"""
set -e
echo "  [$(date +%T)] Warping {{fileName}} to Web Mercator (EPSG:3857)..."
gdalwarp -t_srs EPSG:3857 -r bilinear -multi \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 \
    -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
    "/in/{{fileName}}" /tmp/warped.tif

echo "  [$(date +%T)] Packaging into MBTiles raster archive..."
gdal_translate -of MBTiles \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    /tmp/warped.tif /tmp/warped.mbtiles
rm -f /tmp/warped.tif

echo "  [$(date +%T)] Generating pyramid overviews..."
gdaladdo --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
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
            AnsiConsole.MarkupLine($"[green]✓ Converted {outputFileName} in {sw.Elapsed:mm\\:ss}[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]✗ Conversion failed for {fileName} (Exit code: {res.ExitCode})[/]");
        }
    }

    private static async Task ConvertMosaicAsync(
        List<string> inputFiles,
        string outputFileName,
        string absOutputDir,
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
            AnsiConsole.MarkupLine($"[cyan]Mosaicing and converting [bold]{inputFiles.Count}[/] map sheets -> [bold]{outputFileName}[/]...[/]");

            var fileList = string.Join(" ", inputFiles.Select(f => $"/in/{Path.GetFileName(f)}"));

            var bash = $$"""
set -e
echo "  [$(date +%T)] Building Virtual Raster Mosaic (VRT)..."
gdalbuildvrt /tmp/mosaic.vrt {{fileList}}

echo "  [$(date +%T)] Warping Mosaic to Web Mercator (EPSG:3857)..."
gdalwarp -t_srs EPSG:3857 -r bilinear -multi \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 \
    -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
    /tmp/mosaic.vrt /tmp/warped.tif
rm -f /tmp/mosaic.vrt

echo "  [$(date +%T)] Packaging into MBTiles raster archive..."
gdal_translate -of MBTiles \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    /tmp/warped.tif /tmp/warped.mbtiles
rm -f /tmp/warped.tif

echo "  [$(date +%T)] Generating pyramid overviews..."
gdaladdo --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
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
                AnsiConsole.MarkupLine($"[green]✓ Mosaic generated successfully in {sw.Elapsed:mm\\:ss}:[/] [bold]{outputFileName}[/]");
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✗ Mosaic conversion failed (Exit code: {res.ExitCode})[/]");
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
