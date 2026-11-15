using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OpenSilver;

namespace PointedHorizons.Services;

/// <summary>
/// Provides unified persistent application settings across Windows (Photino), Android, and Browser platforms.
/// On Windows and Android, settings are stored in local persistent files on disk in the application data directory
/// and mirrored to localStorage. In WebAssembly/Browser, settings use localStorage.
/// </summary>
public static class AppSettingsService
{
    private const string GeoNamesUsernameStorageKey = "pointedhorizons_geonames_username";
    private const string MapTilerApiKeyStorageKey = "pointedhorizons_maptiler_apikey";
    private const string WeatherOverlayStoragePrefix = "pointedhorizons_weather_";

    private const string GeoNamesFilename = "geonames_username.txt";
    private const string MapTilerFilename = "maptiler_apikey.txt";
    private const string WeatherOverlaysFilename = "maptiler_weather_overlays.json";

    private static readonly object _syncLock = new();

    #region GeoNames Username

    public static string? LoadGeoNamesUsername()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first if supported (Windows & Android)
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

            // 2. Fallback to localStorage (Browser or migration from previous sessions)
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", GeoNamesUsernameStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var trimmed = s.Trim();
                    // Migrate to disk if on desktop/android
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

            // 1. Save to disk on Windows and Android
            SaveGeoNamesUsernameToDisk(trimmed);

            // 2. Save to localStorage on all platforms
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
            if (string.IsNullOrEmpty(dir)) return;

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
            // 1. Try disk file first if supported (Windows & Android)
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

            // 2. Fallback to localStorage (Browser or migration from previous sessions)
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", MapTilerApiKeyStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var trimmed = s.Trim();
                    // Migrate to disk if on desktop/android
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

            // 1. Save to disk on Windows and Android
            SaveMapTilerApiKeyToDisk(trimmed);

            // 2. Save to localStorage on all platforms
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
            if (string.IsNullOrEmpty(dir)) return;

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
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveMapTilerApiKeyToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region Weather Overlays

    public static bool LoadWeatherOverlayVisible(string overlayType)
    {
        lock (_syncLock)
        {
            var key = overlayType.ToLowerInvariant();

            // 1. Try disk file first
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, WeatherOverlaysFilename);
                    if (File.Exists(file))
                    {
                        var json = File.ReadAllText(file);
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty(key, out var prop))
                        {
                            return prop.GetBoolean();
                        }
                    }
                }
            }
            catch { }

            // 2. Fallback to localStorage
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", $"{WeatherOverlayStoragePrefix}{key}");
                return val is string s && string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public static void SaveWeatherOverlayVisible(string overlayType, bool visible)
    {
        lock (_syncLock)
        {
            var key = overlayType.ToLowerInvariant();

            // 1. Save to disk file
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, WeatherOverlaysFilename);
                    var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(file))
                    {
                        try
                        {
                            var existing = File.ReadAllText(file);
                            var loaded = JsonSerializer.Deserialize<Dictionary<string, bool>>(existing);
                            if (loaded != null)
                            {
                                foreach (var kv in loaded) dict[kv.Key] = kv.Value;
                            }
                        }
                        catch { }
                    }

                    dict[key] = visible;
                    File.WriteAllText(file, JsonSerializer.Serialize(dict));
                }
            }
            catch { }

            // 2. Save to localStorage
            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", $"{WeatherOverlayStoragePrefix}{key}", visible ? "true" : "false");
            }
            catch { }
        }
    }

    #endregion
}
