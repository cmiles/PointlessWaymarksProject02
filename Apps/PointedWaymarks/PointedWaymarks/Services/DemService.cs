using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using PointedWaymarks.Models;

namespace PointedWaymarks.Services;

/// <summary>
/// Service that coordinates loading, caching, and querying Viewfinderpanoramas HGT DEM tiles
/// and companion .peaks.json summit gazetteer files both from a local directory (for Photino desktop)
/// and from the remote DEM server.
/// </summary>
public static class DemService
{
    /// <summary>
    /// Base URL for downloading DEM tiles and companion .peaks.json files. Default: https://software.pointlesswaymarks.com/dem
    /// </summary>
    public static string DemBaseUrl { get; set; } = "https://software.pointlesswaymarks.com/dem";

    private static readonly ConcurrentDictionary<string, HgtTile> _tileCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, List<DemPeakRecord>> _peaksCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, bool> _peaksPendingOrFailed =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient _httpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        try
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PointedHorizons/1.0 (Windows; Android; OpenSilver)");
        }
        catch { }
        return client;
    }

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Resolves the local DEM directory path (configured or default).
    /// </summary>
    public static string GetLocalCacheDirectory()
    {
        try
        {
            return OfflineDataService.DemDirectory;
        }
        catch
        {
            return "DEM";
        }
    }

    /// <summary>
    /// Registers a tile directly into the in-memory cache.
    /// </summary>
    public static void RegisterTile(string tileKey, HgtTile tile)
    {
        if (!string.IsNullOrEmpty(tileKey))
        {
            _tileCache[tileKey] = tile;
        }
    }

    /// <summary>
    /// Checks if a tile is already loaded in memory.
    /// </summary>
    public static bool IsTileLoaded(string tileKey) => _tileCache.ContainsKey(tileKey);

    /// <summary>
    /// Clears the in-memory tile and peaks caches.
    /// </summary>
    public static void ClearMemoryCache()
    {
        _tileCache.Clear();
        _peaksCache.Clear();
        _peaksPendingOrFailed.Clear();
    }

    /// <summary>
    /// Retrieves an HgtTile by key (e.g. "N32W111"), first checking memory cache,
    /// then the local DEM/ directory beside the app, and finally attempting to download from DemBaseUrl.
    /// Returns null if the tile cannot be found or downloaded.
    /// </summary>
    public static async Task<HgtTile?> GetOrLoadTileAsync(string tileKey, IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(tileKey)) return null;

        tileKey = tileKey.Trim().ToUpperInvariant();

        // 1. In-memory cache
        if (_tileCache.TryGetValue(tileKey, out var cached))
        {
            return cached;
        }

        // 2. Check local DEM directory (.hgt, .zip, etc.)
        var localFilePath = OfflineDataService.FindLocalDemFile(tileKey);
        if (!string.IsNullOrEmpty(localFilePath) && File.Exists(localFilePath))
        {
            try
            {
                progress?.Report($"Loading local DEM tile {tileKey}...");
                var fileBytes = await File.ReadAllBytesAsync(localFilePath);
                var hgtBytes = HgtTile.ExtractHgtBytes(fileBytes, tileKey);
                var tile = new HgtTile(hgtBytes, tileKey);
                _tileCache[tileKey] = tile;
                return tile;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[DemService] Error loading local tile {localFilePath}: {ex.Message}");
            }
        }

        // 3. Retrieve from remote DEM server (DemBaseUrl)
        var baseUrl = DemBaseUrl.TrimEnd('/');
        string[] remoteUrls =
        [
            $"{baseUrl}/{tileKey}.hgt",
            $"{baseUrl}/{tileKey}.zip",
            $"{baseUrl}/{tileKey}.hgt.zip"
        ];

        foreach (var url in remoteUrls)
        {
            try
            {
                progress?.Report($"Downloading DEM tile {tileKey}...");
                using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (response.IsSuccessStatusCode)
                {
                    var downloadedBytes = await response.Content.ReadAsByteArrayAsync();
                    var hgtBytes = HgtTile.ExtractHgtBytes(downloadedBytes, tileKey);
                    var tile = new HgtTile(hgtBytes, tileKey);
                    _tileCache[tileKey] = tile;

                    // Automatically cache downloaded DEMs to local folder
                    _ = OfflineDataService.SaveDownloadedDemAsync(tileKey, hgtBytes);

                    return tile;
                }
            }
            catch
            {
                // Try next URL extension
            }
        }

        return null;
    }

    /// <summary>
    /// Calculates all 1x1 degree tile keys required for a given bounding box.
    /// </summary>
    public static List<string> GetTileKeysForBox(double minLat, double minLon, double maxLat, double maxLon)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var startLat = (int)Math.Floor(minLat);
        var endLat = (int)Math.Floor(maxLat);
        var startLon = (int)Math.Floor(minLon);
        var endLon = (int)Math.Floor(maxLon);

        for (var lat = startLat; lat <= endLat; lat++)
        {
            for (var lon = startLon; lon <= endLon; lon++)
            {
                keys.Add(HgtTile.GetTileKey(lat, lon));
            }
        }

        return [.. keys.OrderBy(k => k)];
    }

    /// <summary>
    /// Calculates tile keys required for an observer location within a radius in kilometers.
    /// </summary>
    public static List<string> GetTileKeysForRadius(double centerLat, double centerLon, double radiusKm)
    {
        var latSpan = radiusKm / 111.0;
        var lonSpan = radiusKm / (111.0 * Math.Max(0.1, Math.Cos(centerLat * Math.PI / 180.0)));

        return GetTileKeysForBox(
            centerLat - latSpan,
            centerLon - lonSpan,
            centerLat + latSpan,
            centerLon + lonSpan
        );
    }

    /// <summary>
    /// Calculates all 1x1 degree tile keys along a ray defined by an origin, bearing, and distance in km.
    /// </summary>
    public static List<string> GetTileKeysAlongRay(double originLat, double originLon, double bearingDeg,
        double distanceKm)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const double R = 6371.0;
        var bRad = bearingDeg * Math.PI / 180.0;
        var latRad = originLat * Math.PI / 180.0;
        var lonRad = originLon * Math.PI / 180.0;
        var sinLat = Math.Sin(latRad);
        var cosLat = Math.Cos(latRad);
        var sinB = Math.Sin(bRad);
        var cosB = Math.Cos(bRad);

        for (double d = 0; d <= distanceKm + 6.0; d += 12.0)
        {
            var dClamped = Math.Min(d, distanceKm);
            var dByR = dClamped / R;
            var sinD = Math.Sin(dByR);
            var cosD = Math.Cos(dByR);

            var lat2 = Math.Asin(sinLat * cosD + cosLat * sinD * cosB);
            var lon2 = lonRad + Math.Atan2(sinB * sinD * cosLat, cosD - sinLat * Math.Sin(lat2));

            var degLat = lat2 * 180.0 / Math.PI;
            var degLon = lon2 * 180.0 / Math.PI;

            keys.Add(HgtTile.GetTileKey(degLat, degLon));
        }

        return [.. keys.OrderBy(k => k)];
    }

    /// <summary>
    /// Preloads all tiles needed for a radius around observer coordinates.
    /// </summary>
    public static async Task<List<string>> PreloadTilesForRadiusAsync(
        double centerLat, double centerLon, double radiusKm, IProgress<string>? progress = null)
    {
        var keys = GetTileKeysForRadius(centerLat, centerLon, radiusKm);
        var loaded = new List<string>();

        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            progress?.Report($"Fetching DEM tile {i + 1}/{keys.Count} ({key})...");
            var tile = await GetOrLoadTileAsync(key, progress);
            if (tile != null)
            {
                loaded.Add(key);
            }

            // Load companion .peaks.json if available (local first, cached if online, missing = 0 peaks)
            await GetOrLoadPeaksAsync(key, progress);
        }

        return loaded;
    }

    /// <summary>
    /// Checks if companion peaks are already loaded in memory for a given tileKey.
    /// </summary>
    public static bool IsPeaksLoaded(string tileKey) =>
        !string.IsNullOrWhiteSpace(tileKey) && _peaksCache.ContainsKey(tileKey.Trim().ToUpperInvariant());

    /// <summary>
    /// Synchronously retrieves companion DEM peaks if cached in memory or present locally on disk.
    /// Does not block on network requests. Treats missing files as 0 peaks.
    /// </summary>
    public static List<DemPeakRecord> GetOrLoadPeaks(string tileKey)
    {
        if (string.IsNullOrWhiteSpace(tileKey)) return [];
        var cleanKey = tileKey.Trim().ToUpperInvariant();

        if (_peaksCache.TryGetValue(cleanKey, out var cached))
        {
            return cached;
        }

        var localFilePath = OfflineDataService.FindLocalPeaksFile(cleanKey);
        if (!string.IsNullOrEmpty(localFilePath) && File.Exists(localFilePath))
        {
            try
            {
                var json = File.ReadAllText(localFilePath);
                var peaks = ParsePeaksJson(json, cleanKey);
                _peaksCache[cleanKey] = peaks;
                return peaks;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[DemService] Error reading local peaks file '{localFilePath}': {ex.Message}");
            }
        }

        return [];
    }

    /// <summary>
    /// Retrieves companion DEM peaks for a tile key (e.g. "N32W111"), checking in-memory cache first,
    /// then local .peaks.json file beside the .hgt DEM, and finally attempting to download from DemBaseUrl.
    /// Caches downloaded JSON locally. Treats missing files or 404s as 0 peaks (not an error).
    /// </summary>
    public static async Task<List<DemPeakRecord>> GetOrLoadPeaksAsync(string tileKey,
        IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(tileKey)) return [];
        var cleanKey = tileKey.Trim().ToUpperInvariant();

        // 1. In-memory cache
        if (_peaksCache.TryGetValue(cleanKey, out var cached))
        {
            return cached;
        }

        // 2. Check local companion file (.peaks.json beside .hgt)
        var localFilePath = OfflineDataService.FindLocalPeaksFile(cleanKey);
        if (!string.IsNullOrEmpty(localFilePath) && File.Exists(localFilePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(localFilePath);
                var peaks = ParsePeaksJson(json, cleanKey);
                _peaksCache[cleanKey] = peaks;
                return peaks;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[DemService] Error loading local peaks file {localFilePath}: {ex.Message}");
            }
        }

        // 3. Online fetch from remote server if possible
        var baseUrl = DemBaseUrl.TrimEnd('/');
        string[] candidateUrls =
        [
            $"{baseUrl}/{cleanKey}.peaks.json",
            $"{baseUrl}/{cleanKey}.hgt.peaks.json",
            $"{baseUrl}/{cleanKey}.points.json"
        ];

        foreach (var url in candidateUrls)
        {
            try
            {
                progress?.Report($"Fetching companion peaks for {cleanKey}...");
                using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    var peaks = ParsePeaksJson(json, cleanKey);
                    _peaksCache[cleanKey] = peaks;

                    // Automatically cache downloaded peaks JSON to local folder beside .hgt
                    await OfflineDataService.SaveDownloadedPeaksAsync(cleanKey, json);

                    return peaks;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DemService] Remote peaks download failed for {url}: {ex.Message}");
            }
        }

        // 4. Missing file or network failure (e.g. 404 while server upload is in progress) is treated as 0 peaks, NOT an error
        var emptyList = new List<DemPeakRecord>();
        _peaksCache[cleanKey] = emptyList;
        _peaksPendingOrFailed[cleanKey] = true;
        return emptyList;
    }

    /// <summary>
    /// Retrieves all loaded companion peaks across a set of tile keys (loading locally if not in memory).
    /// </summary>
    public static List<DemPeakRecord> GetLoadedPeaksForTiles(IEnumerable<string> tileKeys)
    {
        var result = new List<DemPeakRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var key in tileKeys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var peaks = GetOrLoadPeaks(key);
            foreach (var p in peaks)
            {
                if (!string.IsNullOrWhiteSpace(p.Name))
                {
                    // Deduplicate identical peak name & coordinates across tile boundaries
                    var dedupKey = $"{p.Name}_{Math.Round(p.Lat, 3)}_{Math.Round(p.Lon, 3)}";
                    if (seen.Add(dedupKey))
                    {
                        result.Add(p);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Retrieves all peaks loaded in the in-memory cache across all tiles.
    /// </summary>
    public static List<DemPeakRecord> GetAllLoadedPeaks()
    {
        var all = new List<DemPeakRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var list in _peaksCache.Values)
        {
            foreach (var p in list)
            {
                if (!string.IsNullOrWhiteSpace(p.Name))
                {
                    var dedupKey = $"{p.Name}_{Math.Round(p.Lat, 3)}_{Math.Round(p.Lon, 3)}";
                    if (seen.Add(dedupKey))
                    {
                        all.Add(p);
                    }
                }
            }
        }

        return all;
    }

    public static List<DemPeakRecord> ParsePeaksJson(string json, string tileKey)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        try
        {
            // 1. Standard wrapper object: { "peaks": [...] } or { "points": [...] }
            var doc = JsonSerializer.Deserialize<DemTilePeaks>(json, _jsonOptions);
            var list = doc?.Peaks;
            if (list == null || list.Count == 0)
            {
                list = doc?.Points;
            }

            if (list is { Count: > 0 })
            {
                return [.. list.Where(p => !string.IsNullOrWhiteSpace(p.Name))];
            }

            // 2. Direct array: [ { "name": ... }, ... ]
            var array = JsonSerializer.Deserialize<List<DemPeakRecord>>(json, _jsonOptions);
            if (array is { Count: > 0 })
            {
                return [.. array.Where(p => !string.IsNullOrWhiteSpace(p.Name))];
            }

            // 3. Dynamic JsonDocument inspection: locate array of points regardless of casing or schema
            using var jsonDoc = JsonDocument.Parse(json);
            var root = jsonDoc.RootElement;
            JsonElement targetArray = default;
            var found = false;

            if (root.ValueKind == JsonValueKind.Array)
            {
                targetArray = root;
                found = true;
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array &&
                        (prop.NameEquals("peaks") || prop.NameEquals("points") ||
                         prop.Name.Equals("peaks", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("points", StringComparison.OrdinalIgnoreCase)))
                    {
                        targetArray = prop.Value;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    foreach (var prop in root.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Array)
                        {
                            targetArray = prop.Value;
                            found = true;
                            break;
                        }
                    }
                }
            }

            if (found && targetArray.ValueKind == JsonValueKind.Array)
            {
                var result = new List<DemPeakRecord>();
                foreach (var item in targetArray.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;

                    var name = "";
                    foreach (var prop in item.EnumerateObject())
                    {
                        if (prop.Name.Equals("name", StringComparison.OrdinalIgnoreCase) ||
                            prop.Name.Equals("title", StringComparison.OrdinalIgnoreCase))
                        {
                            name = prop.Value.GetString() ?? "";
                            break;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(name)) continue;

                    double lat = 0, lon = 0, ele = 0;
                    foreach (var prop in item.EnumerateObject())
                    {
                        if (prop.Name.Equals("lat", StringComparison.OrdinalIgnoreCase) ||
                            prop.Name.Equals("latitude", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prop.Value.TryGetDouble(out var v)) lat = v;
                            else if (prop.Value.ValueKind == JsonValueKind.String &&
                                     double.TryParse(prop.Value.GetString(), System.Globalization.NumberStyles.Any,
                                         System.Globalization.CultureInfo.InvariantCulture, out var sv)) lat = sv;
                        }
                        else if (prop.Name.Equals("lon", StringComparison.OrdinalIgnoreCase) ||
                                 prop.Name.Equals("longitude", StringComparison.OrdinalIgnoreCase) ||
                                 prop.Name.Equals("lng", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prop.Value.TryGetDouble(out var v)) lon = v;
                            else if (prop.Value.ValueKind == JsonValueKind.String &&
                                     double.TryParse(prop.Value.GetString(), System.Globalization.NumberStyles.Any,
                                         System.Globalization.CultureInfo.InvariantCulture, out var sv)) lon = sv;
                        }
                        else if (prop.Name.Equals("ele", StringComparison.OrdinalIgnoreCase) ||
                                 prop.Name.Equals("elevation", StringComparison.OrdinalIgnoreCase) ||
                                 prop.Name.Equals("alt", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prop.Value.TryGetDouble(out var v)) ele = v;
                            else if (prop.Value.ValueKind == JsonValueKind.String &&
                                     double.TryParse(prop.Value.GetString(), System.Globalization.NumberStyles.Any,
                                         System.Globalization.CultureInfo.InvariantCulture, out var sv)) ele = sv;
                        }
                    }

                    result.Add(new DemPeakRecord
                    {
                        Name = name,
                        Lat = lat,
                        Lon = lon,
                        Ele = ele
                    });
                }

                if (result.Count > 0)
                {
                    return result;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[DemService] Error parsing peaks JSON for {tileKey}: {ex.Message}");
        }

        return [];
    }

    /// <summary>
    /// Synchronously retrieves interpolated elevation in meters if the corresponding tile is in memory.
    /// Returns null if outside cached tiles or if void.
    /// </summary>
    public static double? GetElevation(double lat, double lon)
    {
        var key = HgtTile.GetTileKey(lat, lon);
        if (_tileCache.TryGetValue(key, out var tile))
        {
            return tile.GetElevation(lat, lon);
        }

        return null;
    }

    /// <summary>
    /// Asynchronously retrieves elevation in meters, downloading the tile if not already cached.
    /// </summary>
    public static async Task<double?> GetElevationAsync(double lat, double lon)
    {
        var key = HgtTile.GetTileKey(lat, lon);
        var tile = await GetOrLoadTileAsync(key);
        return tile?.GetElevation(lat, lon);
    }
}
