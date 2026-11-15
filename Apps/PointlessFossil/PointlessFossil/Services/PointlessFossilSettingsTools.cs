using System.Text.Json;
using PointlessFossil.Common;

namespace PointlessFossil.Services;

public static class PointlessFossilSettingsTools
{
    private static readonly TaskQueue Tasks = new();

    public static DirectoryInfo DefaultStorageDirectory()
    {
        try
        {
            var myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrWhiteSpace(myDocs) && Directory.Exists(myDocs))
            {
                var dir = new DirectoryInfo(Path.Combine(myDocs, "Pointless Waymarks Project"));
                if (!dir.Exists) dir.Create();
                dir.Refresh();
                return dir;
            }
        }
        catch { }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var fallback = new DirectoryInfo(Path.Combine(localAppData, "PointlessFossil"));
        if (!fallback.Exists) fallback.Create();
        fallback.Refresh();
        return fallback;
    }

    public static string RepositoriesListFile => Path.Combine(DefaultStorageDirectory().FullName, "PointlessFossilRepositories.txt");

    public static string SettingsFile => Path.Combine(DefaultStorageDirectory().FullName, "PointlessFossilSettings.txt");

    public static PointlessFossilSettings ReadSettings()
    {
        try
        {
            var settingsFile = new FileInfo(SettingsFile);
            if (!settingsFile.Exists)
            {
                var defaultSettings = new PointlessFossilSettings();
                File.WriteAllText(settingsFile.FullName, JsonSerializer.Serialize(defaultSettings));
                return defaultSettings;
            }

            var text = File.ReadAllText(settingsFile.FullName);
            return JsonSerializer.Deserialize<PointlessFossilSettings>(text) ?? new PointlessFossilSettings();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SettingsTools] ReadSettings error: {ex.Message}");
            return new PointlessFossilSettings();
        }
    }

    public static void WriteSettings(PointlessFossilSettings settings)
    {
        Tasks.Enqueue(async () =>
        {
            try
            {
                var settingsFile = new FileInfo(SettingsFile);
                if (settingsFile.Exists) settingsFile.Delete();
                await using var stream = File.Create(settingsFile.FullName);
                await JsonSerializer.SerializeAsync(stream, settings);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SettingsTools] WriteSettings error: {ex.Message}");
            }
        });
    }

    public static List<PointlessFossilSettingsRepositoryItem> ReadRepositoriesList()
    {
        var settingsFile = new FileInfo(RepositoriesListFile);

        if (settingsFile.Exists)
        {
            try
            {
                var text = File.ReadAllText(settingsFile.FullName);
                var lines = text.Split(["\r\n", "\r", "\n"], StringSplitOptions.RemoveEmptyEntries).ToList();

                var returnList = new List<PointlessFossilSettingsRepositoryItem>();

                foreach (var loopLine in lines)
                {
                    var lastSemicolonIndex = loopLine.LastIndexOf(';');
                    var settings = new PointlessFossilSettingsRepositoryItem();

                    if (lastSemicolonIndex < 0)
                    {
                        settings.TargetDirectory = loopLine.Trim();
                    }
                    else if (lastSemicolonIndex == 0 && loopLine.Length == 1)
                    {
                        continue;
                    }
                    else if (lastSemicolonIndex == 0)
                    {
                        settings.ViewName = loopLine.Substring(1).Trim();
                    }
                    else if (lastSemicolonIndex == loopLine.Length - 1)
                    {
                        settings.TargetDirectory = loopLine.Substring(0, lastSemicolonIndex).Trim();
                    }
                    else
                    {
                        settings.TargetDirectory = loopLine.Substring(0, lastSemicolonIndex).Trim();
                        settings.ViewName = loopLine.Substring(lastSemicolonIndex + 1).Trim();
                    }

                    if (string.IsNullOrWhiteSpace(settings.ViewName) && !string.IsNullOrWhiteSpace(settings.TargetDirectory))
                    {
                        try
                        {
                            var directoryInfo = new DirectoryInfo(settings.TargetDirectory);
                            settings.ViewName = directoryInfo.Name;
                        }
                        catch { }
                    }

                    returnList.Add(settings);
                }

                return returnList;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SettingsTools] ReadRepositoriesList error: {ex.Message}");
            }
        }

        try
        {
            File.WriteAllText(settingsFile.FullName, string.Empty);
        }
        catch { }

        return [];
    }

    public static void WriteRepositoriesList(List<PointlessFossilSettingsRepositoryItem> settings)
    {
        Tasks.Enqueue(async () =>
        {
            try
            {
                var settingsFile = new FileInfo(RepositoriesListFile);
                if (settingsFile.Exists) settingsFile.Delete();

                await File.WriteAllTextAsync(settingsFile.FullName,
                    string.Join(Environment.NewLine, settings.Select(x => x.SettingsString())));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SettingsTools] WriteRepositoriesList error: {ex.Message}");
            }
        });
    }
}
