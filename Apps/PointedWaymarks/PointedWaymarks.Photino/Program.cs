using System;
using System.IO;
using OpenSilver.Photino;
using Photino.NET;
using PointedWaymarks.Services;

namespace PointedWaymarks.Photino
{
    internal class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var errPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.log");
                File.WriteAllText(errPath, $"[{DateTime.Now}] UNHANDLED DOMAIN EXCEPTION: {e.ExceptionObject}\n");
            };

            try
            {
                OfflineDataService.Initialize();
                LocalTileServer.StartServer();

                var windowTitle = "PointedWaymarks - GPX & Track Editor";
                var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot", "favicon.ico");
                if (!File.Exists(iconPath)) iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");

                var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PointedWaymarks");
                var webViewDataDir = Path.Combine(appDataDir, "WebView2");
                try { Directory.CreateDirectory(webViewDataDir); } catch { }

                var window = new PhotinoWindow()
                    .SetTitle(windowTitle)
                    .SetTemporaryFilesPath(webViewDataDir)
                    .SetSize(1400, 900)
                    .Center()
                    .SetResizable(true)
                    .SetLogVerbosity(0);

                if (File.Exists(iconPath))
                {
                    window.SetIconFile(iconPath);
                }

                window.ConfigureOpenSilver<App>()
                    .Load("wwwroot/index.html");

                window.WaitForClose();
            }
            catch (Exception ex)
            {
                var errPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.log");
                File.WriteAllText(errPath, $"[{DateTime.Now}] EXCEPTION IN MAIN: {ex}\n");
            }
        }
    }
}
