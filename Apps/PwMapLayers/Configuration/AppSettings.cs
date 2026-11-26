using System.Text.Json;
using System.Text.Json.Serialization;

namespace PwMapLayers.Configuration;

public class AppSettings
{
    private static readonly string SettingsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PointlessWaymarks", "PwMapLayers", "settings.json");

    public string OutputDir { get; set; } = @"M:\PointlessWaymarksPublications\pmtiles";
    public string DemDir { get; set; } = @"M:\PointlessWaymarksPublications\dem";
    public string OsmDir { get; set; } = @"M:\PointlessWaymarksPublications\osm";
    public string TempDir { get; set; } = Path.Combine(Path.GetTempPath(), "PwMapLayers");

    public string OverpassUrl { get; set; } = "https://overpass-api.de/api/interpreter";
    public double DefaultContourIntervalMeters { get; set; } = 12.192; // 40 feet
    public int DefaultMaxZoom { get; set; } = 12;
    public int DefaultMaxStateMinutes { get; set; } = 180;
    public bool OverwriteExisting { get; set; } = false;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings != null)
                {
                    settings.EnsureDefaults();
                    return settings;
                }
            }
        }
        catch
        {
            // Fallback to fresh defaults if corrupted
        }

        var fresh = new AppSettings();
        fresh.EnsureDefaults();
        return fresh;
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Warning] Failed to save settings: {ex.Message}");
        }
    }

    private void EnsureDefaults()
    {
        // Fallback paths if M:\ drive does not exist on this machine
        var defaultDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var fallbackBase = Path.Combine(defaultDocs, "PointlessWaymarks");

        if (!Directory.Exists(@"M:\") && OutputDir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase))
        {
            OutputDir = Path.Combine(fallbackBase, "pmtiles");
        }

        if (!Directory.Exists(@"M:\") && DemDir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase))
        {
            DemDir = Path.Combine(fallbackBase, "dem");
        }

        if (!Directory.Exists(@"M:\") && OsmDir.StartsWith(@"M:\", StringComparison.OrdinalIgnoreCase))
        {
            OsmDir = Path.Combine(fallbackBase, "osm");
        }

        if (string.IsNullOrWhiteSpace(TempDir))
        {
            TempDir = Path.Combine(Path.GetTempPath(), "PwMapLayers");
        }
    }
}
