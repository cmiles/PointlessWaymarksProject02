using System.Text.Json;
using PointlessWaymarks.CommonTools;
using PointlessWaymarks.CommonTools.S3;
using PointlessWaymarks.SpatialTools;

namespace PointlessWaymarks.FeatureIntersectionTags.Models;

public static class IntersectSettingTools
{
    private static readonly TaskQueue SettingsWriteQueue = new();

    public static async Task<FileInfo> SettingsFile(string? settingsFileFullName)
    {
        var settingsFile = string.IsNullOrWhiteSpace(settingsFileFullName)
            ? FileLocationTools.DefaultFeatureIntersectSettingsFile()
            : new FileInfo(settingsFileFullName);

        if (!settingsFile.Exists)
        {
            var blankSettings = new IntersectSettings();
            var serializedSettings =
                JsonSerializer.Serialize(blankSettings, JsonTools.WriteIndentedOptions);
            await File.WriteAllTextAsync(settingsFile.FullName, serializedSettings);
            settingsFile.Refresh();
        }

        return settingsFile;
    }

    public static async Task<IntersectSettings> ReadSettings(string? settingsFileFullName)
    {
        var settingsFile = await SettingsFile(settingsFileFullName);
        var json = FileAndFolderTools.ReadAllText(settingsFile.FullName);
        var settings = JsonSerializer.Deserialize<IntersectSettings>(json) ??
                       new IntersectSettings();
        ElevationService.StaticDemAddress = settings.DemStaticFilesAddress;
        return settings;
    }

    public static async Task WriteSettings(Func<IntersectSettings, IntersectSettings> settingsChanger,
        string? settingsFileFullName)
    {
        SettingsWriteQueue.Enqueue(async () =>
        {
            var settingsFile = await SettingsFile(settingsFileFullName);
            var settings = await ReadSettings(settingsFileFullName);
            settings = settingsChanger(settings);
            var serializedSettings = JsonSerializer.Serialize(settings, JsonTools.WriteIndentedOptions);

            await File.WriteAllTextAsync(settingsFile.FullName, serializedSettings);
        });
    }

    public static async Task WriteCalTopoApi(string calTopoApiKey, string? settingsFileFullName)
    {
        await WriteSettings(x =>
        {
            x.CalTopoApiKey = calTopoApiKey;
            return x;
        }, settingsFileFullName);
    }

    public static async Task WriteStaticDemAddress(string? staticDemAddress, string? settingsFileFullName)
    {
        await WriteSettings(x =>
        {
            x.DemStaticFilesAddress = staticDemAddress.TrimNullToEmpty();
            ElevationService.StaticDemAddress = x.DemStaticFilesAddress;
            return x;
        }, settingsFileFullName);
    }
}