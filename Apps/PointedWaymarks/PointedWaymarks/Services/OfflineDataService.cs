using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using OpenSilver;

namespace PointedWaymarks.Services;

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
    private const string SettingsStorageKey = "pointedwaymarks_offline_settings_v1";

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

            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pmtiles");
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

            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dem");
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
    public const string DefaultStyleDisplayName = "Default (topo_style.json)";
    public const string NoStyleOptionName = "(No Style / Raw Vector Layers)";

    /// <summary>
    /// Ensures that persistent settings have been loaded from localStorage if the JS environment is ready.
    /// </summary>
    public static void EnsureSettingsLoaded()
    {
        if (_settingsLoaded) return;
        LoadSettings();
    }

    /// <summary>
    /// Gets or sets the selected style JSON file name (located in the PMTiles directory or bundled).
    /// Defaults to topo_style.json. Returns null only if explicitly set to 'none' (raw vector tiles).
    /// </summary>
    public static string? SelectedStyleFile
    {
        get
        {
            EnsureSettingsLoaded();
            if (_selectedStyleFile == null)
            {
                var available = GetAvailableStyleFiles();
                var defaultStyle = available.FirstOrDefault(f => f.Equals(DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
                                ?? available.FirstOrDefault(f => f.Equals("arizona_style.json", StringComparison.OrdinalIgnoreCase));
                _selectedStyleFile = defaultStyle ?? DefaultStyleFileName;
            }
            if (string.Equals(_selectedStyleFile, "none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return string.IsNullOrWhiteSpace(_selectedStyleFile) ? DefaultStyleFileName : _selectedStyleFile;
        }
        set => SetSelectedStyleFile(value);
    }

    /// <summary>
    /// Sets the selected style file and persists to local storage.
    /// </summary>
    public static void SetSelectedStyleFile(string? fileName)
    {
        var normalized = string.IsNullOrWhiteSpace(fileName) ? DefaultStyleFileName : fileName.Trim();
        if (normalized.Equals(DefaultStyleDisplayName, StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals(DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
        {
            normalized = DefaultStyleFileName;
        }
        else if (normalized.Equals(NoStyleOptionName, StringComparison.OrdinalIgnoreCase) ||
                 normalized.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "none";
        }
        else if (normalized.StartsWith("(", StringComparison.Ordinal))
        {
            normalized = DefaultStyleFileName;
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
    /// Gets the default GPX/tracks folder on Photino (stored under MyDocuments\PointedHorizons\gpx).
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
                    return Path.Combine(docs, "PointedHorizons", "gpx");
                }
            }
            catch { }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gpx");
        }
    }

    /// <summary>
    /// Gets the active GPX / Tracks directory (.gpx, .tcx, .fit files).
    /// On Android, located beside 'dem' and 'pmtiles' inside the PointedHorizons base folder.
    /// On Photino, defaults to MyDocuments\PointedHorizons\gpx or user-configured folder.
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
                Directory.CreateDirectory(pmtilesDir);
            }
            DeployBundledTopoStyleTo(pmtilesDir);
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
                Directory.CreateDirectory(demDir);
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
    /// </summary>
    public static List<string> GetPmTilesCandidateDirectories()
    {
        var dirs = new List<string>();
        var primary = PmTilesDirectory;
        if (!string.IsNullOrEmpty(primary)) dirs.Add(primary);

        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                dirs.Add(baseDir);
                dirs.Add(Path.Combine(baseDir, "pmtiles"));
            }
        }
        catch { }

        try
        {
            var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(appDomainBase))
            {
                dirs.Add(appDomainBase);
                dirs.Add(Path.Combine(appDomainBase, "pmtiles"));
            }
        }
        catch { }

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
        }

        lock (_additionalSearchDirsLock)
        {
            foreach (var addDir in _additionalSearchDirectories)
            {
                dirs.Add(addDir);
                dirs.Add(Path.Combine(addDir, "pmtiles"));
            }
        }

        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Returns all candidate directories where DEM (.hgt, .zip) and companion peak/point files may be located.
    /// </summary>
    public static List<string> GetDemCandidateDirectories()
    {
        var dirs = new List<string>();
        var primary = DemDirectory;
        if (!string.IsNullOrEmpty(primary))
        {
            dirs.Add(primary);
            dirs.Add(Path.Combine(primary, "points"));
            dirs.Add(Path.Combine(primary, "peaks"));
            var parent = Path.GetDirectoryName(primary);
            if (!string.IsNullOrEmpty(parent))
            {
                dirs.Add(parent);
                dirs.Add(Path.Combine(parent, "dem"));
                dirs.Add(Path.Combine(parent, "points"));
                dirs.Add(Path.Combine(parent, "peaks"));
            }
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
                    dirs.Add(baseDir);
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
                    dirs.Add(Path.Combine(root, "gpx"));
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
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons", "gpx"));
                                dirs.Add(Path.Combine(sdPath, "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons", "gpx"));
                                dirs.Add(Path.Combine(sdPath, "Download", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons", "gpx"));
                                dirs.Add(Path.Combine(sdPath, "Documents", "PointedHorizons"));
                                dirs.Add(Path.Combine(sdPath, "gpx"));
                                dirs.Add(sdPath);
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

        lock (_additionalSearchDirsLock)
        {
            foreach (var addDir in _additionalSearchDirectories)
            {
                dirs.Add(addDir);
                dirs.Add(Path.Combine(addDir, "gpx"));
            }
        }

        return [.. dirs.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Resolves the absolute path to a PMTiles file across all candidate directories.
    /// </summary>
    public static string? ResolvePmTileFilePath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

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

        if (string.Equals(fileName, "topo_style.json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var targetDir = PmTilesDirectory;
                DeployBundledTopoStyleTo(targetDir);
                var deployed = Path.Combine(targetDir, "topo_style.json");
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
    /// Gets the current user configuration for layered PMTiles.
    /// Synchronizes with currently available files on disk.
    /// </summary>
    public static List<PmTileLayerConfig> GetConfiguredLayers()
    {
        if (!IsPmTilesSupported) return [];
        EnsureSettingsLoaded();
        if (_cachedLayers != null && _cachedLayers.Count > 0) return _cachedLayers;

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
                        if (saved != null && saved.Count > 0)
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

        // Remove layers for files that no longer exist (if available files were discovered)
        if (available.Count > 0)
        {
            layers.RemoveAll(l => !available.Any(a => string.Equals(a.FileName, l.FileName, StringComparison.OrdinalIgnoreCase)));

            // Add any newly discovered PMTiles files that weren't previously saved (disabled by default)
            var orderIndex = layers.Count > 0 ? layers.Max(l => l.Order) + 1 : 0;
            foreach (var file in available)
            {
                if (!layers.Any(l => string.Equals(l.FileName, file.FileName, StringComparison.OrdinalIgnoreCase)))
                {
                    layers.Add(new PmTileLayerConfig
                    {
                        FileName = file.FileName,
                        IsEnabled = layers.Count == 0, // Auto-enable first file if list was empty
                        Opacity = 1.0,
                        Order = orderIndex++
                    });
                }
            }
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
            // Always ensure topo_style.json is available as an option if bundled
            if (HasBundledTopoStyle() && seen.Add(DefaultStyleFileName))
            {
                result.Add(DefaultStyleFileName);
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
            if (!string.IsNullOrEmpty(baseDir) && File.Exists(Path.Combine(baseDir, "topo_style.json")))
            {
                return true;
            }

            var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(appDomainBase) && File.Exists(Path.Combine(appDomainBase, "topo_style.json")))
            {
                return true;
            }

            var asm = typeof(OfflineDataService).Assembly;
            var resNames = asm.GetManifestResourceNames();
            if (resNames.Any(n => n.EndsWith("topo_style.json", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        catch { }

        return false;
    }

    /// <summary>
    /// Reads and returns the content of the bundled topo_style.json file from the application base directory or embedded resources.
    /// </summary>
    public static string? GetBundledTopoStyleJson()
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                var candidate = Path.Combine(baseDir, "topo_style.json");
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                }
            }

            var appDomainBase = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(appDomainBase))
            {
                var candidate = Path.Combine(appDomainBase, "topo_style.json");
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                }
            }

            var asm = typeof(OfflineDataService).Assembly;
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("topo_style.json", StringComparison.OrdinalIgnoreCase));
            if (resName != null)
            {
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    var text = reader.ReadToEnd();
                    if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] GetBundledTopoStyleJson error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Deploys the bundled topo_style.json file to the specified target directory if it does not already exist there,
    /// or overwrites it if the bundled version is newer than the existing file in storage.
    /// </summary>
    public static void DeployBundledTopoStyleTo(string targetDirectory)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(targetDirectory)) return;
            if (!Directory.Exists(targetDirectory))
            {
                Directory.CreateDirectory(targetDirectory);
            }

            var targetFile = Path.Combine(targetDirectory, "topo_style.json");
            var bundledContent = GetBundledTopoStyleJson();
            if (string.IsNullOrEmpty(bundledContent)) return;

            if (File.Exists(targetFile))
            {
                var existingContent = File.ReadAllText(targetFile);
                var existingVersion = GetTopoStyleVersion(existingContent);
                var bundledVersion = GetTopoStyleVersion(bundledContent);

                if (bundledVersion > existingVersion)
                {
                    File.WriteAllText(targetFile, bundledContent);
                    Debug.WriteLine($"[OfflineDataService] Updated {targetFile} from version {existingVersion} to bundled version {bundledVersion}");
                }
                return;
            }

            File.WriteAllText(targetFile, bundledContent);
            Debug.WriteLine($"[OfflineDataService] Deployed bundled topo_style.json to: {targetFile}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] DeployBundledTopoStyleTo error: {ex.Message}");
        }
    }

    private static int GetTopoStyleVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("metadata", out var meta))
            {
                if (meta.TryGetProperty("pointedhorizons:style_version", out var phv) && phv.TryGetInt32(out var v1))
                    return v1;
                if (meta.TryGetProperty("style_version", out var sv) && sv.TryGetInt32(out var v2))
                    return v2;
                if (meta.TryGetProperty("version", out var mv) && mv.TryGetInt32(out var v3))
                    return v3;
            }
        }
        catch
        {
            // Fallback to regex
            var match = System.Text.RegularExpressions.Regex.Match(json, @"""(?:pointedhorizons:style_version|style_version)""\s*:\s*(\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var v))
                return v;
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
                    return text.Trim();
                }
            }

            if (string.Equals(styleFile, DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
            {
                var bundled = GetBundledTopoStyleJson();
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

            // 3. Platform writable fallbacks if primary fails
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

            foreach (var dir in targetDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(dir))
                    {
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
    /// Checks for a local companion peaks/points file (.peaks.json, .points.json, .hgt.points.json, etc.)
    /// matching tileKey in candidate DEM and points directories.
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
                ".peaks.json",
                ".PEAKS.JSON",
                ".Peaks.Json",
                ".points.json",
                ".POINTS.JSON",
                ".Points.Json",
                ".hgt.peaks.json",
                ".HGT.PEAKS.JSON",
                ".HGT.peaks.json",
                ".hgt.points.json",
                ".HGT.POINTS.JSON",
                ".HGT.points.json",
                "_peaks.json",
                "_PEAKS.JSON",
                "_points.json",
                "_POINTS.JSON",
                "-peaks.json",
                "-PEAKS.JSON",
                "-points.json",
                "-POINTS.JSON",
                ".peaks",
                ".PEAKS",
                ".points",
                ".POINTS",
                ".hgt.peaks",
                ".HGT.PEAKS",
                ".hgt.points",
                ".HGT.POINTS",
                ".json",
                ".JSON",
                ".hgt.json",
                ".HGT.JSON",
                ".HGT.json"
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
                                (f.Name.EndsWith(".peaks.json", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".points.json", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".hgt.peaks.json", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".hgt.points.json", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".peaks", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".points", StringComparison.OrdinalIgnoreCase) ||
                                 f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)));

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
    /// Gets the count of companion peak files (.peaks.json, .points.json) present across candidate local DEM directories.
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
                        if ((file.Name.EndsWith(".peaks.json", StringComparison.OrdinalIgnoreCase) ||
                             file.Name.EndsWith(".points.json", StringComparison.OrdinalIgnoreCase) ||
                             file.Name.EndsWith(".hgt.peaks.json", StringComparison.OrdinalIgnoreCase) ||
                             file.Name.EndsWith(".hgt.points.json", StringComparison.OrdinalIgnoreCase)) &&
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
    /// Caches downloaded .peaks.json companion content to the local DEM folder.
    /// </summary>
    public static async Task SaveDownloadedPeaksAsync(string tileKey, string jsonContent)
    {
        if (!IsPmTilesSupported) return;
        if (string.IsNullOrWhiteSpace(tileKey) || string.IsNullOrWhiteSpace(jsonContent)) return;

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

            // 3. Platform writable fallbacks if primary fails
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

            foreach (var dir in targetDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    var savePath = Path.Combine(dir, $"{clean}.peaks.json");
                    await File.WriteAllTextAsync(savePath, jsonContent);
                    Debug.WriteLine($"[OfflineDataService] Cached downloaded peaks JSON to: {savePath}");
                    return;
                }
                catch (Exception exDir)
                {
                    Debug.WriteLine($"[OfflineDataService] Unable to save peaks JSON to {dir}: {exDir.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OfflineDataService] Failed to cache downloaded peaks JSON: {ex.Message}");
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
                var target = Path.Combine(appData, "PointedWaymarks");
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
                var target = Path.Combine(myDocs, "PointedWaymarks");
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
                            if (!string.IsNullOrWhiteSpace(dir)) _customPmTilesDir = dir.Trim();
                        }
                        if (root.TryGetProperty("demDir", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = dProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir)) _customDemDir = dir.Trim();
                        }
                        if (root.TryGetProperty("gpxDir", out var gProp) && gProp.ValueKind == JsonValueKind.String)
                        {
                            var dir = gProp.GetString();
                            if (!string.IsNullOrWhiteSpace(dir)) _customGpxDir = dir.Trim();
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
        if (OperatingSystem.IsBrowser())
        {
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
                                if (!string.IsNullOrWhiteSpace(dir)) _customPmTilesDir = dir.Trim();
                            }
                            if (root.TryGetProperty("demDir", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                            {
                                var dir = dProp.GetString();
                                if (!string.IsNullOrWhiteSpace(dir)) _customDemDir = dir.Trim();
                            }
                            if (root.TryGetProperty("gpxDir", out var gProp) && gProp.ValueKind == JsonValueKind.String)
                            {
                                var dir = gProp.GetString();
                                if (!string.IsNullOrWhiteSpace(dir)) _customGpxDir = dir.Trim();
                            }
                        }
                    }

                    _settingsLoaded = true;
                    return;
                }
            }
            catch { }
        }

        if (diskLoaded)
        {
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

            if (OperatingSystem.IsBrowser())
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

