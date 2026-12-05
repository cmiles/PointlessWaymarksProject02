using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public static partial class UsgsQuadService
{
    public const double MaxSelectionAreaSqDeg = 1.0;

    private const string TnmProductsEndpoint = "https://tnmaccess.nationalmap.gov/api/v1/products";
    private const string GdalImage = "ghcr.io/osgeo/gdal:alpine-normal-latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    [GeneratedRegex(@"\b(18\d{2}|19\d{2}|20\d{2})\b")]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"1:(\d[\d,]*)", RegexOptions.IgnoreCase)]
    private static partial Regex ScaleRegex();

    [GeneratedRegex(@"^USGS\s+1:\d[\d,]*-scale\s+Quadrangle\s+for\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ScalePrefixRegex();

    public static string FormatScaleLabel(int scaleDenominator) =>
        $"1:{scaleDenominator.ToString("N0", CultureInfo.InvariantCulture)}";

    public static async Task<List<UsgsScaleGroup>> QueryMapsGroupedByScaleAsync(BoundingBox bbox, CancellationToken ct = default)
    {
        var allQuads = await QueryQuadsAsync(bbox, ct);
        if (allQuads.Count == 0) return [];

        return allQuads
            .GroupBy(q => q.ScaleDenominator)
            .OrderBy(g => g.Key) // Most detailed (smallest denominator, e.g. 24,000) to least detailed (largest, e.g. 250,000)
            .Select(g =>
            {
                var scaleQuads = g.ToList();
                var topYears = GetTopCommonYears(scaleQuads, count: 10);
                var extentLabel = scaleQuads
                    .Select(q => q.Extent)
                    .Where(ext => !string.IsNullOrWhiteSpace(ext))
                    .GroupBy(ext => ext, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(eg => eg.Count())
                    .Select(eg => eg.Key)
                    .FirstOrDefault() ?? DefaultExtentForScale(g.Key);

                return new UsgsScaleGroup(
                    ScaleDenominator: g.Key,
                    ScaleLabel: FormatScaleLabel(g.Key),
                    ExtentLabel: extentLabel,
                    Quads: scaleQuads,
                    TopYears: topYears);
            })
            .Where(sg => sg.TopYears.Count > 0)
            .ToList();
    }

    public static async Task<List<UsgsQuadCell>> QueryQuadsAsync(BoundingBox bbox, CancellationToken ct = default)
    {
        var htmcTask = QueryDatasetAsync("Historical Topographic Maps", bbox, ct);
        var usTopoTask = QueryDatasetAsync("US Topo", bbox, ct);

        await Task.WhenAll(htmcTask, usTopoTask);

        var allEditions = new List<UsgsQuadEdition>(htmcTask.Result.Count + usTopoTask.Result.Count);
        allEditions.AddRange(htmcTask.Result);
        allEditions.AddRange(usTopoTask.Result);

        var cellsByKey = new Dictionary<string, UsgsQuadCell>(StringComparer.Ordinal);

        foreach (var edition in allEditions)
        {
            if (!cellsByKey.TryGetValue(edition.CellKey, out var cell))
            {
                cell = new UsgsQuadCell
                {
                    CellKey = edition.CellKey,
                    DisplayName = edition.QuadName,
                    ScaleDenominator = edition.ScaleDenominator,
                    Extent = edition.Extent,
                    MinLon = edition.MinLon,
                    MinLat = edition.MinLat,
                    MaxLon = edition.MaxLon,
                    MaxLat = edition.MaxLat
                };
                cellsByKey[edition.CellKey] = cell;
            }

            // Keep one best edition per (quad cell, year), preferring GeoTIFF over GeoPDF and larger/newer scans
            var existingIdx = cell.Editions.FindIndex(e => e.Year == edition.Year);
            if (existingIdx < 0)
            {
                cell.Editions.Add(edition);
            }
            else
            {
                var existing = cell.Editions[existingIdx];
                if (IsBetterSameYearEdition(edition, existing))
                {
                    cell.Editions[existingIdx] = edition;
                }
            }
        }

        foreach (var cell in cellsByKey.Values)
        {
            cell.Editions.Sort((a, b) => a.Year.CompareTo(b.Year));
            var preferredName = cell.Editions
                .OrderByDescending(e => e.Year)
                .ThenByDescending(e => e.QuadName.Length)
                .Select(e => e.QuadName)
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

            if (!string.IsNullOrWhiteSpace(preferredName))
            {
                cell.DisplayName = preferredName;
            }
        }

        return cellsByKey.Values
            .OrderByDescending(c => c.MaxLat)
            .ThenBy(c => c.MinLon)
            .ToList();
    }

    private static bool IsBetterSameYearEdition(UsgsQuadEdition candidate, UsgsQuadEdition existing)
    {
        if (candidate.IsGeoTiff != existing.IsGeoTiff)
            return candidate.IsGeoTiff;
        if (candidate.MapDate != existing.MapDate)
            return candidate.MapDate > existing.MapDate;
        return candidate.SizeInBytes > existing.SizeInBytes;
    }

    private static async Task<List<UsgsQuadEdition>> QueryDatasetAsync(
        string dataset,
        BoundingBox bbox,
        CancellationToken ct)
    {
        var results = new List<UsgsQuadEdition>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        const int pageSize = 500;
        int offset = 0;

        string bboxStr = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F5},{1:F5},{2:F5},{3:F5}",
            bbox.MinLon, bbox.MinLat, bbox.MaxLon, bbox.MaxLat);

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var url = $"{TnmProductsEndpoint}" +
                      $"?datasets={Uri.EscapeDataString(dataset)}" +
                      $"&bbox={Uri.EscapeDataString(bboxStr)}" +
                      $"&max={pageSize}&offset={offset}&outputFormat=JSON";

            using var response = await Http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            int total = root.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out var t) ? t : 0;
            if (!root.TryGetProperty("items", out var itemsProp) || itemsProp.ValueKind != JsonValueKind.Array)
                break;

            int pageCount = 0;
            int addedOnPage = 0;

            foreach (var item in itemsProp.EnumerateArray())
            {
                pageCount++;
                var parsed = ParseEditionItem(item, dataset, bbox);
                if (parsed == null) continue;

                var dedupKey = !string.IsNullOrEmpty(parsed.SourceId) ? parsed.SourceId : parsed.DownloadUrl;
                if (seenIds.Add(dedupKey))
                {
                    results.Add(parsed);
                    addedOnPage++;
                }
            }

            if (pageCount == 0 || offset + pageCount >= total || addedOnPage == 0)
                break;

            offset += pageCount;
        }

        return results;
    }

    private static UsgsQuadEdition? ParseEditionItem(JsonElement item, string dataset, BoundingBox selectionBbox)
    {
        string title = GetString(item, "title") ?? "";
        string sourceId = GetString(item, "sourceId") ?? "";
        string extent = (GetString(item, "extent") ?? "").Trim();

        if (!item.TryGetProperty("boundingBox", out var bbProp) || bbProp.ValueKind != JsonValueKind.Object)
            return null;

        if (!TryGetDouble(bbProp, "minX", out double minLon) ||
            !TryGetDouble(bbProp, "minY", out double minLat) ||
            !TryGetDouble(bbProp, "maxX", out double maxLon) ||
            !TryGetDouble(bbProp, "maxY", out double maxLat))
        {
            return null;
        }

        if (maxLon <= minLon || maxLat <= minLat)
            return null;

        // Require strict interior overlap with user's selection rectangle (exclude quads only touching an outer edge)
        if (maxLon <= selectionBbox.MinLon + 1e-4 ||
            minLon >= selectionBbox.MaxLon - 1e-4 ||
            maxLat <= selectionBbox.MinLat + 1e-4 ||
            minLat >= selectionBbox.MaxLat - 1e-4)
        {
            return null;
        }

        // Guard against corrupt or continental bboxes (> 1x3 degree sheet plus margin)
        if ((maxLon - minLon) > 4.5 || (maxLat - minLat) > 2.5)
            return null;

        int scaleDenominator = ExtractScaleDenominator(title, extent);
        if (scaleDenominator <= 0)
            return null;

        if (string.IsNullOrWhiteSpace(extent))
        {
            extent = DefaultExtentForScale(scaleDenominator);
        }

        var (downloadUrl, isGeoTiff) = ExtractBestDownloadUrl(item);
        if (string.IsNullOrWhiteSpace(downloadUrl))
            return null;

        var (mapDate, year) = ExtractDateAndYear(item, title, downloadUrl);
        if (year < 1880 || year > DateTime.UtcNow.Year + 1)
            return null;

        long sizeBytes = item.TryGetProperty("sizeInBytes", out var szProp) && szProp.TryGetInt64(out var sz) ? sz : 0;
        string quadName = CleanQuadTitle(title, year);
        string cellKey = string.Format(
            CultureInfo.InvariantCulture,
            "{0}_{1:F3}_{2:F3}_{3:F3}_{4:F3}",
            scaleDenominator,
            Math.Round(minLon, 3),
            Math.Round(minLat, 3),
            Math.Round(maxLon, 3),
            Math.Round(maxLat, 3));

        return new UsgsQuadEdition(
            SourceId: sourceId,
            QuadName: quadName,
            CellKey: cellKey,
            ScaleDenominator: scaleDenominator,
            Extent: extent,
            MinLon: minLon,
            MinLat: minLat,
            MaxLon: maxLon,
            MaxLat: maxLat,
            MapDate: mapDate,
            Year: year,
            DownloadUrl: downloadUrl,
            IsGeoTiff: isGeoTiff,
            Dataset: dataset,
            SizeInBytes: sizeBytes);
    }

    private static int ExtractScaleDenominator(string title, string extent)
    {
        var match = ScaleRegex().Match(title);
        if (match.Success)
        {
            var digits = match.Groups[1].Value.Replace(",", "", StringComparison.Ordinal);
            if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedScale) &&
                parsedScale >= 1000 && parsedScale <= 5_000_000)
            {
                return parsedScale;
            }
        }

        if (extent.Contains("7.5 x 7.5", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("7.5-minute", StringComparison.OrdinalIgnoreCase))
        {
            return title.Contains(", AK", StringComparison.OrdinalIgnoreCase) ? 25000 : 24000;
        }

        if (extent.Contains("7.5 x 15", StringComparison.OrdinalIgnoreCase)) return 25000;
        if (extent.Contains("15 x 15", StringComparison.OrdinalIgnoreCase)) return 62500;
        if (extent.Contains("30 x 60", StringComparison.OrdinalIgnoreCase)) return 100000;
        if (extent.Contains("30 x 30", StringComparison.OrdinalIgnoreCase)) return 125000;
        if (extent.Contains("1 x 2", StringComparison.OrdinalIgnoreCase) ||
            extent.Contains("1 x 3", StringComparison.OrdinalIgnoreCase)) return 250000;

        return 0;
    }

    private static string DefaultExtentForScale(int scaleDenominator) => scaleDenominator switch
    {
        24000 => "7.5 x 7.5 minute",
        25000 => "7.5 x 15 minute",
        48000 => "15 x 15 minute",
        62500 or 63360 => "15 x 15 minute",
        100000 => "30 x 60 minute",
        125000 => "30 x 30 minute",
        250000 => "1 x 2 degree",
        _ => "Quadrangle"
    };

    private static (string? Url, bool IsGeoTiff) ExtractBestDownloadUrl(JsonElement item)
    {
        if (item.TryGetProperty("urls", out var urlsProp) && urlsProp.ValueKind == JsonValueKind.Object)
        {
            string? pdfUrl = null;

            foreach (var prop in urlsProp.EnumerateObject())
            {
                var val = prop.Value.GetString();
                if (string.IsNullOrWhiteSpace(val)) continue;

                if (prop.Name.Contains("GeoTIFF", StringComparison.OrdinalIgnoreCase) ||
                    prop.Name.Contains("TIFF", StringComparison.OrdinalIgnoreCase))
                {
                    return (val, true);
                }

                if (prop.Name.Contains("PDF", StringComparison.OrdinalIgnoreCase))
                {
                    pdfUrl ??= val;
                }
            }

            if (!string.IsNullOrWhiteSpace(pdfUrl))
            {
                return (pdfUrl, false);
            }
        }

        var fallback = GetString(item, "downloadURL");
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            bool isTif = fallback.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) ||
                         fallback.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase);
            return (fallback, isTif);
        }

        return (null, false);
    }

    private static (DateTime MapDate, int Year) ExtractDateAndYear(JsonElement item, string title, string url)
    {
        string? pubDateStr = GetString(item, "publicationDate");
        if (!string.IsNullOrWhiteSpace(pubDateStr) &&
            DateTime.TryParse(pubDateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedDate))
        {
            return (parsedDate, parsedDate.Year);
        }

        var titleMatch = YearRegex().Match(title);
        if (titleMatch.Success && int.TryParse(titleMatch.Value, out int titleYear))
        {
            return (new DateTime(titleYear, 1, 1), titleYear);
        }

        var urlMatch = YearRegex().Match(Path.GetFileName(url));
        if (urlMatch.Success && int.TryParse(urlMatch.Value, out int urlYear))
        {
            return (new DateTime(urlYear, 1, 1), urlYear);
        }

        return (DateTime.MinValue, 0);
    }

    private static string CleanQuadTitle(string title, int year)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Unknown Quad";

        string cleaned = ScalePrefixRegex().Replace(title.Trim(), "").Trim();
        string[] prefixes =
        [
            "USGS US Topo 7.5-minute map for ",
            "US Topo 7.5-minute map for ",
            "USGS 7.5-minute map for "
        ];

        foreach (var p in prefixes)
        {
            if (cleaned.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[p.Length..].Trim();
                break;
            }
        }

        if (year > 0 && cleaned.EndsWith($" {year}", StringComparison.Ordinal))
        {
            cleaned = cleaned[..^($" {year}".Length)].Trim();
        }

        return cleaned;
    }

    public static List<UsgsYearFrequency> GetTopCommonYears(IReadOnlyList<UsgsQuadCell> quads, int count = 10)
    {
        if (quads.Count == 0) return [];

        var countsByYear = new Dictionary<int, (int QuadCount, int GeoTiffCount)>();

        foreach (var quad in quads)
        {
            foreach (var edition in quad.Editions)
            {
                countsByYear.TryGetValue(edition.Year, out var cur);
                countsByYear[edition.Year] = (
                    cur.QuadCount + 1,
                    cur.GeoTiffCount + (edition.IsGeoTiff ? 1 : 0));
            }
        }

        var frequencies = new List<UsgsYearFrequency>(countsByYear.Count);
        foreach (var (year, stats) in countsByYear)
        {
            double avgGap = quads.Average(q =>
            {
                var closest = q.FindClosestEdition(year);
                return closest != null ? Math.Abs(closest.Year - year) : 0.0;
            });

            frequencies.Add(new UsgsYearFrequency(
                Year: year,
                ExactQuadCount: stats.QuadCount,
                TotalQuadsInArea: quads.Count,
                GeoTiffCount: stats.GeoTiffCount,
                AverageYearGap: avgGap));
        }

        return frequencies
            .OrderByDescending(f => f.ExactQuadCount)
            .ThenBy(f => f.AverageYearGap)
            .ThenByDescending(f => f.Year)
            .Take(count)
            .OrderByDescending(f => f.Year)
            .ToList();
    }

    public static async Task<string> DownloadQuadEditionAsync(
        UsgsQuadCell quad,
        UsgsQuadEdition edition,
        string destinationDir,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(destinationDir);

        string safeName = SanitizeFileName(quad.DisplayName);
        string ext = edition.IsGeoTiff ? ".tif" : ".pdf";
        string shortId = !string.IsNullOrEmpty(edition.SourceId)
            ? SanitizeFileName(edition.SourceId.Length > 8 ? edition.SourceId[^8..] : edition.SourceId)
            : SanitizeFileName(Path.GetFileNameWithoutExtension(edition.DownloadUrl));

        string fileName = $"{safeName}_{edition.Year}_{shortId}{ext}";
        string destPath = Path.Combine(destinationDir, fileName);

        if (File.Exists(destPath) && new FileInfo(destPath).Length > 1000)
        {
            AnsiConsole.MarkupLine($"[grey]  Using cached file:[/] {Markup.Escape(fileName)}");
            return destPath;
        }

        AnsiConsole.MarkupLine($"[cyan]  Downloading ({edition.FormatLabel}, {edition.Year}):[/] {Markup.Escape(fileName)}...");
        await ResilientDownloader.DownloadFileAsync(
            edition.DownloadUrl,
            destPath,
            expectedSha1: null,
            cancellationToken: ct);

        AnsiConsole.MarkupLine($"[green]  ✓ Saved:[/] {Markup.Escape(fileName)}");
        return destPath;
    }

    public static async Task<bool> AssembleCollarlessPmTilesAsync(
        IReadOnlyList<(UsgsQuadCell Quad, UsgsQuadEdition Edition, string LocalFilePath)> sheets,
        string outputPmTilesName,
        AppSettings settings,
        int maxZoom = 16,
        CancellationToken ct = default)
    {
        if (sheets.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No downloaded quad sheets to assemble.[/]");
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

        var absOutputDir = Path.IsPathRooted(outputPmTilesName)
            ? Path.GetDirectoryName(Path.GetFullPath(outputPmTilesName))!
            : Path.GetFullPath(settings.OutputDir);
        var outputFileName = Path.GetFileName(outputPmTilesName);
        Directory.CreateDirectory(absOutputDir);

        var firstDir = Path.GetDirectoryName(Path.GetFullPath(sheets[0].LocalFilePath))!;
        bool allInSameDir = sheets.All(s =>
            Path.GetDirectoryName(Path.GetFullPath(s.LocalFilePath))!
                .Equals(firstDir, StringComparison.OrdinalIgnoreCase));

        string mountDir = firstDir;
        string? tempStaging = null;
        if (!allInSameDir)
        {
            tempStaging = Path.Combine(Path.GetTempPath(), $"PwMapLayers_UsgsTopo_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempStaging);
            mountDir = tempStaging;
            foreach (var s in sheets)
            {
                var dest = Path.Combine(tempStaging, Path.GetFileName(s.LocalFilePath));
                File.Copy(s.LocalFilePath, dest, true);
            }
        }

        try
        {
            var outFile = Path.Combine(absOutputDir, outputFileName);
            var tileName = Path.GetFileNameWithoutExtension(outputFileName);
            var pdfDpi = maxZoom >= 17 ? 300 : 250;

            double targetRes = 40075016.68557849 / (256.0 * Math.Pow(2, maxZoom));
            string resStr = targetRes.ToString("F6", CultureInfo.InvariantCulture);

            // Build tab-separated sheet manifest with exact neatline polygons for collar removal
            var manifestLines = new List<string>(sheets.Count);
            foreach (var (_, edition, localPath) in sheets)
            {
                string fileName = Path.GetFileName(localPath);
                string neatlineWkt = BuildNeatlineWkt(edition.MinLon, edition.MinLat, edition.MaxLon, edition.MaxLat, stepsPerEdge: 24);
                manifestLines.Add($"/in/{fileName}\t{neatlineWkt}");
            }

            var manifestB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", manifestLines) + "\n"));

            var bash = $$"""
set -e
echo "{{manifestB64}}" | base64 -d > /tmp/sheets_manifest.tsv
mkdir -p /tmp/sheets

idx=0
while IFS=$'\t' read -r RAW_SRC NEATLINE_WKT; do
    [ -z "$RAW_SRC" ] && continue
    idx=$((idx + 1))
    BASE_NAME=$(basename "$RAW_SRC")
    echo "  [$(date +%T)] Removing collar & warping sheet $idx: $BASE_NAME..."

    SRC="$RAW_SRC"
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
        echo "ERROR: $SRC has no geospatial coordinate system (not a GeoPDF/GeoTIFF)." >&2
        exit 1
    fi

    # Match neatline polygon datum to the sheet's native horizontal datum so collar crop aligns cleanly
    NEATLINE_SRS="EPSG:4326"
    if echo "$INFO" | grep -qiE "NAD27|North American Datum 1927|Clarke 1866"; then
        NEATLINE_SRS="EPSG:4267"
    elif echo "$INFO" | grep -qiE "NAD83|North American Datum 1983|GRS 1980"; then
        NEATLINE_SRS="EPSG:4269"
    fi

    if echo "$INFO" | grep -q "ColorInterp=Palette"; then
        echo "  [$(date +%T)] Paletted raster -> expanding to 32-bit RGBA..."
        gdal_translate -of VRT -expand rgba --config GDAL_PDF_DPI {{pdfDpi}} "$SRC" /tmp/sheet_src.vrt
        WARP_SRC="/tmp/sheet_src.vrt"
        DSTALPHA_OPT=""
    elif echo "$INFO" | grep -q "ColorInterp=Alpha"; then
        WARP_SRC="$SRC"
        DSTALPHA_OPT=""
    else
        WARP_SRC="$SRC"
        DSTALPHA_OPT="-dstalpha"
    fi

    gdalwarp -t_srs EPSG:3857 -tr {{resStr}} {{resStr}} -r bilinear -multi $DSTALPHA_OPT \
        -cutline "$NEATLINE_WKT" -cutline_srs "$NEATLINE_SRS" -crop_to_cutline \
        --config GDAL_NUM_THREADS ALL_CPUS --config GDAL_CACHEMAX 1024 --config GDAL_PDF_DPI {{pdfDpi}} \
        -co COMPRESS=DEFLATE -co TILED=YES -co BIGTIFF=YES \
        "$WARP_SRC" "/tmp/sheets/sheet_${idx}.tif"
    rm -f /tmp/sheet_src.vrt
done < /tmp/sheets_manifest.tsv
rm -f /tmp/sheets_manifest.tsv

echo "  [$(date +%T)] Building seamless collar-free Virtual Raster Mosaic (VRT)..."
gdalbuildvrt /tmp/mosaic.vrt /tmp/sheets/sheet_*.tif

echo "  [$(date +%T)] Packaging mosaic into MBTiles raster archive..."
gdal_translate -of MBTiles -co ZOOM_LEVEL_STRATEGY=LOWER \
    -co "NAME=${TILE_NAME}" -co "DESCRIPTION=${TILE_NAME}" \
    --config GDAL_NUM_THREADS 4 --config GDAL_CACHEMAX 1024 --config SQLITE_SYNCHRONOUS OFF \
    /tmp/mosaic.vrt /tmp/warped.mbtiles
rm -f /tmp/mosaic.vrt
rm -rf /tmp/sheets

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

            var args = new List<string>
            {
                "run", "--rm",
                "--shm-size=2g",
                "-e", "GDAL_PAM_ENABLED=NO",
                "-e", $"OUT_FILE={outputFileName}",
                "-e", $"TILE_NAME={tileName}",
                "-v", $"{mountDir}:/in:ro",
                "-v", $"{absOutputDir}:/out"
            };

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

            AnsiConsole.MarkupLine($"[cyan]Assembling [bold]{sheets.Count}[/] collar-free quad sheet(s) -> [bold]{Markup.Escape(outputFileName)}[/] (Max Zoom: {maxZoom})...[/]");

            int suppressedPdfNotices = 0;
            var sw = Stopwatch.StartNew();
            var res = await DockerRunner.RunContainerAsync(
                [.. args],
                line => AnsiConsole.MarkupLine($"[grey]  {Markup.Escape(line)}[/]"),
                err =>
                {
                    if (err.Contains("insufficient arguments for Marked Content", StringComparison.OrdinalIgnoreCase) ||
                        err.Contains("Couldn't find a font for", StringComparison.OrdinalIgnoreCase) ||
                        err.Contains("Unable to save auxiliary information", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref suppressedPdfNotices);
                        return;
                    }

                    AnsiConsole.MarkupLine($"[yellow]  {Markup.Escape(err)}[/]");
                },
                ct);

            sw.Stop();
            if (suppressedPdfNotices > 0)
            {
                AnsiConsole.MarkupLine($"[grey]  (Suppressed {suppressedPdfNotices} benign Poppler/PDF rendering notice(s))[/]");
            }

            if (res.ExitCode == 0 && File.Exists(outFile))
            {
                AnsiConsole.MarkupLine($"[green]✓ USGS Topo PMTiles assembled in {sw.Elapsed:mm\\:ss}:[/] [bold]{Markup.Escape(outFile)}[/]");
                return true;
            }

            AnsiConsole.MarkupLine($"[red]✗ PMTiles assembly failed (Exit code: {res.ExitCode})[/]");
            return false;
        }
        finally
        {
            if (tempStaging != null && Directory.Exists(tempStaging))
            {
                try { Directory.Delete(tempStaging, true); } catch { }
            }
        }
    }

    private static string BuildNeatlineWkt(double minLon, double minLat, double maxLon, double maxLat, int stepsPerEdge = 16)
    {
        var coords = new List<string>(stepsPerEdge * 4 + 1);

        static string Fmt(double lon, double lat) =>
            string.Format(CultureInfo.InvariantCulture, "{0:F8} {1:F8}", lon, lat);

        // Bottom edge: West -> East
        for (int i = 0; i < stepsPerEdge; i++)
        {
            double t = (double)i / stepsPerEdge;
            coords.Add(Fmt(minLon + (maxLon - minLon) * t, minLat));
        }
        // Right edge: South -> North
        for (int i = 0; i < stepsPerEdge; i++)
        {
            double t = (double)i / stepsPerEdge;
            coords.Add(Fmt(maxLon, minLat + (maxLat - minLat) * t));
        }
        // Top edge: East -> West
        for (int i = 0; i < stepsPerEdge; i++)
        {
            double t = (double)i / stepsPerEdge;
            coords.Add(Fmt(maxLon - (maxLon - minLon) * t, maxLat));
        }
        // Left edge: North -> South
        for (int i = 0; i < stepsPerEdge; i++)
        {
            double t = (double)i / stepsPerEdge;
            coords.Add(Fmt(minLon, maxLat - (maxLat - minLat) * t));
        }
        // Close ring
        coords.Add(Fmt(minLon, minLat));

        return $"POLYGON (({string.Join(", ", coords)}))";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (Array.IndexOf(invalid, c) >= 0 || c == ' ' || c == ',' || c == '\t')
                sb.Append('_');
            else
                sb.Append(c);
        }
        return Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool TryGetDouble(JsonElement obj, string name, out double value)
    {
        value = 0;
        if (!obj.TryGetProperty(name, out var prop)) return false;
        return prop.TryGetDouble(out value);
    }
}
