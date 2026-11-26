#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;

namespace PointlessWaymarks.SiteViewerMaui.Services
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
        public List<string> ProbedLocations { get; set; } = [];
        public string SearchPattern { get; set; } = "PublishVersion--*.txt";
    }

    public class AppUpdateCheckResult
    {
        public bool HasUpdate { get; set; }
        public string? InstalledVersionString { get; set; }
        public DateTime? InstalledVersionDate { get; set; }
        public string? FoundVersionFilePath { get; set; }
        public List<string> ProbedLocations { get; set; } = [];
        public SoftwareReleaseEntry? AvailableRelease { get; set; }
        public DateTime? RemoteVersionDate { get; set; }
        public string? Message { get; set; }
        public bool IsDevelopmentOrUnversioned { get; set; }
    }

    public static class AppUpdateService
    {
        public const string SoftwareListUrl =
            "https://software.pointlesswaymarks.com/Software/PointlessWaymarksSoftwareList.json";

        public const string AndroidApplicationName = "com.pointlesswaymarks.siteviewermaui-Signed";
        public const string AndroidInstallerBaseName = "com.pointlesswaymarks.siteviewermaui-Signed";
        public const string VersionSearchPattern = "PublishVersion--*.txt";

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        public static readonly string[] DateFormats =
        [
            "yyyy-MM-dd-HH-mm",
            "yyyy-MM-dd-HH-mm-ss",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH-mm-ss",
            "yyyy-MM-dd"
        ];

        /// <summary>
        /// Platform-specific downloader handler for Android (saving to public Downloads via MediaStore and launching installer).
        /// Returns the local or content path to the saved APK.
        /// </summary>
        public static Func<SoftwareReleaseEntry, IProgress<(long bytesDownloaded, long totalBytes, double percent)>?, Action<string>?, CancellationToken, Task<string>>? AndroidDownloader { get; set; }

        public static bool TryParseVersionDate(string? raw, out DateTime result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            var clean = raw.Trim();
            var plusIdx = clean.IndexOf('+');
            if (plusIdx > 0)
            {
                clean = clean.Substring(0, plusIdx).Trim();
            }

            if (DateTime.TryParseExact(clean, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            {
                return true;
            }

            return DateTime.TryParse(clean, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
        }

        /// <summary>
        /// Reads the installed version by probing Android asset package (Resources\Raw\PublishVersion--*.txt),
        /// file system directories, AppInfo.Current.VersionString, and AssemblyInformationalVersion.
        /// </summary>
        public static InstalledVersionInfo GetInstalledVersion()
        {
            var info = new InstalledVersionInfo
            {
                SearchPattern = VersionSearchPattern
            };

            // 1. Probe Android Assets (Resources\Raw\PublishVersion--*.txt)
            try
            {
                var assets = Android.App.Application.Context.Assets;
                if (assets != null)
                {
                    info.ProbedLocations.Add("Android.Assets:/");
                    var rootFiles = assets.List("") ?? [];
                    var matchingAsset = rootFiles
                        .Where(f => f.StartsWith("PublishVersion--", StringComparison.OrdinalIgnoreCase) &&
                                    f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(f => f)
                        .FirstOrDefault();

                    if (!string.IsNullOrEmpty(matchingAsset))
                    {
                        info.FoundFilePath = $"[Android Asset] {matchingAsset}";
                        var rawName = Path.GetFileNameWithoutExtension(matchingAsset);
                        var stamp = rawName.StartsWith("PublishVersion--", StringComparison.OrdinalIgnoreCase)
                            ? rawName.Substring("PublishVersion--".Length).Trim()
                            : rawName.Trim();

                        info.VersionString = stamp;
                        if (TryParseVersionDate(stamp, out var assetDt))
                        {
                            info.VersionDate = assetDt;
                            return info;
                        }

                        // Try reading content of asset file
                        try
                        {
                            using var stream = assets.Open(matchingAsset);
                            using var reader = new StreamReader(stream);
                            var content = reader.ReadToEnd().Trim();
                            if (TryParseVersionDate(content, out var contentDt))
                            {
                                info.VersionString = content;
                                info.VersionDate = contentDt;
                                return info;
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[Update] Asset read note: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Update] Asset probe note: {ex.Message}");
            }

            // 2. Probe local file system directories
            var dirsToProbe = new List<string>();
            void TryAddDir(string? d)
            {
                if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d) && !dirsToProbe.Contains(d, StringComparer.OrdinalIgnoreCase))
                {
                    dirsToProbe.Add(d);
                }
            }

            try { TryAddDir(AppContext.BaseDirectory); } catch { }
            try { TryAddDir(AppDomain.CurrentDomain.BaseDirectory); } catch { }
            try { TryAddDir(FileSystem.Current.AppDataDirectory); } catch { }
            try { TryAddDir(FileSystem.Current.CacheDirectory); } catch { }

            foreach (var dir in dirsToProbe)
            {
                info.ProbedLocations.Add(dir);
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
                        if (TryParseVersionDate(stamp, out var dirDt))
                        {
                            info.VersionDate = dirDt;
                            return info;
                        }

                        try
                        {
                            var content = File.ReadAllText(newest).Trim();
                            if (TryParseVersionDate(content, out dirDt))
                            {
                                info.VersionString = content;
                                info.VersionDate = dirDt;
                                return info;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            // 3. Fallback: AppInfo.Current.VersionString (set by -p:ApplicationDisplayVersion=$timestamp)
            try
            {
                info.ProbedLocations.Add("AppInfo.Current.VersionString");
                var appVer = AppInfo.Current.VersionString;
                if (!string.IsNullOrWhiteSpace(appVer) && appVer != "1.0" && appVer != "1")
                {
                    if (TryParseVersionDate(appVer, out var appDt))
                    {
                        info.VersionString = appVer;
                        info.VersionDate = appDt;
                        info.FoundFilePath = "[AppInfo.Current.VersionString]";
                        return info;
                    }
                }
            }
            catch { }

            // 4. Fallback: AssemblyInformationalVersion (set by -p:InformationalVersion=$timestamp)
            try
            {
                info.ProbedLocations.Add("AssemblyInformationalVersion");
                var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(infoVer))
                {
                    if (TryParseVersionDate(infoVer, out var asmDt))
                    {
                        info.VersionString = infoVer.Split('+')[0].Trim();
                        info.VersionDate = asmDt;
                        info.FoundFilePath = "[AssemblyInformationalVersion]";
                        return info;
                    }
                }
            }
            catch { }

            return info;
        }

        /// <summary>
        /// Checks the remote software list for newer releases of PW Viewer (SiteViewer).
        /// </summary>
        public static async Task<AppUpdateCheckResult> CheckForUpdatesAsync()
        {
            var installed = GetInstalledVersion();
            var isUnversioned = string.IsNullOrEmpty(installed.VersionString) || !installed.VersionDate.HasValue;

            var result = new AppUpdateCheckResult
            {
                InstalledVersionString = installed.VersionString,
                InstalledVersionDate = installed.VersionDate,
                FoundVersionFilePath = installed.FoundFilePath,
                ProbedLocations = installed.ProbedLocations,
                IsDevelopmentOrUnversioned = isUnversioned
            };

            try
            {
                var json = await _httpClient.GetStringAsync(SoftwareListUrl);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var releases = JsonSerializer.Deserialize<List<SoftwareReleaseEntry>>(json, options);

                if (releases == null || releases.Count == 0)
                {
                    result.HasUpdate = false;
                    result.Message = "Could not retrieve software releases list from server.";
                    return result;
                }

                var matchingReleases = releases
                    .Where(r => string.Equals(r.ApplicationName, AndroidApplicationName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.InstallerBaseName, AndroidInstallerBaseName, StringComparison.OrdinalIgnoreCase))
                    .Select(r =>
                    {
                        TryParseVersionDate(r.ApplicationVersion, out var d);
                        return new { Release = r, ParsedDate = (DateTime?) (d == default ? null : d) };
                    })
                    .Where(x => x.ParsedDate.HasValue)
                    .OrderByDescending(x => x.ParsedDate!.Value)
                    .ToList();

                var latest = matchingReleases.FirstOrDefault();
                if (latest == null)
                {
                    result.HasUpdate = false;
                    result.Message = $"No compatible releases found in the online catalog for {AndroidApplicationName}.";
                    return result;
                }

                result.AvailableRelease = latest.Release;
                result.RemoteVersionDate = latest.ParsedDate!.Value;

                if (isUnversioned)
                {
                    result.HasUpdate = false;
                    result.Message = $"Unversioned or development build. Latest release online is {latest.Release.ApplicationVersion}.";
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
                result.Message = $"Error checking for updates: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Downloads the APK and triggers the package installation process.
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

            if (AndroidDownloader != null)
            {
                return await AndroidDownloader(release, progress, statusCallback, cancellationToken);
            }

            throw new InvalidOperationException("Android downloader handler is not initialized.");
        }
    }
}
