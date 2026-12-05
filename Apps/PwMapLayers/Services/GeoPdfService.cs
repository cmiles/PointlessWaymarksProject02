using System.Diagnostics;
using System.Globalization;
using System.Text;
using PwMapLayers.Configuration;
using Spectre.Console;

namespace PwMapLayers.Services;

public class GeoPdfService
{
    private const string GdalImage = "ghcr.io/osgeo/gdal:alpine-normal-latest";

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

        if (!await DockerRunner.ImageExistsAsync(GdalImage, ct))
        {
            if (!await DockerRunner.PullImageAsync(GdalImage, ct))
            {
                AnsiConsole.MarkupLine($"[red]✗ Required Docker image {GdalImage} could not be pulled.[/]");
                return false;
            }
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

    private static string BuildPrepareSourceBash(string rawSrcExpr, int pdfDpi, string vrtPath, string warpSrcVar, string dstAlphaVar)
    {
        return $$"""
SRC="{{rawSrcExpr}}"
INFO=$(gdalinfo --config GDAL_PDF_DPI {{pdfDpi}} "$SRC" 2>&1 || true)

if echo "$INFO" | grep -q "^  SUBDATASET_1_NAME="; then
    FOUND_SUB=""
    while IFS= read -r sub; do
        [ -z "$sub" ] && continue
        SUB_INFO=$(gdalinfo --config GDAL_PDF_DPI {{pdfDpi}} "$sub" 2>&1 || true)
        if echo "$SUB_INFO" | grep -qE "PROJCRS|GEOGCRS|Coordinate System is|GCP\["; then
            FOUND_SUB="$sub"
            INFO="$SUB_INFO"
            break
        fi
    done < <(echo "$INFO" | grep -E "^  SUBDATASET_[0-9]+_NAME=" | cut -d= -f2-)
    if [ -z "$FOUND_SUB" ]; then
        FOUND_SUB=$(echo "$INFO" | grep "^  SUBDATASET_1_NAME=" | head -n1 | cut -d= -f2-)
        INFO=$(gdalinfo --config GDAL_PDF_DPI {{pdfDpi}} "$FOUND_SUB" 2>&1 || true)
    fi
    SRC="$FOUND_SUB"
fi

if ! echo "$INFO" | grep -q "Band 1 "; then
    echo "ERROR: $SRC does not contain readable raster bands." >&2
    echo "$INFO" >&2
    exit 1
fi

if ! echo "$INFO" | grep -qE "PROJCRS|GEOGCRS|Coordinate System is|GCP\["; then
    echo "ERROR: $SRC has no geospatial coordinate system or GCPs (not a GeoPDF/GeoTIFF)." >&2
    exit 1
fi

if echo "$INFO" | grep -q "ColorInterp=Palette"; then
    echo "  [$(date +%T)] Paletted raster detected -> expanding color table to 32-bit RGBA..."
    gdal_translate -of VRT -expand rgba --config GDAL_PDF_DPI {{pdfDpi}} "$SRC" "{{vrtPath}}"
    {{warpSrcVar}}="{{vrtPath}}"
    {{dstAlphaVar}}=""
elif echo "$INFO" | grep -q "ColorInterp=Alpha"; then
    {{warpSrcVar}}="$SRC"
    {{dstAlphaVar}}=""
else
    {{warpSrcVar}}="$SRC"
    {{dstAlphaVar}}="-dstalpha"
fi
""".Replace("\r\n", "\n");
    }

    private static string BuildPackagePmTilesBash(string inputRasterPath)
    {
        return $$"""
echo "  [$(date +%T)] Packaging into MBTiles raster archive..."
gdal_translate -of MBTiles -co ZOOM_LEVEL_STRATEGY=LOWER \
    -co "NAME=${TILE_NAME}" -co "DESCRIPTION=${TILE_NAME}" \
    --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    "{{inputRasterPath}}" /tmp/warped.mbtiles
rm -rf "{{inputRasterPath}}"

echo "  [$(date +%T)] Generating pyramid overviews..."
gdaladdo --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    -r average /tmp/warped.mbtiles 2 4 8 16 32 64

echo "  [$(date +%T)] Writing PMTiles archive..."
gdal_translate -of PMTiles \
    --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 \
    /tmp/warped.mbtiles "/out/${OUT_FILE}"
rm -f /tmp/warped.mbtiles
echo "  [$(date +%T)] -> Saved /out/${OUT_FILE}"
""".Replace("\r\n", "\n");
    }

    private static string[] BuildDockerArgs(
        string mountInDir,
        string absOutputDir,
        string outputFileName,
        string tileName,
        string bash,
        string? inputFileName = null)
    {
        var args = new List<string>
        {
            "run", "--rm",
            "--shm-size=2g",
            "-e", "GDAL_PAM_ENABLED=NO",
            "-e", $"OUT_FILE={outputFileName}",
            "-e", $"TILE_NAME={tileName}",
        };

        if (!string.IsNullOrEmpty(inputFileName))
        {
            args.Add("-e");
            args.Add($"IN_FILE={inputFileName}");
        }

        args.Add("-v");
        args.Add($"{mountInDir}:/in:ro");
        args.Add("-v");
        args.Add($"{absOutputDir}:/out");

        var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrWhiteSpace(fontsDir) && Directory.Exists(fontsDir))
        {
            args.Add("-v");
            args.Add($"{fontsDir}:/usr/share/fonts/windows:ro");
        }

        args.Add(GdalImage);
        args.Add("bash");
        args.Add("-c");
        args.Add(bash);
        return [.. args];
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
        var tileName = Path.GetFileNameWithoutExtension(outputFileName);
        var pdfDpi = maxZoom >= 17 ? 300 : 250;

        var outFile = Path.Combine(absOutputDir, outputFileName);
        AnsiConsole.MarkupLine($"[cyan]Converting[/] [yellow]{Markup.Escape(fileName)}[/] -> [bold]{Markup.Escape(outputFileName)}[/] (Max Zoom: {maxZoom})...");

        double targetRes = 40075016.68557849 / (256.0 * Math.Pow(2, maxZoom));
        string resStr = targetRes.ToString("F6", CultureInfo.InvariantCulture);

        var prepareBash = BuildPrepareSourceBash("/in/${IN_FILE}", pdfDpi, "/tmp/src.vrt", "WARP_SRC", "DSTALPHA_OPT");
        var packageBash = BuildPackagePmTilesBash("/tmp/warped.tif");

        var bash = $$"""
set -e
echo "  [$(date +%T)] Inspecting dataset..."
{{prepareBash}}

echo "  [$(date +%T)] Warping ${IN_FILE} to Web Mercator (EPSG:3857) at Zoom {{maxZoom}} (~{{targetRes:F2}}m/px)..."
gdalwarp -t_srs EPSG:3857 -tr {{resStr}} {{resStr}} -r bilinear -multi $DSTALPHA_OPT \
    --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config GDAL_PDF_DPI {{pdfDpi}} \
    -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
    "$WARP_SRC" /tmp/warped.tif
rm -f /tmp/src.vrt

{{packageBash}}
""".Replace("\r\n", "\n");

        var dockerArgs = BuildDockerArgs(inputDir, absOutputDir, outputFileName, tileName, bash, fileName);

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
        var tileName = Path.GetFileNameWithoutExtension(outputFileName);
        var pdfDpi = maxZoom >= 17 ? 300 : 250;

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

            var prepareBash = BuildPrepareSourceBash("$RAW_SRC", pdfDpi, "/tmp/sheet_src.vrt", "WARP_SRC", "DSTALPHA_OPT");
            var packageBash = BuildPackagePmTilesBash("/tmp/mosaic.vrt");

            var bash = $$"""
set -e
echo "{{fileListB64}}" | base64 -d > /tmp/input_files.txt
mkdir -p /tmp/sheets

idx=0
while IFS= read -r RAW_SRC; do
    [ -z "$RAW_SRC" ] && continue
    idx=$((idx + 1))
    BASE_NAME=$(basename "$RAW_SRC")
    echo "  [$(date +%T)] Preparing sheet $idx: $BASE_NAME..."

{{prepareBash}}

    gdalwarp -t_srs EPSG:3857 -tr {{resStr}} {{resStr}} -r bilinear -multi $DSTALPHA_OPT \
        --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config GDAL_PDF_DPI {{pdfDpi}} \
        -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
        "$WARP_SRC" "/tmp/sheets/sheet_${idx}.tif"
    rm -f /tmp/sheet_src.vrt
done < /tmp/input_files.txt
rm -f /tmp/input_files.txt

echo "  [$(date +%T)] Building Virtual Raster Mosaic (VRT)..."
gdalbuildvrt /tmp/mosaic.vrt /tmp/sheets/sheet_*.tif

{{packageBash}}
rm -rf /tmp/sheets
""".Replace("\r\n", "\n");

            var dockerArgs = BuildDockerArgs(mountDir, absOutputDir, outputFileName, tileName, bash);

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
