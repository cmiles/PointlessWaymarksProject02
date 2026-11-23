using System;
using System.IO;
using System.Windows;
using PointedWaymarks.Services;

namespace PointedWaymarks
{
    public sealed partial class App : Application
    {
        public App()
        {
            var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
            try
            {
                File.AppendAllText(logPath, $"[{DateTime.Now}] App constructor started\n");
                this.InitializeComponent();
                File.AppendAllText(logPath, $"[{DateTime.Now}] App.InitializeComponent succeeded\n");

                // Initialize Theme and Storage Settings
                ThemeManager.Current.Initialize();
                File.AppendAllText(logPath, $"[{DateTime.Now}] ThemeManager.Initialize succeeded\n");
                OfflineDataService.Initialize();
                File.AppendAllText(logPath, $"[{DateTime.Now}] OfflineDataService.Initialize in App succeeded\n");

                var mainPage = new MainPage();
                File.AppendAllText(logPath, $"[{DateTime.Now}] MainPage instantiated\n");
                try
                {
                    this.RootVisual = mainPage;
                    File.AppendAllText(logPath, $"[{DateTime.Now}] RootVisual set to MainPage succeeded\n");
                }
                catch (Exception ex)
                {
                    File.AppendAllText(logPath, $"[{DateTime.Now}] EXCEPTION SETTING ROOTVISUAL: {ex}\n");
                    throw;
                }
            }
            catch (Exception ex)
            {
                File.AppendAllText(logPath, $"[{DateTime.Now}] EXCEPTION IN APP CONSTRUCTOR: {ex}\n");
                throw;
            }
        }
    }
}
