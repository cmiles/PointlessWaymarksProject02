using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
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

    private const string DropboxAccessTokenStorageKey = "pointedhorizons_dropbox_token";
    private const string DropboxRefreshTokenStorageKey = "pointedhorizons_dropbox_refresh_token";
    private const string DropboxAppKeyStorageKey = "pointedhorizons_dropbox_app_key";
    private const string DropboxAccountInfoStorageKey = "pointedhorizons_dropbox_account";
    private const string DropboxAutoSyncStorageKey = "pointedhorizons_dropbox_autosync";
    private const string DropboxSyncTracksWaypointsStorageKey = "pointedhorizons_dropbox_sync_tracks_waypoints";
    private const string DropboxSyncPingsStorageKey = "pointedhorizons_dropbox_sync_pings";
    private const string RecordHourlyPingsStorageKey = "pointedhorizons_record_hourly_pings";
    private const string GpsIntervalStorageKey = "pointedhorizons_gps_interval";
    private const string LastMapViewStorageKey = "pointedhorizons_last_map_view";
    private const string DropboxPendingQueueStorageKey = "pointedhorizons_dropbox_pending";
    private const string DropboxOAuthPortStorageKey = "pointedhorizons_dropbox_oauth_port";

    private const string DropboxAccessTokenFilename = "dropbox_token.txt";
    private const string DropboxRefreshTokenFilename = "dropbox_refresh_token.txt";
    private const string DropboxAppKeyFilename = "dropbox_app_key.txt";
    private const string DropboxAccountInfoFilename = "dropbox_account.txt";
    private const string DropboxAutoSyncFilename = "dropbox_autosync.txt";
    private const string DropboxSyncTracksWaypointsFilename = "dropbox_sync_tracks_waypoints.txt";
    private const string DropboxSyncPingsFilename = "dropbox_sync_pings.txt";
    private const string RecordHourlyPingsFilename = "record_hourly_pings.txt";
    private const string GpsIntervalFilename = "gps_recording_interval.txt";
    private const string LastMapViewFilename = "last_map_view.json";
    private const string DropboxPendingQueueFilename = "dropbox_pending.json";
    private const string DropboxOAuthPortFilename = "dropbox_oauth_port.txt";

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

    #region Dropbox Settings

    public static string? LoadDropboxAccessToken()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAccessTokenFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadDropboxAccessToken disk error: {ex.Message}");
            }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxAccessTokenStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var trimmed = s.Trim();
                    SaveDropboxAccessTokenToDisk(trimmed);
                    return trimmed;
                }
            }
            catch { }

            return null;
        }
    }

    public static void SaveDropboxAccessToken(string? token)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
            SaveDropboxAccessTokenToDisk(trimmed);
            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", DropboxAccessTokenStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxAccessTokenStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    private static void SaveDropboxAccessTokenToDisk(string? token)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (string.IsNullOrEmpty(dir)) return;

            var file = Path.Combine(dir, DropboxAccessTokenFilename);
            if (string.IsNullOrEmpty(token))
            {
                if (File.Exists(file)) File.Delete(file);
            }
            else
            {
                File.WriteAllText(file, token);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveDropboxAccessTokenToDisk error: {ex.Message}");
        }
    }

    public static string? LoadDropboxRefreshToken()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxRefreshTokenFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxRefreshTokenStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            catch { }

            return null;
        }
    }

    public static void SaveDropboxRefreshToken(string? token)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxRefreshTokenFilename);
                    if (string.IsNullOrEmpty(trimmed))
                    {
                        if (File.Exists(file)) File.Delete(file);
                    }
                    else
                    {
                        File.WriteAllText(file, trimmed);
                    }
                }
            }
            catch { }

            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", DropboxRefreshTokenStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxRefreshTokenStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    public static string? LoadDropboxAppKey()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAppKeyFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxAppKeyStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            catch { }

            return null;
        }
    }

    public static void SaveDropboxAppKey(string? appKey)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(appKey) ? null : appKey.Trim();
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAppKeyFilename);
                    if (string.IsNullOrEmpty(trimmed))
                    {
                        if (File.Exists(file)) File.Delete(file);
                    }
                    else
                    {
                        File.WriteAllText(file, trimmed);
                    }
                }
            }
            catch { }

            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", DropboxAppKeyStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxAppKeyStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    public static string? LoadDropboxAccountInfo()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAccountInfoFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxAccountInfoStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            catch { }

            return null;
        }
    }

    public static void SaveDropboxAccountInfo(string? accountInfo)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(accountInfo) ? null : accountInfo.Trim();
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAccountInfoFilename);
                    if (string.IsNullOrEmpty(trimmed))
                    {
                        if (File.Exists(file)) File.Delete(file);
                    }
                    else
                    {
                        File.WriteAllText(file, trimmed);
                    }
                }
            }
            catch { }

            try
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", DropboxAccountInfoStorageKey);
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxAccountInfoStorageKey, trimmed);
                }
            }
            catch { }
        }
    }

    public static bool LoadDropboxAutoSync()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAutoSyncFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (bool.TryParse(text, out var b)) return b;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxAutoSyncStorageKey);
                if (val is string s && bool.TryParse(s, out var b)) return b;
            }
            catch { }

            return true; // Default auto-sync enabled
        }
    }

    public static void SaveDropboxAutoSync(bool enabled)
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxAutoSyncFilename);
                    File.WriteAllText(file, enabled.ToString());
                }
            }
            catch { }

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxAutoSyncStorageKey, enabled ? "true" : "false");
            }
            catch { }
        }
    }

    public static bool LoadDropboxSyncTracksWaypoints()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxSyncTracksWaypointsFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (bool.TryParse(text, out var b)) return b;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxSyncTracksWaypointsStorageKey);
                if (val is string s && bool.TryParse(s, out var b)) return b;
            }
            catch { }

            return LoadDropboxAutoSync();
        }
    }

    public static void SaveDropboxSyncTracksWaypoints(bool enabled)
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxSyncTracksWaypointsFilename);
                    File.WriteAllText(file, enabled.ToString());
                }
            }
            catch { }

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxSyncTracksWaypointsStorageKey, enabled ? "true" : "false");
            }
            catch { }
        }
    }

    public static bool LoadDropboxSyncPings()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxSyncPingsFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (bool.TryParse(text, out var b)) return b;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxSyncPingsStorageKey);
                if (val is string s && bool.TryParse(s, out var b)) return b;
            }
            catch { }

            return LoadDropboxAutoSync();
        }
    }

    public static void SaveDropboxSyncPings(bool enabled)
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxSyncPingsFilename);
                    File.WriteAllText(file, enabled.ToString());
                }
            }
            catch { }

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxSyncPingsStorageKey, enabled ? "true" : "false");
            }
            catch { }
        }
    }

    public static bool LoadRecordHourlyPingsEnabled()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, RecordHourlyPingsFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (bool.TryParse(text, out var b)) return b;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", RecordHourlyPingsStorageKey);
                if (val is string s && bool.TryParse(s, out var b)) return b;
            }
            catch { }

            return true; // Default enabled
        }
    }

    public static void SaveRecordHourlyPingsEnabled(bool enabled)
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, RecordHourlyPingsFilename);
                    File.WriteAllText(file, enabled.ToString());
                }
            }
            catch { }

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", RecordHourlyPingsStorageKey, enabled ? "true" : "false");
            }
            catch { }
        }
    }

    public static List<string> LoadDropboxPendingQueue()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxPendingQueueFilename);
                    if (File.Exists(file))
                    {
                        var json = File.ReadAllText(file);
                        var list = JsonSerializer.Deserialize<List<string>>(json);
                        if (list != null) return list;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxPendingQueueStorageKey);
                if (val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var list = JsonSerializer.Deserialize<List<string>>(s);
                    if (list != null) return list;
                }
            }
            catch { }

            return [];
        }
    }

    public static void SaveDropboxPendingQueue(List<string> pendingItems)
    {
        lock (_syncLock)
        {
            try
            {
                var json = JsonSerializer.Serialize(pendingItems);
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxPendingQueueFilename);
                    File.WriteAllText(file, json);
                }

                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxPendingQueueStorageKey, json);
            }
            catch { }
        }
    }

    public static int LoadDropboxOAuthPort()
    {
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxOAuthPortFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (int.TryParse(text, out var p) && p > 1024 && p < 65535) return p;
                    }
                }
            }
            catch { }

            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", DropboxOAuthPortStorageKey);
                if (val is string s && int.TryParse(s, out var p) && p > 1024 && p < 65535) return p;
            }
            catch { }

            return 42475; // Safe default below Windows dynamic exclusion ranges (49152-65535)
        }
    }

    public static void SaveDropboxOAuthPort(int port)
    {
        if (port <= 1024 || port >= 65535) return;
        lock (_syncLock)
        {
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, DropboxOAuthPortFilename);
                    File.WriteAllText(file, port.ToString());
                }
            }
            catch { }

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", DropboxOAuthPortStorageKey, port.ToString());
            }
            catch { }
        }
    }

    #endregion

    #region Map Elevation Layer (3D)

    private const string MapElevationLayerStorageKey = "pointedhorizons_map_elevation_layer";
    private const string MapElevationLayerFilename = "map_elevation_layer.txt";

    /// <summary>
    /// Loads the configured PMTiles elevation layer file name.
    /// Returns null if never configured (allowing auto-detection), empty string if explicitly set to None,
    /// or the configured PMTiles file name.
    /// </summary>
    public static string? LoadMapElevationLayer()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first if supported (Windows & Android)
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, MapElevationLayerFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        return text;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadMapElevationLayer disk error: {ex.Message}");
            }

            // 2. Fallback to localStorage (Browser or migration)
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", MapElevationLayerStorageKey);
                if (val is string s)
                {
                    var trimmed = s.Trim();
                    SaveMapElevationLayerToDisk(trimmed);
                    return trimmed;
                }
            }
            catch { }

            return null; // Never configured yet
        }
    }

    /// <summary>
    /// Saves the selected PMTiles elevation layer file name (or empty string for None).
    /// </summary>
    public static void SaveMapElevationLayer(string? layerFileName)
    {
        lock (_syncLock)
        {
            var trimmed = string.IsNullOrWhiteSpace(layerFileName) ? "" : layerFileName.Trim();
            if (trimmed.StartsWith("(", StringComparison.Ordinal) || trimmed.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = "";
            }

            SaveMapElevationLayerToDisk(trimmed);

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", MapElevationLayerStorageKey, trimmed);
            }
            catch { }
        }
    }

    private static void SaveMapElevationLayerToDisk(string? layerFileName)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (string.IsNullOrEmpty(dir)) return;

            var file = Path.Combine(dir, MapElevationLayerFilename);
            File.WriteAllText(file, layerFileName ?? "");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveMapElevationLayerToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region GPS Recording Interval

    /// <summary>
    /// Loads the saved GPS recording interval in seconds (15, 60, 300, or 900).
    /// Defaults to 60 seconds (1 minute).
    /// </summary>
    public static int LoadGpsIntervalSeconds()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first if supported (Windows & Android)
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, GpsIntervalFilename);
                    if (File.Exists(file))
                    {
                        var text = File.ReadAllText(file).Trim();
                        if (int.TryParse(text, out var sec) && sec > 0)
                        {
                            return GeolocationService.NormalizeInterval(sec);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadGpsIntervalSeconds disk error: {ex.Message}");
            }

            // 2. Fallback to localStorage (Browser or migration from previous sessions)
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", GpsIntervalStorageKey);
                if (val is string s && int.TryParse(s, out var sec) && sec > 0)
                {
                    var norm = GeolocationService.NormalizeInterval(sec);
                    SaveGpsIntervalSecondsToDisk(norm);
                    return norm;
                }
            }
            catch { }

            return 60; // Default 1 minute
        }
    }

    /// <summary>
    /// Saves the GPS recording interval in seconds (15, 60, 300, or 900) to disk and localStorage.
    /// </summary>
    public static void SaveGpsIntervalSeconds(int seconds)
    {
        lock (_syncLock)
        {
            var norm = GeolocationService.NormalizeInterval(seconds);

            SaveGpsIntervalSecondsToDisk(norm);

            try
            {
                Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", GpsIntervalStorageKey, norm.ToString());
            }
            catch { }
        }
    }

    private static void SaveGpsIntervalSecondsToDisk(int seconds)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (string.IsNullOrEmpty(dir)) return;

            var file = Path.Combine(dir, GpsIntervalFilename);
            File.WriteAllText(file, seconds.ToString());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveGpsIntervalSecondsToDisk error: {ex.Message}");
        }
    }

    #endregion

    #region Last Map Position & Zoom

    /// <summary>
    /// Loads the last recorded map center (lat, lon) and zoom level from disk or localStorage.
    /// Returns null if no valid saved viewport exists.
    /// </summary>
    public static (double lat, double lon, double zoom)? LoadLastMapView()
    {
        lock (_syncLock)
        {
            // 1. Try disk file first if supported (Windows & Android)
            try
            {
                var dir = OfflineDataService.GetSettingsDirectory();
                if (!string.IsNullOrEmpty(dir))
                {
                    var file = Path.Combine(dir, LastMapViewFilename);
                    if (File.Exists(file))
                    {
                        var parsed = TryParseLastMapView(File.ReadAllText(file));
                        if (parsed != null) return parsed;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] LoadLastMapView disk error: {ex.Message}");
            }

            // 2. Fallback to localStorage (Browser or previous session)
            try
            {
                object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", LastMapViewStorageKey);
                if (val is string s)
                {
                    var parsed = TryParseLastMapView(s);
                    if (parsed != null)
                    {
                        SaveLastMapViewToDisk(parsed.Value.lat, parsed.Value.lon, parsed.Value.zoom);
                        return parsed;
                    }
                }
            }
            catch { }

            return null;
        }
    }

    /// <summary>
    /// Persists the last map center and zoom asynchronously to disk (localStorage is already updated in JS).
    /// </summary>
    public static void SaveLastMapViewToDiskAsync(double lat, double lon, double zoom)
    {
        if (!IsValidMapView(lat, lon, zoom)) return;

        var dir = OfflineDataService.GetSettingsDirectory();
        if (string.IsNullOrEmpty(dir)) return;

        var roundedLat = Math.Round(lat, 5);
        var roundedLon = Math.Round(lon, 5);
        var roundedZoom = Math.Round(zoom, 2);

        _ = Task.Run(() =>
        {
            lock (_syncLock)
            {
                SaveLastMapViewToDisk(roundedLat, roundedLon, roundedZoom);
            }
        });
    }

    private static void SaveLastMapViewToDisk(double lat, double lon, double zoom)
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (string.IsNullOrEmpty(dir)) return;

            var file = Path.Combine(dir, LastMapViewFilename);
            var json = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"lat\":{lat:F5},\"lon\":{lon:F5},\"zoom\":{zoom:F2}}}");
            File.WriteAllText(file, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettingsService] SaveLastMapViewToDisk error: {ex.Message}");
        }
    }

    private static (double lat, double lon, double zoom)? TryParseLastMapView(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("lat", out var latEl) &&
                root.TryGetProperty("lon", out var lonEl) &&
                root.TryGetProperty("zoom", out var zoomEl) &&
                latEl.TryGetDouble(out var lat) &&
                lonEl.TryGetDouble(out var lon) &&
                zoomEl.TryGetDouble(out var zoom) &&
                IsValidMapView(lat, lon, zoom))
            {
                return (lat, lon, zoom);
            }
        }
        catch { }

        return null;
    }

    private static bool IsValidMapView(double lat, double lon, double zoom) =>
        !double.IsNaN(lat) && !double.IsInfinity(lat) && lat is >= -85.0 and <= 85.0 &&
        !double.IsNaN(lon) && !double.IsInfinity(lon) && lon is >= -180.0 and <= 180.0 &&
        !double.IsNaN(zoom) && !double.IsInfinity(zoom) && zoom is >= 3.0 and <= 18.0;

    #endregion
}
