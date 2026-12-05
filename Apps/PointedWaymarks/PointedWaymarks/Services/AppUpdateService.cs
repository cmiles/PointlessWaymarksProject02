#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PointedWaymarks.Services
{
    public class SoftwareReleaseEntry
    {
        public string? ApplicationName { get; set; }
        public string? InstallerFileName { get; set; }
        public string? InstallerFileSha1 { get; set; }
        public string? InstallerBaseName { get; set; }
        public string? ApplicationVersion { get; set; }
        public string? InstallerUrl { get; set; }
    }

    public class InstalledVersionInfo
    {
        public string? VersionString { get; set; }
        public DateTime? VersionDate { get; set; }
        public string? FoundFilePath { get; set; }
        public string? FoundDirectory { get; set; }
        public List<string> ProbedDirectories { get; set; } = [];
        public string SearchPattern { get; set; } = "PublishVersion--*.txt";
    }

    public class AppUpdateCheckResult
    {
        public bool HasUpdate { get; set; }
        public bool IsAndroid { get; set; }
        public bool IsBrowser { get; set; }
        public string? InstalledVersionString { get; set; }
        public DateTime? InstalledVersionDate { get; set; }
        public string? FoundVersionFilePath { get; set; }
        public string? FoundDirectory { get; set; }
        public List<string> ProbedDirectories { get; set; } = [];
        public string SearchPattern { get; set; } = "PublishVersion--*.txt";
        public SoftwareReleaseEntry? AvailableRelease { get; set; }
        public DateTime? RemoteVersionDate { get; set; }
        public string? Message { get; set; }
        public bool IsDevelopmentOrPortableMode { get; set; }
        public string? DownloadedFilePath { get; set; }
    }

    public static class AppUpdateService
    {
        public const string SoftwareListUrl =
            "https://software.pointlesswaymarks.com/Software/PointlessWaymarksSoftwareList.json";

        public const string WindowsApplicationName = "Pointless Waymarks-Pointed Waymarks Win-Setup";
        public const string WindowsInstallerBaseName = "PointlessWaymarks-PointedWaymarksWin-Setup";

        public const string VersionSearchPattern = "PublishVersion--*.txt";

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        public static bool IsAndroidPlatform => false;

        public static string TargetApplicationName => WindowsApplicationName;
        public static string TargetInstallerBaseName => WindowsInstallerBaseName;

        /// <summary>
        /// Collects candidate directories where the application binary and installer marker files may reside.
        /// Prioritizes Environment.ProcessPath to correctly locate the install folder in single-file self-extracting executables.
        /// </summary>
        public static List<string> GetProbeDirectories()
        {
            var dirs = new List<string>();

            void TryAddDir(string? rawPath)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) return;
                try
                {
                    var path = rawPath.Trim('"', ' ');
                    var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        dir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        if (Directory.Exists(dir) && !dirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
                        {
                            dirs.Add(dir);
                        }
                    }
                }
                catch
                {
                }
            }

            // 1. Process Path (essential for .NET single-file self-extracting executables where BaseDirectory points to %TEMP%\.net)
            try
            {
                TryAddDir(Environment.ProcessPath);
            }
            catch
            {
            }

            // 2. MainModule FileName fallback
            try
            {
                using var proc = Process.GetCurrentProcess();
                TryAddDir(proc.MainModule?.FileName);
            }
            catch
            {
            }

            // 3. AppContext.BaseDirectory and subfolders
            try
            {
                TryAddDir(AppContext.BaseDirectory);
                TryAddDir(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
            }
            catch
            {
            }

            // 4. AppDomain.CurrentDomain.BaseDirectory and subfolders
            try
            {
                TryAddDir(AppDomain.CurrentDomain.BaseDirectory);
                TryAddDir(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot"));
            }
            catch
            {
            }

            // 5. Current Working Directory and subfolders
            try
            {
                TryAddDir(Directory.GetCurrentDirectory());
                TryAddDir(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
            }
            catch
            {
            }

            // 6. Entry and Executing Assembly locations (if available)
            try
            {
                TryAddDir(Assembly.GetEntryAssembly()?.Location);
                TryAddDir(Assembly.GetExecutingAssembly()?.Location);
            }
            catch
            {
            }

            // 7. Known Windows installation directory fallbacks (useful when running from IDE/Debug or portable mode)
            try
            {
                var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localApp))
                {
                    TryAddDir(Path.Combine(localApp, "Programs", "PointlessWaymarksPointedWaymarksWin"));
                }

                var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(progFiles))
                {
                    TryAddDir(Path.Combine(progFiles, "PointlessWaymarksPointedWaymarksWin"));
                }
            }
            catch
            {
            }

            return dirs;
        }

        private static readonly string[] DateFormats =
        [
            "yyyy-MM-dd-HH-mm",
            "yyyy-MM-dd-HH-mm-ss",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH-mm-ss",
            "yyyy-MM-dd"
        ];

        /// <summary>
        /// Reads the installed PublishVersion--*.txt file by probing candidate application directories,
        /// falling back to assembly informational version on mobile/embedded environments.
        /// </summary>
        public static InstalledVersionInfo GetInstalledVersion()
        {
            var info = new InstalledVersionInfo
            {
                SearchPattern = VersionSearchPattern,
                ProbedDirectories = GetProbeDirectories()
            };

            foreach (var dir in info.ProbedDirectories)
            {
                try
                {
                    var files = Directory.GetFiles(dir, VersionSearchPattern);
                    if (files is { Length: > 0 })
                    {
                        var newest = files.OrderByDescending(f => f).First();
                        info.FoundFilePath = newest;
                        info.FoundDirectory = dir;

                        var rawName = Path.GetFileNameWithoutExtension(newest);
                        var stamp = rawName.StartsWith("PublishVersion--", StringComparison.OrdinalIgnoreCase)
                            ? rawName.Substring("PublishVersion--".Length).Trim()
                            : rawName.Trim();
                        info.VersionString = stamp;

                        if (DateTime.TryParseExact(stamp, DateFormats, CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out var dt))
                        {
                            info.VersionDate = dt;
                        }
                        else if (DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        {
                            info.VersionDate = dt;
                        }
                        else
                        {
                            try
                            {
                                var content = File.ReadAllText(newest).Trim();
                                if (!string.IsNullOrEmpty(content))
                                {
                                    if (DateTime.TryParseExact(content, DateFormats, CultureInfo.InvariantCulture,
                                            DateTimeStyles.None, out dt) ||
                                        DateTime.TryParse(content, CultureInfo.InvariantCulture, DateTimeStyles.None,
                                            out dt))
                                    {
                                        info.VersionDate = dt;
                                        info.VersionString = content;
                                    }
                                }
                            }
                            catch
                            {
                            }
                        }

                        if (info.VersionDate.HasValue)
                        {
                            return info;
                        }
                    }
                }
                catch
                {
                }
            }

            // Fallback: Check assembly informational / version attributes (useful for WebAssembly & Blazor)
            try
            {
                var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(infoVer))
                {
                    var plusIdx = infoVer.IndexOf('+');
                    var rawVer = plusIdx > 0 ? infoVer.Substring(0, plusIdx).Trim() : infoVer.Trim();

                    if (DateTime.TryParseExact(rawVer, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                            out var parsedDt) ||
                        DateTime.TryParse(rawVer, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedDt))
                    {
                        info.VersionString = rawVer;
                        info.VersionDate = parsedDt;
                        return info;
                    }
                }
            }
            catch
            {
            }

            return info;
        }

        public static DateTime? ParseRemoteVersion(string? rawVersion)
        {
            if (string.IsNullOrWhiteSpace(rawVersion)) return null;

            if (DateTime.TryParse(rawVersion, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return dt;
            }

            if (DateTime.TryParseExact(rawVersion, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out dt))
            {
                return dt;
            }

            return null;
        }

        /// <summary>
        /// Checks the remote software list for newer releases of PointedWaymarks.
        /// </summary>
        public static async Task<AppUpdateCheckResult> CheckForUpdatesAsync()
        {
            var isBrowser = OperatingSystem.IsBrowser();

            var installed = GetInstalledVersion();
            var probeSummary = installed.ProbedDirectories.Count > 0
                ? string.Join("; ", installed.ProbedDirectories)
                : "(none)";

            var isDevMode = string.IsNullOrEmpty(installed.VersionString) || !installed.VersionDate.HasValue;

            var result = new AppUpdateCheckResult
            {
                IsAndroid = false,
                IsBrowser = isBrowser,
                InstalledVersionString = installed.VersionString,
                InstalledVersionDate = installed.VersionDate,
                FoundVersionFilePath = installed.FoundFilePath,
                FoundDirectory = installed.FoundDirectory,
                ProbedDirectories = installed.ProbedDirectories,
                SearchPattern = installed.SearchPattern,
                IsDevelopmentOrPortableMode = isDevMode
            };

            if (isBrowser)
            {
                result.HasUpdate = false;
                result.Message =
                    "Pointed Waymarks Web runs live in the browser and updates automatically on page reload.";
                return result;
            }

            try
            {
                var json = await _httpClient.GetStringAsync(SoftwareListUrl);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var releases = JsonSerializer.Deserialize<List<SoftwareReleaseEntry>>(json, options);

                if (releases == null || releases.Count == 0)
                {
                    result.HasUpdate = false;
                    result.Message = isDevMode
                        ? $"No version marker matching '{installed.SearchPattern}' found in probed directories: [{probeSummary}]. Could not retrieve releases from update catalog."
                        : "Could not retrieve software releases list from server.";
                    return result;
                }

                var targetApp = TargetApplicationName;
                var targetBase = TargetInstallerBaseName;

                var matchingReleases = releases
                    .Where(r => string.Equals(r.ApplicationName, targetApp, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.InstallerBaseName, targetBase, StringComparison.OrdinalIgnoreCase))
                    .Select(r => new { Release = r, ParsedDate = ParseRemoteVersion(r.ApplicationVersion) })
                    .Where(x => x.ParsedDate.HasValue)
                    .OrderByDescending(x => x.ParsedDate!.Value)
                    .ToList();

                var latest = matchingReleases.FirstOrDefault();
                if (latest == null)
                {
                    result.HasUpdate = false;
                    result.Message = isDevMode
                        ? $"No version marker matching '{installed.SearchPattern}' found in probed directories: [{probeSummary}]. No compatible releases found in the online catalog for {targetApp}."
                        : $"No compatible releases found in the online catalog for {targetApp}.";
                    return result;
                }

                result.AvailableRelease = latest.Release;
                result.RemoteVersionDate = latest.ParsedDate!.Value;

                if (isDevMode)
                {
                    result.HasUpdate = false;
                    result.Message =
                        $"No version marker matching '{installed.SearchPattern}' found in probed directories: [{probeSummary}]. Latest online version is {latest.Release.ApplicationVersion}.";
                }
                else if (latest.ParsedDate!.Value > installed.VersionDate!.Value)
                {
                    result.HasUpdate = true;
                    result.Message = $"Update available: {latest.Release.InstallerFileName}";
                }
                else
                {
                    result.HasUpdate = false;
                    result.Message = $"You are using the latest version ({installed.VersionString}).";
                }

                return result;
            }
            catch (Exception ex)
            {
                result.HasUpdate = false;
                result.Message = isDevMode
                    ? $"No version marker matching '{installed.SearchPattern}' found in probed directories: [{probeSummary}]. Error contacting update catalog: {ex.Message}"
                    : $"Error checking for updates: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Downloads the update package with progress reporting, verifies SHA-1,
        /// and launches the installer (Windows).
        /// </summary>
        public static async Task<string> DownloadAndExecuteInstallerAsync(
            SoftwareReleaseEntry release,
            IProgress<(long bytesDownloaded, long totalBytes, double percent)>? progress = null,
            Action<string>? statusCallback = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(release.InstallerUrl))
            {
                throw new InvalidOperationException("Installer URL is missing from the release entry.");
            }

            var fileName = release.InstallerFileName;
            if (string.IsNullOrWhiteSpace(fileName))
            {
                try
                {
                    fileName = Path.GetFileName(new Uri(release.InstallerUrl).LocalPath);
                }
                catch
                {
                }
            }

            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = "PointlessWaymarks-PointedWaymarksWin-Setup.exe";
            }

            var targetFilePath = Path.Combine(Path.GetTempPath(), fileName);

            await ResilientDownloader.DownloadFileAsync(
                release.InstallerUrl,
                targetFilePath,
                release.InstallerFileSha1,
                progress,
                statusCallback,
                cancellationToken);

            statusCallback?.Invoke("Launching installer...");

            var psi = new ProcessStartInfo
            {
                FileName = targetFilePath,
                UseShellExecute = true
            };

            Process.Start(psi);

            // Give a short delay for installer process start, then exit so files update without lock
            await Task.Delay(500, cancellationToken);
            Environment.Exit(0);
            return targetFilePath;
        }
    }
}
