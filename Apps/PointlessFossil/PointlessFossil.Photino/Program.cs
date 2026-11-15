using OpenSilver.Photino;
using Photino.NET;
using PointlessFossil.Services;

namespace PointlessFossil.Photino;

internal class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var windowTitle = "Pointless Fossil";
        var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot", "favicon.ico");
        if (!File.Exists(iconPath)) iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");

        var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PointlessFossil");
        var webViewDataDir = Path.Combine(appDataDir, "WebView2");
        try { Directory.CreateDirectory(webViewDataDir); } catch { }

        var window = new PhotinoWindow()
            .SetTitle(windowTitle)
            .SetTemporaryFilesPath(webViewDataDir)
            .SetIconFile(File.Exists(iconPath) ? iconPath : "app.ico")
            .SetUseOsDefaultSize(true)
            .Center()
            .SetResizable(true)
            .SetLogVerbosity(0)
            .ConfigureOpenSilver<App>()
            .Load("wwwroot/index.html");

        FolderPickerService.CustomFolderPickerHandler = async (initialPath) =>
        {
            try
            {
                var defaultDir = string.IsNullOrWhiteSpace(initialPath) || !Directory.Exists(initialPath)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                    : initialPath;

                string[] folders = await window.ShowOpenFolderAsync("Select Fossil Repository Folder", defaultDir, false);
                if (folders is { Length: > 0 } && !string.IsNullOrWhiteSpace(folders[0]))
                {
                    return folders[0];
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Photino] ShowOpenFolder error: {ex.Message}");
            }
            return null;
        };

        window.WaitForClose();
    }
}
