using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using OpenSilver;

namespace PointedHorizons.Services;

/// <summary>
/// Configuration for a layered PMTiles file.
/// </summary>
public class PmTileLayerConfig
{
    public string FileName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public double Opacity { get; set; } = 1.0;
    public int Order { get; set; } = 0;
}

/// <summary>
/// Information about a discovered PMTiles file on disk.
/// </summary>
public class PmTileFileInfo
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime LastModified { get; set; }
    public bool IsValidArchive { get; set; } = true;
    public string? ArchiveFormatError { get; set; }

    public string FormattedSize
    {
        get
        {
            if (SizeBytes >= 1024 * 1024 * 1024)
                return $"{(SizeBytes / (1024.0 * 1024.0 * 1024.0)):F2} GB";
            if (SizeBytes >= 1024 * 1024)
                return $"{(SizeBytes / (1024.0 * 1024.0)):F1} MB";
            if (SizeBytes >= 1024)
                return $"{(SizeBytes / 1024.0):F0} KB";
            return $"{SizeBytes} B";
        }
    }
}

/// <summary>
/// Platform bridge for storage permissions on Android (e.g. MANAGE_EXTERNAL_STORAGE).
/// </summary>
public static class StoragePermissionBridge
{
    public static Func<bool>? HasAllFilesAccess;
    public static Action? RequestAllFilesAccess;
}

/// <summary>
/// Coordinates offline PMTiles directories and local DEM (.hgt) caching and discovery
/// across Photino desktop and Android.
/// </summary>
public static class OfflineDataService
{
    private const string SettingsStorageKey = "pointedhorizons_offline_settings_v1";

    public static string DefaultPhotinoPmTilesDir
    {
        get
        {
            try
            {
                if (Directory.Exists(@"M:\PointlessWaymarksPublications\pmtiles"))
                {
                    return @"M:\PointlessWaymarksPublications\pmtiles";
                }
            }
            catch { }

            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    return Path.Combine(docs, "PointedHorizons", "pmtiles");
                }
            }
            catch { }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, "PointedHorizons", "pmtiles");
        }
    }

    public static string DefaultPhotinoDemDir
    {
        get
        {
            try
            {
                if (Directory.Exists(@"M:\PointlessWaymarksPublications\dem"))
                {
                    return @"M:\PointlessWaymarksPublications\dem";
                }
            }
            catch { }

            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    return Path.Combine(docs, "PointedHorizons", "dem");
                }
            }
            catch { }

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, "PointedHorizons", "dem");
        }
    }

    private static string? _customPmTilesDir;
    private static string? _customDemDir;
    private static string? _customGpxDir;
    private static string? _androidBaseDir;
    private static string? _selectedStyleFile;
    private static List<PmTileLayerConfig>? _cachedLayers;
    private static bool _settingsLoaded;

    private static readonly List<string> _additionalSearchDirectories = [];
    private static readonly object _additionalSearchDirsLock = new();

    public static event EventHandler? ConfigChanged;

    /// <summary>
    /// Registers an additional candidate directory to search for offline PMTiles, DEMs, GPX, and peak files.
    /// </summary>
    public static void AddCandidateDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        lock (_additionalSearchDirsLock)
        {
            if (!_additionalSearchDirectories.Contains(directory, StringComparer.OrdinalIgnoreCase))
            {
                _additionalSearchDirectories.Add(directory);
            }
        }
    }

    /// <summary>
    /// Gets whether PMTiles and local filesystem offline storage are supported on the current platform.
    /// Returns false in WebAssembly/Browser where local filesystem access and local loopback server are unavailable.
    /// </summary>
    public static bool IsPmTilesSupported => !OperatingSystem.IsBrowser();

    /// <summary>
    /// Gets whether running on Android platform.
    /// </summary>
    public static bool IsAndroid => OperatingSystem.IsAndroid();

    /// <summary>
    /// Gets whether path configuration is allowed (enabled on desktop, disabled on Android and Browser).
    /// </summary>
    public static bool CanConfigurePaths => !IsAndroid && IsPmTilesSupported;

    public const string DefaultStyleFileName = "topo_style.json";
    public const string DefaultDarkStyleFileName = "topo_style_dark.json";
    public const string AutoStyleSettingValue = "auto";
    public const string LightStyleSettingValue = "light";
    public const string DarkStyleSettingValue = "dark";
    public const string NoStyleOptionName = "(No Style / Raw Vector Layers)";

    /// <summary>
    /// Gets the version number of the bundled topo_style.json file.
    /// </summary>
    public static int BundledTopoStyleVersion => GetTopoStyleVersion(GetBundledTopoStyleJson());

    /// <summary>
    /// Gets the version number of the bundled topo_style_dark.json file.
    /// </summary>
    public static int BundledTopoStyleDarkVersion => GetTopoStyleVersion(GetBundledTopoStyleDarkJson());

    /// <summary>
    /// Gets the display name for the default light style file in the options dropdown.
    /// </summary>
    public static string DefaultStyleDisplayName
    {
        get
        {
            var v = BundledTopoStyleVersion;
            return v > 0 ? $"Default Light (topo_style.json v{v})" : "Default Light (topo_style.json)";
        }
    }

    /// <summary>
    /// Gets the display name for the default dark style file in the options dropdown.
    /// </summary>
    public static string DefaultDarkStyleDisplayName
    {
        get
        {
            var v = BundledTopoStyleDarkVersion;
            return v > 0 ? $"Default Dark (topo_style_dark.json v{v})" : "Default Dark (topo_style_dark.json)";
        }
    }

    /// <summary>
    /// Gets the display name for the auto light/dark style option in the dropdown.
    /// </summary>
    public static string DefaultAutoStyleDisplayName
    {
        get
        {
            var v = BundledTopoStyleVersion;
            return v > 0 ? $"Default (Auto Light/Dark - v{v})" : "Default (Auto Light/Dark)";
        }
    }

    /// <summary>
    /// Ensures that persistent settings have been loaded from localStorage if the JS environment is ready.
    /// </summary>
    public static void EnsureSettingsLoaded()
    {
        if (_settingsLoaded) return;
        LoadSettings();
    }

    /// <summary>
    /// Gets the stored raw style setting (auto, light, dark, none, or custom file name).
    /// Defaults to auto.
    /// </summary>
    public static string StyleSetting
    {
        get
        {
            EnsureSettingsLoaded();
            if (string.IsNullOrWhiteSpace(_selectedStyleFile) ||
                string.Equals(_selectedStyleFile, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_selectedStyleFile, "Default (topo_style.json)", StringComparison.OrdinalIgnoreCase) ||
                _selectedStyleFile.StartsWith("Default (Auto", StringComparison.OrdinalIgnoreCase))
            {
                return AutoStyleSettingValue;
            }
            return _selectedStyleFile;
        }
    }

    /// <summary>
    /// Gets or sets the selected style JSON file name (located in the PMTiles directory or bundled).
    /// Resolves auto to topo_style_dark.json in dark mode or topo_style.json in light mode.
    /// Returns null only if explicitly set to 'none' (raw vector tiles).
    /// </summary>
    public static string? SelectedStyleFile
    {
        get
        {
            EnsureSettingsLoaded();
            var setting = StyleSetting;
            if (string.Equals(setting, "none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (string.Equals(setting, AutoStyleSettingValue, StringComparison.OrdinalIgnoreCase))
            {
                return ThemeManager.Current.IsDark ? DefaultDarkStyleFileName : DefaultStyleFileName;
            }
            if (string.Equals(setting, LightStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(setting, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
            {
                return DefaultStyleFileName;
            }
            if (string.Equals(setting, DarkStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(setting, DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
            {
                return DefaultDarkStyleFileName;
            }
            return setting;
        }
        set => SetSelectedStyleFile(value);
    }

    /// <summary>
    /// Sets the selected style file and persists to local storage.
    /// </summary>
    public static void SetSelectedStyleFile(string? fileName)
    {
        var normalized = string.IsNullOrWhiteSpace(fileName) ? AutoStyleSettingValue : fileName.Trim();
        if (normalized.StartsWith("Default (Auto", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals(AutoStyleSettingValue, StringComparison.OrdinalIgnoreCase))
        {
            normalized = AutoStyleSettingValue;
        }
        else if (normalized.StartsWith("Default Light", StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals(LightStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals(DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
        {
            normalized = LightStyleSettingValue;
        }
        else if (normalized.StartsWith("Default Dark", StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals(DarkStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals(DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
        {
            normalized = DarkStyleSettingValue;
        }
        else if (normalized.Equals(NoStyleOptionName, StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "none";
        }
        else if (normalized.StartsWith("Default (topo_style.json", StringComparison.OrdinalIgnoreCase))
        {
            normalized = AutoStyleSettingValue;
        }
        else if (normalized.StartsWith("(", StringComparison.Ordinal))
        {
            normalized = AutoStyleSettingValue;
        }
        else
        {
            var vIdx = normalized.LastIndexOf(" (v", StringComparison.OrdinalIgnoreCase);
            if (vIdx > 0 && normalized.EndsWith(")", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(0, vIdx).Trim();
            }
        }

        if (!string.Equals(_selectedStyleFile, normalized, StringComparison.OrdinalIgnoreCase))
        {
            _selectedStyleFile = normalized;
            try
            {
                var settingsDir = GetSettingsDirectory();
                if (!string.IsNullOrEmpty(settingsDir))
                {
                    var styleFile = Path.Combine(settingsDir, "pmtiles_style.txt");
                    File.WriteAllText(styleFile, _selectedStyleFile);
                }
            }
            catch { }

            try
            {
                SetLocalStorageItem(SettingsStorageKey + "_style", _selectedStyleFile);
            }
            catch { }

            ConfigChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Sets the Android base directory (e.g. from MauiProgram or MainActivity).
    /// </summary>
    public static void SetAndroidBaseDirectory(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            _androidBaseDir = path;
            EnsureDirectoriesExist();
        }
    }

    /// <summary>
    /// Gets the active PMTiles directory.
    /// </summary>
    public static string PmTilesDirectory
    {
        get
        {
            EnsureSettingsLoaded();
            if (IsAndroid)
            {
                var baseDir = GetAndroidBaseDirectory();
                return Path.Combine(baseDir, "pmtiles");
            }

            if (!string.IsNullOrWhiteSpace(_customPmTilesDir))
            {
                return _customPmTilesDir;
            }

            return DefaultPhotinoPmTilesDir;
        }
    }

    /// <summary>
    /// Gets the active DEM (.hgt) directory.
    /// </summary>
    public static string DemDirectory
    {
        get
        {
            EnsureSettingsLoaded();
            if (IsAndroid)
            {
                var baseDir = GetAndroidBaseDirectory();
                return Path.Combine(baseDir, "dem");
            }

            if (!string.IsNullOrWhiteSpace(_customDemDir))
            {
                return _customDemDir;
            }

            return DefaultPhotinoDemDir;
        }
    }

    /// <summary>
    /// Gets the default GPX/tracks folder on Photino (stored under MyDocuments\gpx).
    /// </summary>
    public static string DefaultPhotinoGpxDir
    {
        get
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    return Path.Combine(docs, "gpx");
                }
            }
            catch { }
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, "gpx");
        }
    }

    /// <summary>
    /// Gets the active GPX / Tracks directory (.gpx, .tcx, .fit files).
    /// On Android, located beside 'dem' and 'pmtiles' inside the PointedHorizons base folder.
    /// On Photino, defaults to MyDocuments\gpx or user-configured folder.
    /// </summary>
    public static string GpxDirectory
    {
        get
        {
            EnsureSettingsLoaded();
            if (IsAndroid)
            {
                var baseDir = GetAndroidBaseDirectory();
                return Path.Combine(baseDir, "gpx");
            }

            if (!string.IsNullOrWhiteSpace(_customGpxDir))
            {
                return _customGpxDir;
            }

            return DefaultPhotinoGpxDir;
        }
    }

    /// <summary>
    /// Initializes directories and loads persistent offline settings.
    /// </summary>
    public static void Initialize()
    {
        LoadSettings();
        EnsureDirectoriesExist();
    }

    /// <summary>
    /// Ensures pmtiles, dem, and gpx directories exist if possible.
    /// </summary>
    public static void EnsureDirectoriesExist()
    {
        if (!IsPmTilesSupported) return;

        try
        {
            var pmtilesDir = PmTilesDirectory;
            if (!Directory.Exists(pmtilesDir))
            {
                // Never create M:\ directories
                if (!pmtilesDir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(pmtilesDir);
                }
            }
            if (Directory.Exists(pmtilesDir))
            {
                DeployBundledTopoStyleTo(pmtilesDir);
            }

            // Always make sure topo_style.json is updated regardless of directory
            if (!IsAndroid)
            {
                const string mPmTiles = @"M:\PointlessWaymarksPublications\pmtiles";
                if (Directory.Exists(mPmTiles))
                {
                    DeployBundledTopoStyleTo(mPmTiles);
                }

                try
                {
                    var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (!string.IsNullOrEmpty(docs))
                    {
                        var docsPmTiles = Path.Combine(docs, "PointedHorizons", "pmtiles");
                        if (Directory.Exists(docsPmTiles))
                        {
                            DeployBundledTopoStyleTo(docsPmTiles);
                        }
                    }
                }
                catch { }

                try
                {
                    var baseDir = AppContext.BaseDirectory;
                    if (!string.IsNullOrEmpty(baseDir) && Directory.Exists(baseDir))
                    {
                        var baseStyle = Path.Combine(baseDir, DefaultStyleFileName);
                        if (File.Exists(baseStyle))
                        {
                            DeployBundledTopoStyleTo(baseDir);
                        }
                    }
                }
                catch { }
            }

            // Also check all candidate directories for any older topo_style.json copies and update them
            foreach (var dir in GetPmTilesCandidateDirectories())
            {
                try
                {
                    if (Directory.Exists(dir))
                    {
                        var candidateFile = Path.Combine(dir, DefaultStyleFileName);
                        if (File.Exists(candidateFile))
                        {
                            DeployBundledTopoStyleTo(dir);
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Ensure PMTiles dir error: {ex.Message}");
        }

        try
        {
            var demDir = DemDirectory;
            if (!Directory.Exists(demDir))
            {
                // Never create M:\ directories
                if (!demDir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(demDir);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Ensure DEM dir error: {ex.Message}");
        }

        try
        {
            var gpxDir = GpxDirectory;
            if (!Directory.Exists(gpxDir))
            {
                Directory.CreateDirectory(gpxDir);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Ensure GPX dir error: {ex.Message}");
        }
    }

    /// <summary>
    /// Updates custom paths (desktop only).
    /// </summary>
    public static void SetCustomPaths(string? pmtilesDir, string? demDir, string? gpxDir = null)
    {
        if (!CanConfigurePaths) return;

        _customPmTilesDir = string.IsNullOrWhiteSpace(pmtilesDir) ? null : pmtilesDir.Trim();
        _customDemDir = string.IsNullOrWhiteSpace(demDir) ? null : demDir.Trim();
        if (gpxDir != null)
        {
            _customGpxDir = string.IsNullOrWhiteSpace(gpxDir) ? null : gpxDir.Trim();
        }
        _cachedLayers = null;

        SaveSettings();
        EnsureDirectoriesExist();
        ConfigChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Updates custom GPX / tracks directory (desktop only).
    /// </summary>
    public static void SetCustomGpxDirectory(string? gpxDir)
    {
        if (!CanConfigurePaths) return;

        _customGpxDir = string.IsNullOrWhiteSpace(gpxDir) ? null : gpxDir.Trim();
        SaveSettings();
        EnsureDirectoriesExist();
        ConfigChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Resets paths to platform defaults.
    /// </summary>
    public static void ResetPathsToDefault()
    {
        if (!CanConfigurePaths) return;

        _customPmTilesDir = null;
        _customDemDir = null;
        _customGpxDir = null;
        _cachedLayers = null;

        SaveSettings();
        EnsureDirectoriesExist();
        ConfigChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Forces a refresh of discovered files and configurations.
    /// </summary>
    public static void Refresh()
    {
        _cachedLayers = null;
        DemService.ClearMemoryCache();
        ConfigChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Returns all candidate directories where PMTiles files may be located.
    /// On Android, checks Documents/PointedHorizons, Download/PointedHorizons, and subfolders.
    /// On Windows, strictly restricted to the configured/default PMTiles directory.
    /// </summary>
    public static List<string> GetPmTilesCandidateDirectories()
    {
        var dirs = new List<string>();
        var primary = PmTilesDirectory;
        if (!string.IsNullOrEmpty(primary)) dirs.Add(primary);

        if (IsAndroid)
        {
            try
            {
                var baseDir = GetAndroidBaseDirectory();
                if (!string.IsNullOrEmpty(baseDir))
                {
                    dirs.Add(baseDir);
                    dirs.Add(Path.Combine(baseDir, "pmtiles"));
                }

                string[] androidRoots =
                [
                    "/storage/emulated/0/Documents/PointedHorizons",
                    "/storage/emulated/0/Download/PointedHorizons",
                    "/storage/emulated/0/PointedHorizons",
                    "/storage/emulated/0/Documents",
                    "/storage/emulated/0/Download",
                    "/storage/emulated/0",
                    "/sdcard/Documents/PointedHorizons",
                    "/sdcard/Download/PointedHorizons",
                    "/sdcard/PointedHorizons",
                    "/sdcard/Documents",
                    "/sdcard/Download",
                    "/sdcard"
                ];

                foreach (var root in androidRoots)
                {
                    dirs.Add(Path.Combine(root, "pmtiles"));
                    dirs.Add(root);
                }

                // Check external storage volumes (/storage/XXXX-XXXX)
                try
                {
                    var storageDir = new DirectoryInfo("/storage");
                    if (storageDir.Exists)
                    {
                        foreach (var sub in storageDir.GetDirectories())
                        {
                            if (!sub.Name.Equals("emulated", StringComparison.OrdinalIgnoreCase) &&
                                !sub.Name.Equals("self", StringComparison.OrdinalIgnoreCase))
                            {
                                var sdPath = sub.FullName;
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons", "pmtiles"));
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons", "pmtiles"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons", "pmtiles"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "pmtiles"));
                                dirs.Add(sdPath);
                            }
                        }
                    }
                }
                catch { }
            }
            catch { }

            lock (_additionalSearchDirsLock)
            {
                foreach (var addDir in _additionalSearchDirectories)
                {
                    dirs.Add(addDir);
                    dirs.Add(Path.Combine(addDir, "pmtiles"));
                }
            }
        }

        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Returns all candidate directories where DEM (.hgt, .zip) and companion peak/point files may be located.
    /// On Windows, strictly restricted to the configured/default DEM directory.
    /// </summary>
    public static List<string> GetDemCandidateDirectories()
    {
        var dirs = new List<string>();
        var primary = DemDirectory;
        if (!string.IsNullOrEmpty(primary))
        {
            dirs.Add(primary);
            var pointsSub = Path.Combine(primary, "points");
            if (Directory.Exists(pointsSub)) dirs.Add(pointsSub);
            var peaksSub = Path.Combine(primary, "peaks");
            if (Directory.Exists(peaksSub)) dirs.Add(peaksSub);
        }

        if (IsAndroid)
        {
            try
            {
                var baseDir = GetAndroidBaseDirectory();
                if (!string.IsNullOrEmpty(baseDir))
                {
                    dirs.Add(baseDir);
                    dirs.Add(Path.Combine(baseDir, "dem"));
                    dirs.Add(Path.Combine(baseDir, "points"));
                    dirs.Add(Path.Combine(baseDir, "peaks"));
                }

                string[] androidRoots =
                [
                    "/storage/emulated/0/Documents/PointedHorizons",
                    "/storage/emulated/0/Download/PointedHorizons",
                    "/storage/emulated/0/PointedHorizons",
                    "/storage/emulated/0/Documents",
                    "/storage/emulated/0/Download",
                    "/storage/emulated/0",
                    "/sdcard/Documents/PointedHorizons",
                    "/sdcard/Download/PointedHorizons",
                    "/sdcard/PointedHorizons",
                    "/sdcard/Documents",
                    "/sdcard/Download",
                    "/sdcard"
                ];

                foreach (var root in androidRoots)
                {
                    dirs.Add(Path.Combine(root, "dem"));
                    dirs.Add(Path.Combine(root, "points"));
                    dirs.Add(Path.Combine(root, "peaks"));
                    dirs.Add(root);
                }

                // Check external storage volumes (/storage/XXXX-XXXX)
                try
                {
                    var storageDir = new DirectoryInfo("/storage");
                    if (storageDir.Exists)
                    {
                        foreach (var sub in storageDir.GetDirectories())
                        {
                            if (!sub.Name.Equals("emulated", StringComparison.OrdinalIgnoreCase) &&
                                !sub.Name.Equals("self", StringComparison.OrdinalIgnoreCase))
                            {
                                var sdPath = sub.FullName;
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons", "dem"));
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons", "points"));
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons", "peaks"));
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons", "dem"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons", "dem"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "dem"));
                                dirs.Add(Path.Combine(sdPath, "points"));
                                dirs.Add(Path.Combine(sdPath, "peaks"));
                                dirs.Add(sdPath);
                            }
                        }
                    }
                }
                catch { }
            }
            catch { }
        }

        lock (_additionalSearchDirsLock)
        {
            foreach (var addDir in _additionalSearchDirectories)
            {
                dirs.Add(addDir);
                dirs.Add(Path.Combine(addDir, "dem"));
                dirs.Add(Path.Combine(addDir, "points"));
                dirs.Add(Path.Combine(addDir, "peaks"));
            }
        }

        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Returns all candidate directories where GPX, TCX, and FIT track files may be located.
    /// Strictly restricted to Documents/PointedHorizons/gpx and Documents/gpx folders.
    /// </summary>
    public static List<string> GetGpxCandidateDirectories()
    {
        var dirs = new List<string>();
        var primary = GpxDirectory;
        if (!string.IsNullOrEmpty(primary)) dirs.Add(primary);

        if (IsAndroid)
        {
            try
            {
                var baseDir = GetAndroidBaseDirectory();
                if (!string.IsNullOrEmpty(baseDir))
                {
                    dirs.Add(Path.Combine(baseDir, "gpx"));
                }

                // Strictly allow only public Documents/PointedHorizons/gpx and Documents/gpx
                string[] androidDocRoots =
                [
                    "/storage/emulated/0/Documents/PointedHorizons/gpx",
                    "/storage/emulated/0/Documents/gpx",
                    "/sdcard/Documents/PointedHorizons/gpx",
                    "/sdcard/Documents/gpx"
                ];

                foreach (var docDir in androidDocRoots)
                {
                    dirs.Add(docDir);
                }

                // Check external storage volumes strictly for Documents/PointedHorizons/gpx and Documents/gpx
                try
                {
                    var storageDir = new DirectoryInfo("/storage");
                    if (storageDir.Exists)
                    {
                        foreach (var sub in storageDir.GetDirectories())
                        {
                            if (!sub.Name.Equals("emulated", StringComparison.OrdinalIgnoreCase) &&
                                !sub.Name.Equals("self", StringComparison.OrdinalIgnoreCase))
                            {
                                var sdPath = sub.FullName;
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons", "gpx"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "gpx"));
                            }
                        }
                    }
                }
                catch { }
            }
            catch { }
        }
        else
        {
            try
            {
                if (!string.IsNullOrEmpty(DefaultPhotinoGpxDir)) dirs.Add(DefaultPhotinoGpxDir);
            }
            catch { }
        }

        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Resolves the absolute path to a PMTiles file across all candidate directories.
    /// </summary>
    public static string? ResolvePmTileFilePath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        // If resolving bundled style files, ensure the primary deployed copy is updated before resolving
        if (string.Equals(fileName, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var targetDir = PmTilesDirectory;
                DeployBundledTopoStyleTo(targetDir);
                var deployed = Path.Combine(targetDir, fileName);
                if (File.Exists(deployed))
                {
                    return deployed;
                }
            }
            catch { }
        }

        foreach (var dir in GetPmTilesCandidateDirectories())
        {
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate)) return candidate;

            try
            {
                var dirInfo = new DirectoryInfo(dir);
                var match = dirInfo.GetFiles()
                    .FirstOrDefault(f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase));
                if (match != null && File.Exists(match.FullName))
                {
                    return match.FullName;
                }
            }
            catch { }
        }

        if (string.Equals(fileName, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var targetDir = PmTilesDirectory;
                DeployBundledTopoStyleTo(targetDir);
                var deployed = Path.Combine(targetDir, fileName);
                if (File.Exists(deployed))
                {
                    return deployed;
                }
            }
            catch { }
        }

        return null;
    }

    /// <summary>
    /// Scans the PMTiles directory and public storage folders for all available *.pmtiles files.
    /// </summary>
    public static List<PmTileFileInfo> GetAvailablePmTileFiles()
    {
        var result = new List<PmTileFileInfo>();
        if (!IsPmTilesSupported) return result;

        try
        {
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var dir in GetPmTilesCandidateDirectories())
            {
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if (!dirInfo.Exists) continue;

                    var files = dirInfo.GetFiles()
                        .Where(f => f.Name.EndsWith(".pmtiles", StringComparison.OrdinalIgnoreCase));

                    foreach (var file in files)
                    {
                        if (!seenNames.Add(file.Name)) continue;

                        var isValidArchive = false;
                        string? formatError = null;
                        try
                        {
                            using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            var header = new byte[8];
                            var bytesRead = fs.Read(header, 0, 8);
                            if (bytesRead >= 7 &&
                                header[0] == 0x50 && header[1] == 0x4D && header[2] == 0x54 &&
                                header[3] == 0x69 && header[4] == 0x6C && header[5] == 0x65 && header[6] == 0x73)
                            {
                                isValidArchive = true;
                            }
                            else if (bytesRead >= 6 && header[0] == 0x53 && header[1] == 0x51 && header[2] == 0x4C && header[3] == 0x69)
                            {
                                formatError = "MBTiles (SQLite) format - must be converted to PMTiles";
                            }
                            else
                            {
                                formatError = "Invalid PMTiles magic bytes";
                            }
                        }
                        catch (Exception ex)
                        {
                            formatError = ex.Message;
                        }

                        result.Add(new PmTileFileInfo
                        {
                            FileName = file.Name,
                            FullPath = file.FullName,
                            SizeBytes = file.Length,
                            LastModified = file.LastWriteTime,
                            IsValidArchive = isValidArchive,
                            ArchiveFormatError = formatError
                        });
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetAvailablePmTileFiles error: {ex.Message}");
        }

        return [.. result.OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Clears the in-memory cached PMTiles layers so subsequent requests re-scan available files from disk.
    /// </summary>
    public static void ClearLayersCache()
    {
        _cachedLayers = null;
    }

    /// <summary>
    /// Gets the current user configuration for layered PMTiles.
    /// Synchronizes with currently available files on disk.
    /// </summary>
    public static List<PmTileLayerConfig> GetConfiguredLayers(bool forceRescan = false)
    {
        if (!IsPmTilesSupported) return [];
        EnsureSettingsLoaded();
        if (!forceRescan && _cachedLayers != null && _cachedLayers.Count > 0) return _cachedLayers;

        var available = GetAvailablePmTileFiles();
        var layers = new List<PmTileLayerConfig>();

        // 1. Try loading saved configuration from disk file first
        var loadedFromDisk = false;
        try
        {
            var settingsDir = GetSettingsDirectory();
            if (!string.IsNullOrEmpty(settingsDir))
            {
                var layersFile = Path.Combine(settingsDir, "pmtiles_layers.json");
                if (File.Exists(layersFile))
                {
                    var json = File.ReadAllText(layersFile);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var saved = JsonSerializer.Deserialize<List<PmTileLayerConfig>>(json);
                        if (saved != null)
                        {
                            layers = saved;
                            loadedFromDisk = true;
                        }
                    }
                }
            }
        }
        catch { }

        // 2. Fall back to localStorage
        if (!loadedFromDisk)
        {
            try
            {
                var json = GetLocalStorageItem(SettingsStorageKey + "_layers");
                if (!string.IsNullOrEmpty(json))
                {
                    var saved = JsonSerializer.Deserialize<List<PmTileLayerConfig>>(json);
                    if (saved != null)
                    {
                        layers = saved;
                    }
                }
            }
            catch { }
        }

        // Migration from legacy behavior where all files on disk were auto-dumped into layers as disabled
        try
        {
            var settingsDir = GetSettingsDirectory();
            if (!string.IsNullOrEmpty(settingsDir))
            {
                var v3Marker = Path.Combine(settingsDir, "pmtiles_layers_v3.marker");
                if (!File.Exists(v3Marker))
                {
                    if (layers.Any(l => l.IsEnabled))
                    {
                        layers = layers.Where(l => l.IsEnabled).ToList();
                        for (var i = 0; i < layers.Count; i++) layers[i].Order = i;
                    }
                    var json = JsonSerializer.Serialize(layers);
                    var layersFile = Path.Combine(settingsDir, "pmtiles_layers.json");
                    File.WriteAllText(layersFile, json);
                    File.WriteAllText(v3Marker, DateTime.UtcNow.ToString("O"));
                }
            }
        }
        catch { }

        // Remove layers for files that no longer exist (if available files were discovered)
        if (available.Count > 0)
        {
            layers.RemoveAll(l => !available.Any(a => string.Equals(a.FileName, l.FileName, StringComparison.OrdinalIgnoreCase)));
        }

        if (layers.Count == 0 && available.Count > 0 && !loadedFromDisk)
        {
            // First run on brand new install without prior configuration: pick the first available layer
            layers.Add(new PmTileLayerConfig
            {
                FileName = available[0].FileName,
                IsEnabled = true,
                Opacity = 1.0,
                Order = 0
            });
        }

        _cachedLayers = [.. layers.OrderBy(l => l.Order)];
        return _cachedLayers;
    }

    /// <summary>
    /// Saves the PMTiles layer configurations.
    /// </summary>
    public static void SaveConfiguredLayers(List<PmTileLayerConfig> layers)
    {
        _cachedLayers = [.. layers.OrderBy(l => l.Order)];
        try
        {
            var json = JsonSerializer.Serialize(_cachedLayers);
            var settingsDir = GetSettingsDirectory();
            if (!string.IsNullOrEmpty(settingsDir))
            {
                var layersFile = Path.Combine(settingsDir, "pmtiles_layers.json");
                File.WriteAllText(layersFile, json);
            }
            SetLocalStorageItem(SettingsStorageKey + "_layers", json);
        }
        catch { }

        ConfigChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Scans candidate PMTiles directories for all available *.json style files.
    /// </summary>
    public static List<string> GetAvailableStyleFiles()
    {
        var result = new List<string>();
        if (!IsPmTilesSupported) return result;

        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in GetPmTilesCandidateDirectories())
            {
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if (!dirInfo.Exists) continue;

                    foreach (var file in dirInfo.GetFiles())
                    {
                        if (file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && seen.Add(file.Name))
                        {
                            result.Add(file.Name);
                        }
                    }
                }
                catch { }
            }
            // Always ensure default light and dark styles are available as options if bundled
            if (HasBundledTopoStyle() && seen.Add(DefaultStyleFileName))
            {
                result.Add(DefaultStyleFileName);
            }
            if (HasBundledTopoStyleDark() && seen.Add(DefaultDarkStyleFileName))
            {
                result.Add(DefaultDarkStyleFileName);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetAvailableStyleFiles error: {ex.Message}");
        }

        return [.. result.OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Gets whether a bundled copy of topo_style.json is available as an embedded resource or next to the executable.
    /// </summary>
    public static bool HasBundledTopoStyle()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir) && File.Exists(Path.Combine(baseDir, DefaultStyleFileName)))
            {
                return true;
            }

            var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(appDomainBase) && File.Exists(Path.Combine(appDomainBase, DefaultStyleFileName)))
            {
                return true;
            }

            var asm = typeof(OfflineDataService).Assembly;
            var resNames = asm.GetManifestResourceNames();
            if (resNames.Any(n => n.EndsWith(DefaultStyleFileName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        catch { }

        return false;
    }

    /// <summary>
    /// Gets whether a bundled copy of topo_style_dark.json is available as an embedded resource or next to the executable.
    /// </summary>
    public static bool HasBundledTopoStyleDark()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir) && File.Exists(Path.Combine(baseDir, DefaultDarkStyleFileName)))
            {
                return true;
            }

            var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(appDomainBase) && File.Exists(Path.Combine(appDomainBase, DefaultDarkStyleFileName)))
            {
                return true;
            }

            var asm = typeof(OfflineDataService).Assembly;
            var resNames = asm.GetManifestResourceNames();
            if (resNames.Any(n => n.EndsWith(DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        catch { }

        return false;
    }

    /// <summary>
    /// Reads and returns the content of the bundled topo_style.json file from the application base directory or embedded resources.
    /// Always selects whichever copy is newer (highest version number) and updates outdated local files.
    /// </summary>
    public static string? GetBundledTopoStyleJson()
    {
        try
        {
            string? embeddedContent = null;
            var asm = typeof(OfflineDataService).Assembly;
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(DefaultStyleFileName, StringComparison.OrdinalIgnoreCase));
            if (resName != null)
            {
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    embeddedContent = reader.ReadToEnd()?.Trim();
                }
            }

            var embeddedVersion = GetTopoStyleVersion(embeddedContent);

            string? fileContent = null;
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                var candidate = Path.Combine(baseDir, DefaultStyleFileName);
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) fileContent = text.Trim();
                }
            }

            if (fileContent == null)
            {
                var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(appDomainBase))
                {
                    var candidate = Path.Combine(appDomainBase, DefaultStyleFileName);
                    if (File.Exists(candidate))
                    {
                        var text = File.ReadAllText(candidate);
                        if (!string.IsNullOrWhiteSpace(text)) fileContent = text.Trim();
                    }
                }
            }

            var fileVersion = GetTopoStyleVersion(fileContent);

            // Always prefer whichever content is newer!
            if (!string.IsNullOrEmpty(embeddedContent) && (string.IsNullOrEmpty(fileContent) || embeddedVersion >= fileVersion))
            {
                if (!string.IsNullOrEmpty(baseDir) && !string.IsNullOrEmpty(embeddedContent))
                {
                    try
                    {
                        var candidate = Path.Combine(baseDir, DefaultStyleFileName);
                        if (File.Exists(candidate) && fileVersion < embeddedVersion)
                        {
                            File.WriteAllText(candidate, embeddedContent);
                        }
                    }
                    catch { }
                }
                return embeddedContent;
            }

            if (!string.IsNullOrEmpty(fileContent))
            {
                return fileContent;
            }

            return embeddedContent;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetBundledTopoStyleJson error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Reads and returns the content of the bundled topo_style_dark.json file from the application base directory or embedded resources.
    /// Always selects whichever copy is newer (highest version number) and updates outdated local files.
    /// </summary>
    public static string? GetBundledTopoStyleDarkJson()
    {
        try
        {
            string? embeddedContent = null;
            var asm = typeof(OfflineDataService).Assembly;
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase));
            if (resName != null)
            {
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    embeddedContent = reader.ReadToEnd()?.Trim();
                }
            }

            var embeddedVersion = GetTopoStyleVersion(embeddedContent);

            string? fileContent = null;
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                var candidate = Path.Combine(baseDir, DefaultDarkStyleFileName);
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) fileContent = text.Trim();
                }
            }

            if (fileContent == null)
            {
                var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(appDomainBase))
                {
                    var candidate = Path.Combine(appDomainBase, DefaultDarkStyleFileName);
                    if (File.Exists(candidate))
                    {
                        var text = File.ReadAllText(candidate);
                        if (!string.IsNullOrWhiteSpace(text)) fileContent = text.Trim();
                    }
                }
            }

            var fileVersion = GetTopoStyleVersion(fileContent);

            // Always prefer whichever content is newer!
            if (!string.IsNullOrEmpty(embeddedContent) && (string.IsNullOrEmpty(fileContent) || embeddedVersion >= fileVersion))
            {
                if (!string.IsNullOrEmpty(baseDir) && !string.IsNullOrEmpty(embeddedContent))
                {
                    try
                    {
                        var candidate = Path.Combine(baseDir, DefaultDarkStyleFileName);
                        if (File.Exists(candidate) && fileVersion < embeddedVersion)
                        {
                            File.WriteAllText(candidate, embeddedContent);
                        }
                    }
                    catch { }
                }
                return embeddedContent;
            }

            if (!string.IsNullOrEmpty(fileContent))
            {
                return fileContent;
            }

            return embeddedContent;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetBundledTopoStyleDarkJson error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Gets the version number of the specified style file (0 if untracked/unversioned).
    /// </summary>
    public static int GetStyleFileVersion(string fileName)
    {
        try
        {
            var path = ResolvePmTileFilePath(fileName);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return GetTopoStyleVersion(File.ReadAllText(path));
            }
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Deploys the bundled topo_style.json and topo_style_dark.json files to the specified target directory if they do not already exist there,
    /// or overwrites them if the bundled version is newer than the existing file in storage or if forced.
    /// </summary>
    public static void DeployBundledTopoStyleTo(string targetDirectory, bool force = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(targetDirectory)) return;
            if (!Directory.Exists(targetDirectory))
            {
                // Never create M:\ directories
                if (targetDirectory.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase)) return;
                Directory.CreateDirectory(targetDirectory);
            }

            DeploySingleBundledStyle(targetDirectory, DefaultStyleFileName, GetBundledTopoStyleJson(), force);
            DeploySingleBundledStyle(targetDirectory, DefaultDarkStyleFileName, GetBundledTopoStyleDarkJson(), force);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] DeployBundledTopoStyleTo error: {ex.Message}");
        }
    }

    private static void DeploySingleBundledStyle(string targetDirectory, string fileName, string? bundledContent, bool force)
    {
        if (string.IsNullOrEmpty(bundledContent)) return;
        var targetFile = Path.Combine(targetDirectory, fileName);
        var bundledVersion = GetTopoStyleVersion(bundledContent);

        if (File.Exists(targetFile))
        {
            var existingContent = File.ReadAllText(targetFile);
            var existingVersion = GetTopoStyleVersion(existingContent);

            if (force || bundledVersion > existingVersion ||
                !string.Equals(bundledContent.Trim(), existingContent.Trim(), StringComparison.Ordinal))
            {
                File.WriteAllText(targetFile, bundledContent);
                Debug.WriteLine($"[OfflineDataService] Updated {targetFile} from version {existingVersion} to bundled version {bundledVersion}");
            }
            return;
        }

        File.WriteAllText(targetFile, bundledContent);
        Debug.WriteLine($"[OfflineDataService] Deployed bundled {fileName} to: {targetFile}");
    }

    public static int GetTopoStyleVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("metadata", out var meta))
            {
                if (meta.TryGetProperty("pointedhorizons:style_version", out var phv))
                {
                    if (phv.ValueKind == System.Text.Json.JsonValueKind.Number && phv.TryGetInt32(out var v1))
                        return v1;
                    if (phv.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(phv.GetString(), out var vs1))
                        return vs1;
                }
                if (meta.TryGetProperty("style_version", out var sv))
                {
                    if (sv.ValueKind == System.Text.Json.JsonValueKind.Number && sv.TryGetInt32(out var v2))
                        return v2;
                    if (sv.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(sv.GetString(), out var vs2))
                        return vs2;
                }
                if (meta.TryGetProperty("version", out var mv))
                {
                    if (mv.ValueKind == System.Text.Json.JsonValueKind.Number && mv.TryGetInt32(out var v3))
                        return v3;
                    if (mv.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(mv.GetString(), out var vs3))
                        return vs3;
                }
            }

            if (doc.RootElement.TryGetProperty("version", out var rv))
            {
                if (rv.ValueKind == System.Text.Json.JsonValueKind.Number && rv.TryGetInt32(out var vRoot))
                    return vRoot;
                if (rv.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(rv.GetString(), out var vsRoot))
                    return vsRoot;
            }
        }
        catch
        {
            // Fallback to regex
            var match = System.Text.RegularExpressions.Regex.Match(json, @"""(?:pointedhorizons:style_version|style_version)""\s*:\s*(\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var v))
                return v;

            var rootMatch = System.Text.RegularExpressions.Regex.Match(json, @"""version""\s*:\s*(\d+)");
            if (rootMatch.Success && int.TryParse(rootMatch.Groups[1].Value, out var rv))
                return rv;
        }
        return 0;
    }

    /// <summary>
    /// Reads and returns the content of the currently selected style JSON file, if any.
    /// Defaults to the bundled or deployed topo_style.json when SelectedStyleFile is topo_style.json or default.
    /// Returns null if explicitly set to none.
    /// </summary>
    public static string? GetSelectedStyleJson()
    {
        if (!IsPmTilesSupported) return null;
        var styleFile = SelectedStyleFile;
        if (string.IsNullOrWhiteSpace(styleFile) || string.Equals(styleFile, "none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var isDefaultLight = string.Equals(styleFile, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase);
            var isDefaultDark = string.Equals(styleFile, DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase);

            if (isDefaultLight || isDefaultDark)
            {
                DeployBundledTopoStyleTo(PmTilesDirectory);
            }

            var path = ResolvePmTileFilePath(styleFile);
            if (string.IsNullOrEmpty(path))
            {
                path = Path.Combine(PmTilesDirectory, styleFile);
            }
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    // Guard: If this is default light or dark, verify that loaded content is not older than bundled!
                    if (isDefaultLight || isDefaultDark)
                    {
                        var onDiskVersion = GetTopoStyleVersion(text);
                        var bundledContent = isDefaultLight ? GetBundledTopoStyleJson() : GetBundledTopoStyleDarkJson();
                        var bundledVersion = GetTopoStyleVersion(bundledContent);
                        if (!string.IsNullOrEmpty(bundledContent) && (bundledVersion > onDiskVersion ||
                            (bundledVersion == onDiskVersion && !string.Equals(bundledContent.Trim(), text.Trim(), StringComparison.Ordinal))))
                        {
                            try
                            {
                                File.WriteAllText(path, bundledContent);
                            }
                            catch { }
                            return bundledContent.Trim();
                        }
                    }
                    return text.Trim();
                }
            }

            if (isDefaultLight)
            {
                var bundled = GetBundledTopoStyleJson();
                if (!string.IsNullOrWhiteSpace(bundled))
                {
                    return bundled.Trim();
                }
            }
            else if (isDefaultDark)
            {
                var bundled = GetBundledTopoStyleDarkJson();
                if (!string.IsNullOrWhiteSpace(bundled))
                {
                    return bundled.Trim();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetSelectedStyleJson error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Builds a full configuration payload for the JavaScript map runtime,
    /// including enabled PMTiles layers, selected style filename, style JSON content,
    /// and local tile server base URL.
    /// </summary>
    public static object GetPmTilesConfigPayload()
    {
        if (!IsPmTilesSupported)
        {
            return new
            {
                layers = new List<object>(),
                styleFileName = (string?)null,
                styleUrl = (string?)null,
                styleJson = (string?)null,
                tileServerBase = string.Empty
            };
        }

        EnsureSettingsLoaded();

        var layers = GetConfiguredLayers().Where(l => l.IsEnabled).OrderBy(l => l.Order).Select(l => new
        {
            fileName = l.FileName,
            url = LocalTileServer.GetPmTileUrl(l.FileName),
            opacity = l.Opacity,
            isEnabled = l.IsEnabled,
            order = l.Order
        }).ToList();

        var styleFile = SelectedStyleFile;
        var styleJson = GetSelectedStyleJson();

        return new
        {
            layers = layers,
            styleFileName = styleFile,
            styleUrl = !string.IsNullOrEmpty(styleFile) ? LocalTileServer.GetPmTileUrl(styleFile) : null,
            styleJson = styleJson,
            tileServerBase = LocalTileServer.GetBaseUrl()
        };
    }

    /// <summary>
    /// Checks for a local DEM file matching tileKey in candidate DEM directories (.hgt, .zip, .hgt.zip).
    /// </summary>
    public static string? FindLocalDemFile(string tileKey)
    {
        if (!IsPmTilesSupported) return null;
        if (string.IsNullOrWhiteSpace(tileKey)) return null;

        try
        {
            var raw = tileKey.Trim();
            var clean = raw;
            while (clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                   clean.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase))
            {
                clean = Path.GetFileNameWithoutExtension(clean);
            }

            string[] candidateExtensions = [".hgt", ".HGT", ".zip", ".ZIP", ".hgt.zip", ".HGT.ZIP", ".HGT.zip"];
            var candidatePrefixes = new[]
            {
                clean,
                clean.ToUpperInvariant(),
                clean.ToLowerInvariant(),
                raw,
                raw.ToUpperInvariant(),
                raw.ToLowerInvariant()
            }.Distinct(StringComparer.Ordinal).ToList();

            foreach (var dir in GetDemCandidateDirectories())
            {
                try
                {
                    foreach (var prefix in candidatePrefixes)
                    {
                        foreach (var ext in candidateExtensions)
                        {
                            var path = Path.Combine(dir, $"{prefix}{ext}");
                            if (File.Exists(path)) return path;
                        }

                        var directPath = Path.Combine(dir, prefix);
                        if (File.Exists(directPath) &&
                            (directPath.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase) ||
                             directPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                        {
                            return directPath;
                        }
                    }

                    var dirInfo = new DirectoryInfo(dir);
                    if (dirInfo.Exists)
                    {
                        var match = dirInfo.GetFiles()
                            .FirstOrDefault(f => (f.Name.StartsWith(clean, StringComparison.OrdinalIgnoreCase) ||
                                                  f.Name.StartsWith(raw, StringComparison.OrdinalIgnoreCase)) &&
                                                 (f.Name.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase) ||
                                                  f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)));
                        if (match != null && File.Exists(match.FullName))
                        {
                            return match.FullName;
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] FindLocalDemFile error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Caches downloaded DEM bytes to the local DEM folder.
    /// </summary>
    public static async Task SaveDownloadedDemAsync(string tileKey, byte[] hgtBytes)
    {
        if (!IsPmTilesSupported) return;
        if (string.IsNullOrWhiteSpace(tileKey) || hgtBytes == null || hgtBytes.Length == 0) return;

        try
        {
            var raw = tileKey.Trim();
            var clean = raw;
            while (clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                   clean.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase))
            {
                clean = Path.GetFileNameWithoutExtension(clean);
            }
            clean = clean.ToUpperInvariant();

            var targetDirs = new List<string>();

            // 1. If DEM was already known in a candidate directory, keep it there
            var demPath = FindLocalDemFile(tileKey);
            if (!string.IsNullOrEmpty(demPath))
            {
                var demDir = Path.GetDirectoryName(demPath);
                if (!string.IsNullOrEmpty(demDir)) targetDirs.Add(demDir);
            }

            // 2. Primary configured/default DEM directory
            var primary = DemDirectory;
            if (!string.IsNullOrEmpty(primary)) targetDirs.Add(primary);

            if (IsAndroid)
            {
                // Platform writable fallbacks on Android if primary fails
                try
                {
                    var personal = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                    if (!string.IsNullOrEmpty(personal)) targetDirs.Add(Path.Combine(personal, "PointedHorizons", "dem"));
                }
                catch { }

                try
                {
                    var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (!string.IsNullOrEmpty(appData)) targetDirs.Add(Path.Combine(appData, "PointedHorizons", "dem"));
                }
                catch { }
            }

            foreach (var dir in targetDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(dir))
                    {
                        // Never create M:\ directories
                        if (dir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(dir);
                    }

                    var savePath = Path.Combine(dir, $"{clean}.hgt");
                    if (!File.Exists(savePath) || new FileInfo(savePath).Length == 0)
                    {
                        await File.WriteAllBytesAsync(savePath, hgtBytes);
                        Debug.WriteLine($"[OfflineDataService] Cached downloaded DEM to: {savePath}");
                        return;
                    }
                }
                catch (Exception exDir)
                {
                    Debug.WriteLine($"[OfflineDataService] Unable to save DEM to {dir}: {exDir.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Failed to cache downloaded DEM: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks for a local companion peaks file (.peaks.gpx, .hgt.peaks.gpx, .gpx)
    /// matching tileKey in candidate DEM directories.
    /// </summary>
    public static string? FindLocalPeaksFile(string tileKey)
    {
        if (!IsPmTilesSupported) return null;
        if (string.IsNullOrWhiteSpace(tileKey)) return null;

        try
        {
            var raw = tileKey.Trim();
            var clean = raw;
            while (clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                   clean.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase))
            {
                clean = Path.GetFileNameWithoutExtension(clean);
            }

            // 1. Gather all candidate directories to check.
            // Check the directory where the DEM file itself was found FIRST!
            var dirs = new List<string>();

            var demPath = FindLocalDemFile(tileKey);
            if (!string.IsNullOrEmpty(demPath))
            {
                var demDir = Path.GetDirectoryName(demPath);
                if (!string.IsNullOrEmpty(demDir))
                {
                    dirs.Add(demDir);
                    dirs.Add(Path.Combine(demDir, "points"));
                    dirs.Add(Path.Combine(demDir, "peaks"));
                    var parentDir = Path.GetDirectoryName(demDir);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        dirs.Add(Path.Combine(parentDir, "points"));
                        dirs.Add(Path.Combine(parentDir, "peaks"));
                    }
                }
            }

            dirs.AddRange(GetDemCandidateDirectories());
            var candidateDirs = dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            string[] candidateExtensions =
            [
                ".peaks.gpx",
                ".PEAKS.GPX",
                ".Peaks.Gpx",
                ".hgt.peaks.gpx",
                ".HGT.PEAKS.GPX",
                ".HGT.peaks.gpx",
                "_peaks.gpx",
                "_PEAKS.GPX",
                "-peaks.gpx",
                "-PEAKS.GPX",
                ".gpx",
                ".GPX",
                ".hgt.gpx",
                ".HGT.GPX"
            ];

            var candidatePrefixes = new[]
            {
                clean,
                clean.ToUpperInvariant(),
                clean.ToLowerInvariant(),
                raw,
                raw.ToUpperInvariant(),
                raw.ToLowerInvariant()
            }.Distinct(StringComparer.Ordinal).ToList();

            foreach (var dir in candidateDirs)
            {
                try
                {
                    // Direct file existence check - DO NOT check Directory.Exists(dir) first,
                    // as Scoped Storage on Android can return false for Directory.Exists while
                    // File.Exists on direct child paths succeeds!
                    foreach (var prefix in candidatePrefixes)
                    {
                        foreach (var ext in candidateExtensions)
                        {
                            var path = Path.Combine(dir, $"{prefix}{ext}");
                            if (File.Exists(path)) return path;
                        }
                    }

                    // Directory scan fallback (case-insensitive for Android Linux filesystems)
                    var dirInfo = new DirectoryInfo(dir);
                    if (dirInfo.Exists)
                    {
                        var files = dirInfo.GetFiles();
                        foreach (var prefix in candidatePrefixes)
                        {
                            var match = files.FirstOrDefault(f =>
                                f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                (f.Name.EndsWith(".peaks.gpx", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".hgt.peaks.gpx", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase)));

                            if (match != null && File.Exists(match.FullName))
                            {
                                return match.FullName;
                            }
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] FindLocalPeaksFile error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Gets the count of companion peak files (.peaks.gpx) present across candidate local DEM directories.
    /// </summary>
    public static int GetLocalPeaksFileCount()
    {
        if (!IsPmTilesSupported) return 0;
        try
        {
            var count = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in GetDemCandidateDirectories())
            {
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if (!dirInfo.Exists) continue;
                    foreach (var file in dirInfo.GetFiles())
                    {
                        if ((file.Name.EndsWith(".peaks.gpx", StringComparison.OrdinalIgnoreCase) ||
                             file.Name.EndsWith(".hgt.peaks.gpx", StringComparison.OrdinalIgnoreCase)) &&
                            seen.Add(file.Name))
                        {
                            count++;
                        }
                    }
                }
                catch { }
            }
            return count;
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Caches downloaded .peaks.gpx companion content to the local DEM folder.
    /// </summary>
    public static async Task SaveDownloadedPeaksAsync(string tileKey, string gpxContent)
    {
        if (!IsPmTilesSupported) return;
        if (string.IsNullOrWhiteSpace(tileKey) || string.IsNullOrWhiteSpace(gpxContent)) return;

        try
        {
            var raw = tileKey.Trim();
            var clean = raw;
            while (clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                   clean.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase))
            {
                clean = Path.GetFileNameWithoutExtension(clean);
            }
            clean = clean.ToUpperInvariant();

            var targetDirs = new List<string>();

            // 1. Prefer directory where the DEM file was found (side-by-side)
            var demPath = FindLocalDemFile(tileKey);
            if (!string.IsNullOrEmpty(demPath))
            {
                var demDir = Path.GetDirectoryName(demPath);
                if (!string.IsNullOrEmpty(demDir)) targetDirs.Add(demDir);
            }

            // 2. Primary configured/default DEM directory
            var primary = DemDirectory;
            if (!string.IsNullOrEmpty(primary)) targetDirs.Add(primary);

            if (IsAndroid)
            {
                // Platform writable fallbacks on Android if primary fails
                try
                {
                    var personal = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                    if (!string.IsNullOrEmpty(personal)) targetDirs.Add(Path.Combine(personal, "PointedHorizons", "dem"));
                }
                catch { }

                try
                {
                    var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (!string.IsNullOrEmpty(appData)) targetDirs.Add(Path.Combine(appData, "PointedHorizons", "dem"));
                }
                catch { }
            }

            foreach (var dir in targetDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(dir))
                    {
                        // Never create M:\ directories
                        if (dir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(dir);
                    }

                    var savePath = Path.Combine(dir, $"{clean}.peaks.gpx");
                    await File.WriteAllTextAsync(savePath, gpxContent);
                    Debug.WriteLine($"[OfflineDataService] Cached downloaded peaks GPX to: {savePath}");
                    return;
                }
                catch (Exception exDir)
                {
                    Debug.WriteLine($"[OfflineDataService] Unable to save peaks GPX to {dir}: {exDir.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Failed to cache downloaded peaks GPX: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the count of DEM files present across candidate local DEM directories.
    /// </summary>
    public static int GetLocalDemFileCount()
    {
        if (!IsPmTilesSupported) return 0;
        try
        {
            var count = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in GetDemCandidateDirectories())
            {
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if (!dirInfo.Exists) continue;
                    foreach (var file in dirInfo.GetFiles())
                    {
                        if ((file.Name.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase) ||
                             file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) &&
                            seen.Add(file.Name))
                        {
                            count++;
                        }
                    }
                }
                catch { }
            }
            return count;
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Gets the base directory containing the offline dem, pmtiles, and gpx folders on Android.
    /// </summary>
    public static string AndroidBaseDirectory => GetAndroidBaseDirectory();

    private static string GetAndroidBaseDirectory()
    {
        if (!string.IsNullOrEmpty(_androidBaseDir)) return _androidBaseDir;

        // Try public Documents directory first on Android (/storage/emulated/0/Documents/PointedHorizons)
        try
        {
            const string publicDocs = "/storage/emulated/0/Documents/PointedHorizons";
            if (Directory.Exists("/storage/emulated/0/Documents"))
            {
                if (!Directory.Exists(publicDocs))
                {
                    try { Directory.CreateDirectory(publicDocs); } catch { }
                }
                if (Directory.Exists(publicDocs))
                {
                    _androidBaseDir = publicDocs;
                    return publicDocs;
                }
            }
        }
        catch { }

        // Try standard user documents / personal folder
        try
        {
            var personal = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            if (!string.IsNullOrEmpty(personal))
            {
                var target = Path.Combine(personal, "PointedHorizons");
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
                _androidBaseDir = target;
                return target;
            }
        }
        catch { }

        try
        {
            var myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(myDocs))
            {
                var target = Path.Combine(myDocs, "PointedHorizons");
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
                _androidBaseDir = target;
                return target;
            }
        }
        catch { }

        // Fallback to local app data
        try
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PointedHorizons");
            if (!Directory.Exists(fallback)) Directory.CreateDirectory(fallback);
            _androidBaseDir = fallback;
            return fallback;
        }
        catch { }

        return string.Empty;
    }

    /// <summary>
    /// Gets the persistent application data directory for storing application configuration,
    /// track caches, and settings files on disk across Windows and Android.
    /// Returns empty string in Browser/WASM environments where local disk I/O is unavailable.
    /// </summary>
    public static string GetSettingsDirectory()
    {
        if (OperatingSystem.IsBrowser()) return string.Empty;

        if (IsAndroid)
        {
            return AndroidBaseDirectory;
        }

        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                var target = Path.Combine(appData, "PointedHorizons");
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
                return target;
            }
        }
        catch { }

        try
        {
            var myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(myDocs))
            {
                var target = Path.Combine(myDocs, "PointedHorizons");
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
                return target;
            }
        }
        catch { }

        return string.Empty;
    }

    private static void LoadSettings()
    {
        // 1. Try loading settings from local disk file first (available synchronously before DOM/JS bridge is ready)
        var diskLoaded = false;
        try
        {
            var settingsDir = GetSettingsDirectory();
            if (!string.IsNullOrEmpty(settingsDir))
            {
                var settingsFile = Path.Combine(settingsDir, "pmtiles_settings.json");
                if (File.Exists(settingsFile))
                {
                    var json = File.ReadAllText(settingsFile);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("pmtilesDir", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = pProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                if (dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customPmTilesDir = null;
                                }
                                else
                                {
                                    _customPmTilesDir = dir.Trim();
                                }
                            }
                        }
                        if (root.TryGetProperty("demDir", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = dProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                if (dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customDemDir = null;
                                }
                                else
                                {
                                    _customDemDir = dir.Trim();
                                }
                            }
                        }
                        if (root.TryGetProperty("gpxDir", out var gProp) && gProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = gProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                var oldDocsGpx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PointedHorizons", "gpx");
                                if (string.Equals(dir.Trim(), oldDocsGpx, StringComparison.OrdinalIgnoreCase) ||
                                    dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customGpxDir = null;
                                }
                                else
                                {
                                    _customGpxDir = dir.Trim();
                                }
                            }
                        }
                        diskLoaded = true;
                    }
                }

                var styleFile = Path.Combine(settingsDir, "pmtiles_style.txt");
                if (File.Exists(styleFile))
                {
                    var style = File.ReadAllText(styleFile).Trim();
                    if (!string.IsNullOrWhiteSpace(style))
                    {
                        _selectedStyleFile = style;
                    }
                    diskLoaded = true;
                }
            }
        }
        catch { }

        // 2. Try loading settings from localStorage as fallback / web platform persistence
        try
        {
            object? test = Interop.ExecuteJavaScript("typeof localStorage !== 'undefined' ? 'ok' : 'no'");
            if (test?.ToString() == "ok")
            {
                if (string.IsNullOrEmpty(_selectedStyleFile))
                {
                    var savedStyle = GetLocalStorageItem(SettingsStorageKey + "_style");
                    if (!string.IsNullOrWhiteSpace(savedStyle))
                    {
                        _selectedStyleFile = savedStyle.Trim();
                    }
                }

                if (!IsAndroid && string.IsNullOrEmpty(_customPmTilesDir))
                {
                    var json = GetLocalStorageItem(SettingsStorageKey);
                    if (!string.IsNullOrEmpty(json))
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("pmtilesDir", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = pProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                if (dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customPmTilesDir = null;
                                }
                                else
                                {
                                    _customPmTilesDir = dir.Trim();
                                }
                            }
                        }
                        if (root.TryGetProperty("demDir", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = dProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                if (dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customDemDir = null;
                                }
                                else
                                {
                                    _customDemDir = dir.Trim();
                                }
                            }
                        }
                        if (root.TryGetProperty("gpxDir", out var gProp) && gProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = gProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir))
                            {
                                var oldDocsGpx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PointedHorizons", "gpx");
                                if (string.Equals(dir.Trim(), oldDocsGpx, StringComparison.OrdinalIgnoreCase) ||
                                    dir.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    dir.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _customGpxDir = null;
                                }
                                else
                                {
                                    _customGpxDir = dir.Trim();
                                }
                            }
                        }
                    }
                }

                if (string.Equals(_selectedStyleFile, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(_selectedStyleFile, "Default (topo_style.json)", StringComparison.OrdinalIgnoreCase))
                {
                    _selectedStyleFile = AutoStyleSettingValue;
                }

                _settingsLoaded = true;
                return;
            }
        }
        catch { }

        if (diskLoaded)
        {
            if (string.Equals(_selectedStyleFile, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_selectedStyleFile, "Default (topo_style.json)", StringComparison.OrdinalIgnoreCase))
            {
                _selectedStyleFile = AutoStyleSettingValue;
            }
            _settingsLoaded = true;
        }
    }

    private static void SaveSettings()
    {
        try
        {
            var data = new Dictionary<string, string?>
            {
                ["pmtilesDir"] = _customPmTilesDir,
                ["demDir"] = _customDemDir,
                ["gpxDir"] = _customGpxDir
            };
            var json = JsonSerializer.Serialize(data);

            var settingsDir = GetSettingsDirectory();
            if (!string.IsNullOrEmpty(settingsDir))
            {
                var settingsFile = Path.Combine(settingsDir, "pmtiles_settings.json");
                File.WriteAllText(settingsFile, json);
            }

            if (!IsAndroid)
            {
                SetLocalStorageItem(SettingsStorageKey, json);
            }
        }
        catch { }
    }

    private static string? GetLocalStorageItem(string key)
    {
        try
        {
            object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", key);
            return val?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static void SetLocalStorageItem(string key, string value)
    {
        try
        {
            Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", key, value);
        }
        catch { }
    }
}
