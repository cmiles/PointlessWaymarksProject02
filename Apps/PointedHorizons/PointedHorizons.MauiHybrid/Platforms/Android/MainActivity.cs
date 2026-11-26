using Android.App;
using Android.Content.PM;
using Android.OS;
using Microsoft.Maui.ApplicationModel;

namespace PointedHorizons.MauiHybrid;

[Activity(Label = "Pointed Horizons", Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize)]
public class MainActivity : MauiAppCompatActivity
{
    private static bool _storagePermissionRequested;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Ensure the app does not render underneath the phone's status bar (time, battery, notifications)
        if (Window != null)
        {
            Window.SetStatusBarColor(Android.Graphics.Color.Rgb(15, 23, 42)); // Match dark theme top header (#0F172A)
            AndroidX.Core.View.WindowCompat.SetDecorFitsSystemWindows(Window, true);

            var contentView = Window.DecorView.FindViewById(Android.Resource.Id.Content);
            if (contentView != null)
            {
                contentView.SetFitsSystemWindows(true);
                AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(contentView,
                    new StatusBarInsetsListener());
            }
        }

        // Bridge storage permission checks to shared UI
        PointedHorizons.Services.StoragePermissionBridge.HasAllFilesAccess = () =>
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                return Android.OS.Environment.IsExternalStorageManager;
            }

            return true;
        };

        PointedHorizons.Services.StoragePermissionBridge.RequestAllFilesAccess = () =>
        {
            RequestManageAllFilesAccess(this);
        };

        InitializeOfflineStorage();
        PointedHorizons.Services.OfflineDataService.EnsureDirectoriesExist();
        AndroidAppUpdateHandler.Initialize();

        // Defer permission checks until after the splash screen has dismissed and the UI is active
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500);
            try
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await RequestStoragePermissionsAsync();
                    await RequestLocationPermissionsAsync();
                });
            }
            catch (System.Exception ex)
            {
                Android.Util.Log.Warn("MainActivity", $"Deferred permissions check note: {ex.Message}");
            }
        });
    }

    protected override void OnResume()
    {
        base.OnResume();

        // If the user was redirected to Settings to grant "All files access", refresh offline data when they return
        if (_storagePermissionRequested)
        {
            _storagePermissionRequested = false;
            _ = Task.Run(async () =>
            {
                await Task.Delay(1000); // Allow WebView and Activity window to resume focus
                try
                {
                    PointedHorizons.Services.OfflineDataService.EnsureDirectoriesExist();
                    PointedHorizons.Services.OfflineDataService.Refresh();
                }
                catch (System.Exception ex)
                {
                    Android.Util.Log.Warn("MainActivity", $"Post-permission refresh note: {ex.Message}");
                }
            });
        }
    }

    private static void InitializeOfflineStorage()
    {
        try
        {
            string? primaryTarget = null;

            // 1. Ensure public Documents: /storage/emulated/0/Documents/PointedHorizons
            try
            {
                var docs = Android.OS.Environment
                    .GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)?.AbsolutePath;
                if (!string.IsNullOrEmpty(docs))
                {
                    var candidate = System.IO.Path.Combine(docs, "PointedHorizons");
                    if (!System.IO.Directory.Exists(candidate)) System.IO.Directory.CreateDirectory(candidate);
                    var pmtiles = System.IO.Path.Combine(candidate, "pmtiles");
                    var dem = System.IO.Path.Combine(candidate, "dem");
                    var gpx = System.IO.Path.Combine(candidate, "gpx");
                    if (!System.IO.Directory.Exists(pmtiles)) System.IO.Directory.CreateDirectory(pmtiles);
                    if (!System.IO.Directory.Exists(dem)) System.IO.Directory.CreateDirectory(dem);
                    if (!System.IO.Directory.Exists(gpx)) System.IO.Directory.CreateDirectory(gpx);
                    primaryTarget = candidate;
                }
            }
            catch (System.Exception exDocs)
            {
                Android.Util.Log.Warn("MainActivity", $"Documents folder init note: {exDocs.Message}");
            }

            // 2. Also ensure public Download: /storage/emulated/0/Download/PointedHorizons
            try
            {
                var dl = Android.OS.Environment
                    .GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath;
                if (!string.IsNullOrEmpty(dl))
                {
                    var candidate = System.IO.Path.Combine(dl, "PointedHorizons");
                    if (!System.IO.Directory.Exists(candidate)) System.IO.Directory.CreateDirectory(candidate);
                    var pmtiles = System.IO.Path.Combine(candidate, "pmtiles");
                    var dem = System.IO.Path.Combine(candidate, "dem");
                    var gpx = System.IO.Path.Combine(candidate, "gpx");
                    if (!System.IO.Directory.Exists(pmtiles)) System.IO.Directory.CreateDirectory(pmtiles);
                    if (!System.IO.Directory.Exists(dem)) System.IO.Directory.CreateDirectory(dem);
                    if (!System.IO.Directory.Exists(gpx)) System.IO.Directory.CreateDirectory(gpx);
                    if (string.IsNullOrEmpty(primaryTarget)) primaryTarget = candidate;
                }
            }
            catch (System.Exception exDl)
            {
                Android.Util.Log.Warn("MainActivity", $"Download folder init note: {exDl.Message}");
            }

            // 3. Fallback to app external files dir: /storage/emulated/0/Android/data/.../files/PointedHorizons
            if (string.IsNullOrEmpty(primaryTarget))
            {
                try
                {
                    var ext = Android.App.Application.Context.GetExternalFilesDir(null)?.AbsolutePath;
                    if (!string.IsNullOrEmpty(ext))
                    {
                        var candidate = System.IO.Path.Combine(ext, "PointedHorizons");
                        if (!System.IO.Directory.Exists(candidate)) System.IO.Directory.CreateDirectory(candidate);
                        var pmtiles = System.IO.Path.Combine(candidate, "pmtiles");
                        var dem = System.IO.Path.Combine(candidate, "dem");
                        var gpx = System.IO.Path.Combine(candidate, "gpx");
                        if (!System.IO.Directory.Exists(pmtiles)) System.IO.Directory.CreateDirectory(pmtiles);
                        if (!System.IO.Directory.Exists(dem)) System.IO.Directory.CreateDirectory(dem);
                        if (!System.IO.Directory.Exists(gpx)) System.IO.Directory.CreateDirectory(gpx);
                        primaryTarget = candidate;
                    }
                }
                catch (System.Exception exExt)
                {
                    Android.Util.Log.Warn("MainActivity", $"ExternalFilesDir init note: {exExt.Message}");
                }
            }

            if (!string.IsNullOrEmpty(primaryTarget))
            {
                PointedHorizons.Services.OfflineDataService.SetAndroidBaseDirectory(primaryTarget);
                PointedHorizons.Services.OfflineDataService.EnsureDirectoriesExist();
            }

            // Register all discovered candidate directories in OfflineDataService
            try
            {
                var docs = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)?.AbsolutePath;
                if (!string.IsNullOrEmpty(docs))
                {
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(docs);
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "PointedHorizons"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "PointedHorizons", "dem"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "PointedHorizons", "points"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "PointedHorizons", "peaks"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "dem"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "points"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(docs, "peaks"));
                }
            }
            catch { }

            try
            {
                var dl = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath;
                if (!string.IsNullOrEmpty(dl))
                {
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(dl);
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "PointedHorizons"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "PointedHorizons", "dem"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "PointedHorizons", "points"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "PointedHorizons", "peaks"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "dem"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "points"));
                    PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(dl, "peaks"));
                }
            }
            catch { }

            try
            {
                var extDirs = Android.App.Application.Context.GetExternalFilesDirs(null);
                if (extDirs != null)
                {
                    foreach (var ed in extDirs)
                    {
                        if (ed != null && !string.IsNullOrEmpty(ed.AbsolutePath))
                        {
                            var ep = ed.AbsolutePath;
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(ep);
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "dem"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "points"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "peaks"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "PointedHorizons"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "PointedHorizons", "dem"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "PointedHorizons", "points"));
                            PointedHorizons.Services.OfflineDataService.AddCandidateDirectory(System.IO.Path.Combine(ep, "PointedHorizons", "peaks"));
                        }
                    }
                }
            }
            catch { }
        }
        catch (System.Exception ex)
        {
            Android.Util.Log.Warn("MainActivity", $"InitializeOfflineStorage error: {ex.Message}");
        }
    }

    private async Task RequestStoragePermissionsAsync()
    {
        try
        {
            if (DeviceInfo.Platform == DevicePlatform.Android && DeviceInfo.Version.Major < 13)
            {
                var readStatus = await Permissions.CheckStatusAsync<Permissions.StorageRead>();
                if (readStatus != PermissionStatus.Granted)
                {
                    await Permissions.RequestAsync<Permissions.StorageRead>();
                }

                var writeStatus = await Permissions.CheckStatusAsync<Permissions.StorageWrite>();
                if (writeStatus != PermissionStatus.Granted)
                {
                    await Permissions.RequestAsync<Permissions.StorageWrite>();
                }
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var isManager = Android.OS.Environment.IsExternalStorageManager;
                Android.Util.Log.Info("MainActivity", $"ExternalStorageManager granted: {isManager}");
            }
        }
        catch (System.Exception ex)
        {
            Android.Util.Log.Warn("MainActivity", $"RequestStoragePermissionsAsync note: {ex.Message}");
        }
    }

    public static void RequestManageAllFilesAccess(Activity activity)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                if (!Android.OS.Environment.IsExternalStorageManager)
                {
                    _storagePermissionRequested = true;
                    try
                    {
                        var uri = Android.Net.Uri.Parse($"package:{activity.PackageName}");
                        var intent =
                            new Android.Content.Intent(
                                Android.Provider.Settings.ActionManageAppAllFilesAccessPermission, uri);
                        activity.StartActivity(intent);
                    }
                    catch (System.Exception exInner)
                    {
                        Android.Util.Log.Warn("MainActivity",
                            $"ActionManageAppAllFilesAccessPermission direct intent failed: {exInner.Message}");
                        var fallbackIntent =
                            new Android.Content.Intent(Android.Provider.Settings.ActionManageAllFilesAccessPermission);
                        activity.StartActivity(fallbackIntent);
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            Android.Util.Log.Warn("MainActivity", $"RequestManageAllFilesAccess failed: {ex.Message}");
        }
    }

    private static async Task RequestLocationPermissionsAsync()
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
            {
                await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

            if (DeviceInfo.Platform == DevicePlatform.Android && DeviceInfo.Version.Major >= 13)
            {
                var notifStatus = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
                if (notifStatus != PermissionStatus.Granted)
                {
                    await Permissions.RequestAsync<Permissions.PostNotifications>();
                }
            }
        }
        catch
        {
        }
    }
}

internal class StatusBarInsetsListener : Java.Lang.Object, AndroidX.Core.View.IOnApplyWindowInsetsListener
{
    public AndroidX.Core.View.WindowInsetsCompat? OnApplyWindowInsets(Android.Views.View? v,
        AndroidX.Core.View.WindowInsetsCompat? insets)
    {
        if (insets != null)
        {
            var statusBars = insets.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.StatusBars() |
                                              AndroidX.Core.View.WindowInsetsCompat.Type.DisplayCutout());
            var ime = insets.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.Ime());
            var navBars = insets.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.NavigationBars());
            var bottomPadding = Math.Max(ime.Bottom, navBars.Bottom);
            v?.SetPadding(0, statusBars.Top, 0, bottomPadding);
        }

        return insets;
    }
}