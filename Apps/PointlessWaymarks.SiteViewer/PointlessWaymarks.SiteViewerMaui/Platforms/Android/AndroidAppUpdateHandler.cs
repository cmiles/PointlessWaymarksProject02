#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using AndroidContent = global::Android.Content;
using AndroidOS = global::Android.OS;
using AndroidProvider = global::Android.Provider;
using AndroidUri = global::Android.Net.Uri;
using PointlessWaymarks.SiteViewerMaui.Services;

namespace PointlessWaymarks.SiteViewerMaui.Platforms.Android;

public static class AndroidAppUpdateHandler
{
    private static string? _lastDownloadedFilePath;

    public static void Initialize()
    {
        AppUpdateService.AndroidDownloader = DownloadAndSaveApkAsync;
    }

    public static bool CanRequestPackageInstalls()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var appContext = global::Android.App.Application.Context;
            return appContext.PackageManager?.CanRequestPackageInstalls() ?? true;
        }

        return true;
    }

    public static void RequestInstallUnknownAppsPermission()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;

                try
                {
                    var activity = Platform.CurrentActivity;
                    var context = (AndroidContent.Context?)activity ?? global::Android.App.Application.Context;
                    var intent = new AndroidContent.Intent(AndroidProvider.Settings.ActionManageUnknownAppSources);
                    intent.SetData(AndroidUri.Parse($"package:{context.PackageName}"));
                    intent.AddFlags(AndroidContent.ActivityFlags.NewTask);
                    context.StartActivity(intent);
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Error("AndroidAppUpdate", $"Failed to request install permission: {ex.Message}");
                }
            });
        }
    }

    public static async Task<string> DownloadAndSaveApkAsync(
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
            catch { }
        }
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = "com.pointlesswaymarks.siteviewermaui-Signed.apk";
        }

        var appContext = global::Android.App.Application.Context;

        // 1. Download to internal app cache (always readable by FileProvider)
        var cacheDir = appContext.CacheDir?.AbsolutePath ?? Path.GetTempPath();
        var cachedFilePath = Path.Combine(cacheDir, fileName);

        await ResilientDownloader.DownloadFileAsync(
            release.InstallerUrl,
            cachedFilePath,
            release.InstallerFileSha1,
            progress,
            statusCallback,
            cancellationToken);

        _lastDownloadedFilePath = cachedFilePath;

        // 2. Also copy to public Downloads as backup in background (best-effort, non-blocking)
        _ = Task.Run(async () =>
        {
            try
            {
                await SaveBackupToDownloadsAsync(cachedFilePath, fileName, CancellationToken.None);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AndroidAppUpdate", $"Backup save to Downloads note: {ex.Message}");
            }
        });

        // 3. Trigger package installer intent using FileProvider
        statusCallback?.Invoke("Launching installer...");
        LaunchPackageInstaller(cachedFilePath);

        return cachedFilePath;
    }

    private static async Task SaveBackupToDownloadsAsync(string sourceFilePath, string fileName, CancellationToken cancellationToken)
    {
        var appContext = global::Android.App.Application.Context;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var resolver = appContext.ContentResolver;
            if (resolver != null)
            {
                try
                {
                    var projection = new[] { AndroidProvider.IBaseColumns.Id };
                    var selection = $"{AndroidProvider.MediaStore.IMediaColumns.DisplayName} = ?";
                    var selectionArgs = new[] { fileName };
                    using var cursor = resolver.Query(AndroidProvider.MediaStore.Downloads.ExternalContentUri!, projection, selection, selectionArgs, null);
                    if (cursor != null && cursor.MoveToFirst())
                    {
                        var id = cursor.GetLong(cursor.GetColumnIndexOrThrow(AndroidProvider.IBaseColumns.Id));
                        var existingUri = AndroidContent.ContentUris.WithAppendedId(AndroidProvider.MediaStore.Downloads.ExternalContentUri!, id);
                        resolver.Delete(existingUri, null, null);
                    }
                }
                catch { }

                var values = new AndroidContent.ContentValues();
                values.Put(AndroidProvider.MediaStore.IMediaColumns.DisplayName, fileName);
                values.Put(AndroidProvider.MediaStore.IMediaColumns.MimeType, "application/vnd.android.package-archive");
                values.Put(AndroidProvider.MediaStore.IMediaColumns.RelativePath, AndroidOS.Environment.DirectoryDownloads);
                values.Put(AndroidProvider.MediaStore.IMediaColumns.IsPending, 1);

                var mediaStoreUri = resolver.Insert(AndroidProvider.MediaStore.Downloads.ExternalContentUri!, values);
                if (mediaStoreUri != null)
                {
                    await using (var src = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true))
                    await using (var dest = resolver.OpenOutputStream(mediaStoreUri))
                    {
                        if (dest != null)
                        {
                            await src.CopyToAsync(dest, 131072, cancellationToken);
                            await dest.FlushAsync(cancellationToken);
                        }
                    }

                    values.Clear();
                    values.Put(AndroidProvider.MediaStore.IMediaColumns.IsPending, 0);
                    resolver.Update(mediaStoreUri, values, null, null);
                }
            }
        }
        else
        {
            var dlDir = AndroidOS.Environment.GetExternalStoragePublicDirectory(AndroidOS.Environment.DirectoryDownloads)?.AbsolutePath
                ?? "/storage/emulated/0/Download";
            if (!Directory.Exists(dlDir))
            {
                Directory.CreateDirectory(dlDir);
            }
            var target = Path.Combine(dlDir, fileName);
            File.Copy(sourceFilePath, target, overwrite: true);
        }
    }

    public static void LaunchPackageInstaller(string? apkFilePath = null)
    {
        apkFilePath ??= _lastDownloadedFilePath;
        if (string.IsNullOrEmpty(apkFilePath) || !File.Exists(apkFilePath))
        {
            throw new FileNotFoundException($"APK file not found: {apkFilePath}");
        }

        // Must run on UI thread to ensure valid activity context and avoid Android Looper / RuntimeException
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                var activity = Platform.CurrentActivity;
                var context = (AndroidContent.Context?)activity ?? global::Android.App.Application.Context;

                var javaFile = new Java.IO.File(apkFilePath);
                var authority = $"{context.PackageName}.fileProvider";
                var apkUri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, authority, javaFile);

                var installIntent = new AndroidContent.Intent(AndroidContent.Intent.ActionView);
                installIntent.SetDataAndType(apkUri, "application/vnd.android.package-archive");
                installIntent.AddFlags(AndroidContent.ActivityFlags.NewTask);
                installIntent.AddFlags(AndroidContent.ActivityFlags.GrantReadUriPermission);
                installIntent.AddFlags(AndroidContent.ActivityFlags.ClearTop);

                context.StartActivity(installIntent);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("AndroidAppUpdate", $"Failed to launch installer intent: {ex.Message}");
            }
        });
    }
}
