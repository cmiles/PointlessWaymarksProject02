using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenSilver;

namespace PointedWaymarks.Services;

/// <summary>
/// Provides unified persistent application settings across Windows (Photino) and Browser platforms.
/// On Windows, settings are stored in local persistent files on disk in the application data directory
/// and mirrored to localStorage. In WebAssembly/Browser, settings use localStorage.
/// </summary>
public static class AppSettingsService
{
    private const string UnitsStorageKey = "pointedwaymarks_units_is_metric";
    private const string GeoNamesUsernameStorageKey = "pointedwaymarks_geonames_username";
    private const string MapTilerApiKeyStorageKey = "pointedwaymarks_maptiler_apikey";
    private const string WeatherOverlayStoragePrefix = "pointedwaymarks_weather_";
    private const string MapViewStateStorageKey = "pointedwaymarks_map_view_state";
    private const string BaseLayerStorageKey = "pointedwaymarks_basemap_style";

    private const string UnitsFilename = "units_is_metric.txt";
    private const string GeoNamesFilename = "geonames_username.txt";
    private const string MapTilerFilename = "maptiler_apikey.txt";
    private const string WeatherOverlaysFilename = "maptiler_weather_overlays.json";
    private const string MapViewStateFilename = "map_view_state.json";
    private const string BaseLayerFilename = "basemap_style.txt";

    private static readonly object _syncLock = new();
    private static MapViewState? _lastSavedMapViewState;

    public static event EventHandler? UnitsChanged;

    #region Units (Feet vs Meters)

    public static bool LoadUnitsIsMetric()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, UnitsFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (bool.TryParse(text, out var b))
                        {
                            return b;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadUnitsIsMetric disk error: {ex.Message}");
            }

            // 2. Fallback to localStorage
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", UnitsStorageKey);
                if (val is string s && bool.TryParse(s, out var b))
                {
                    SaveUnitsIsMetricToDisk(b);
                    return b;
                }
            }
            catch { }

            return false; // Default: Imperial (Feet ft/mi)
        }
    }

    public static void SaveUnitsIsMetric(bool isMetric)
    {
        lock (_syncLock)
        {
            SaveUnitsIsMetricToDisk(isMetric);

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", UnitsStorageKey, isMetric ? "true" : "false");
            }
            catch { }
        }

        UnitsChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void SaveUnitsIsMetricToDisk(bool isMetric)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, UnitsFilename);
                File.WriteAllText(file, isMetric ? "true" : "false");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveUnitsIsMetricToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region GeoNames Username

    public static string? LoadGeoNamesUsername()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, GeoNamesFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadGeoNamesUsername disk error: {ex.Message}");
            }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", GeoNamesUsernameStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var trimmed = s.Trim();
                    SaveGeoNamesUsernameToDisk(trimmed);
                    return trimmed;
                }
            }
            catch { }

            return null;
        }
    }

    public static void SaveGeoNamesUsername(string? username)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(username) ? null : username.Trim();

            SaveGeoNamesUsernameToDisk(trimmed);

            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", GeoNamesUsernameStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", GeoNamesUsernameStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    private static void SaveGeoNamesUsernameToDisk(string? username)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, GeoNamesFilename);
                if (string.IsNullOrEmpty(username))
                {
                    if (File.Exists(file)) File.Delete(file);
                }
                else
                {
                    File.WriteAllText(file, username);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveGeoNamesUsernameToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region MapTiler API Key

    public static string? LoadMapTilerApiKey()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, MapTilerFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadMapTilerApiKey disk error: {ex.Message}");
            }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", MapTilerApiKeyStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var trimmed = s.Trim();
                    SaveMapTilerApiKeyToDisk(trimmed);
                    return trimmed;
                }
            }
            catch { }

            return null;
        }
    }

    public static void SaveMapTilerApiKey(string? apiKey)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();

            SaveMapTilerApiKeyToDisk(trimmed);

            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", MapTilerApiKeyStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", MapTilerApiKeyStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    private static void SaveMapTilerApiKeyToDisk(string? apiKey)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, MapTilerFilename);
                if (string.IsNullOrEmpty(apiKey))
                {
                    if (File.Exists(file)) File.Delete(file);
                }
                else
                {
                    File.WriteAllText(file, apiKey);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveMapTilerApiKeyToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region Weather Overlays

    public static bool LoadWeatherOverlayVisible(string overlayType)
    {
        if (string.IsNullOrWhiteSpace(overlayType)) return false;
        var norm = overlayType.Trim().ToLowerInvariant();

        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, WeatherOverlaysFilename);
                    if (File.Exists(file))
                    {
                        var json = File.ReadAllText(file);
                        var dict = JsonSerializer.Deserialize<Dictionary<string, bool>>(json);
                        if (dict != null && dict.TryGetValue(norm, out var val))
                        {
                            return val;
                        }
                    }
                }
            }
            catch { }

            try
            {
                var key = WeatherOverlayStoragePrefix + norm;
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", key);
                if (val is string s && bool.TryParse(s, out var b))
                {
                    return b;
                }
            }
            catch { }

            return false;
        }
    }

    public static void SaveWeatherOverlayVisible(string overlayType, bool visible)
    {
        if (string.IsNullOrWhiteSpace(overlayType)) return;
        var norm = overlayType.Trim().ToLowerInvariant();

        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, WeatherOverlaysFilename);
                    var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(file))
                    {
                        try
                        {
                            var existing = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(file));
                            if (existing != null) dict = existing;
                        }
                        catch { }
                    }
                    dict[norm] = visible;
                    File.WriteAllText(file, JsonSerializer.Serialize(dict));
                }
            }
            catch { }

            try
            {
                var key = WeatherOverlayStoragePrefix + norm;
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", key, visible ? "true" : "false");
            }
            catch { }
        }
    }

    #endregion

    #region Map View State (Last Location & Zoom)

    public sealed class MapViewState
    {
        [JsonPropertyName("lat")]
        public double Lat { get; set; }

        [JsonPropertyName("lon")]
        public double Lon { get; set; }

        [JsonPropertyName("zoom")]
        public double Zoom { get; set; }

        public bool IsValid() =>
            !double.IsNaN(Lat) && !double.IsInfinity(Lat) && Lat is >= -90.0 and <= 90.0 &&
            !double.IsNaN(Lon) && !double.IsInfinity(Lon) && Lon is >= -180.0 and <= 180.0 &&
            !double.IsNaN(Zoom) && !double.IsInfinity(Zoom) && Zoom is >= 0.0 and <= 24.0;
    }

    public static MapViewState? LoadMapViewState()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, MapViewStateFilename);
                    if (File.Exists(file))
                    {
                        var json = File.ReadAllText(file);
                        if (!string.IsNullOrWhiteSpace(json))
                        {
                            var state = JsonSerializer.Deserialize<MapViewState>(json);
                            if (state != null && state.IsValid())
                            {
                                _lastSavedMapViewState = state;
                                return state;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadMapViewState disk error: {ex.Message}");
            }

            // 2. Fallback to localStorage
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", MapViewStateStorageKey);
                if (val is string json && !string.IsNullOrWhiteSpace(json))
                {
                    var state = JsonSerializer.Deserialize<MapViewState>(json);
                    if (state != null && state.IsValid())
                    {
                        _lastSavedMapViewState = state;
                        SaveMapViewStateToDisk(json);
                        return state;
                    }
                }
            }
            catch { }

            return null;
        }
    }

    public static void SaveMapViewState(double lat, double lon, double zoom)
    {
        var state = new MapViewState { Lat = lat, Lon = lon, Zoom = zoom };
        if (!state.IsValid()) return;

        lock (_syncLock)
        {
            if (_lastSavedMapViewState != null &&
                Math.Abs(state.Lat - _lastSavedMapViewState.Lat) < 1e-7 &&
                Math.Abs(state.Lon - _lastSavedMapViewState.Lon) < 1e-7 &&
                Math.Abs(state.Zoom - _lastSavedMapViewState.Zoom) < 1e-5)
            {
                return;
            }

            _lastSavedMapViewState = state;
            var json = JsonSerializer.Serialize(state);

            SaveMapViewStateToDisk(json);

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", MapViewStateStorageKey, json);
            }
            catch { }
        }
    }

    private static void SaveMapViewStateToDisk(string json)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, MapViewStateFilename);
                File.WriteAllText(file, json);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveMapViewStateToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region Basemap Style

    public static string NormalizeBaseLayer(string? baseLayer)
    {
        if (string.IsNullOrWhiteSpace(baseLayer)) return "topo";

        return baseLayer.Trim().ToLowerInvariant() switch
        {
            "topo" => "topo",
            "osm" or "streets" => "osm",
            "satellite" => "satellite",
            "hybrid" => "hybrid",
            "quads" => "quads",
            "opentopo" => "opentopo",
            "pmtiles" => "pmtiles",
            _ => "topo"
        };
    }

    public static string LoadBaseLayer()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, BaseLayerFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return NormalizeBaseLayer(text);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadBaseLayer disk error: {ex.Message}");
            }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", BaseLayerStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var normalized = NormalizeBaseLayer(s);
                    SaveBaseLayerToDisk(normalized);
                    return normalized;
                }
            }
            catch { }

            return "topo";
        }
    }

    public static void SaveBaseLayer(string? baseLayer)
    {
        var normalized = NormalizeBaseLayer(baseLayer);

        lock (_syncLock)
        {
            SaveBaseLayerToDisk(normalized);

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", BaseLayerStorageKey, normalized);
            }
            catch { }
        }
    }

    private static void SaveBaseLayerToDisk(string baseLayer)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, BaseLayerFilename);
                File.WriteAllText(file, baseLayer);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveBaseLayerToDisk error: {ex.Message}");
        }
    }

    #endregion
}
