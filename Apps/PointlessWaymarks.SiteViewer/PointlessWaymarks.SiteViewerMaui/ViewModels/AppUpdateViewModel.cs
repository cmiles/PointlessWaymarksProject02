#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Maui.Controls;
using PointlessWaymarks.SiteViewerMaui.Platforms.Android;
using PointlessWaymarks.SiteViewerMaui.Services;

namespace PointlessWaymarks.SiteViewerMaui.ViewModels;

public class AppUpdateViewModel : ObservableBase
{
    private bool _isChecking;
    private bool _isDownloading;
    private bool _hasUpdate;
    private bool _isUpToDate;
    private bool _isFailed;
    private string _errorMessage = string.Empty;
    private string _installedVersion = "Checking...";
    private string _availableVersion = "...";
    private string _statusMessage = "Ready to check for updates.";
    private string _downloadStatusText = string.Empty;
    private double _downloadProgressRatio;
    private string _downloadProgressText = "0%";
    private string _downloadedFilePath = string.Empty;
    private bool _isInstallReady;
    private bool _canRequestInstalls = true;
    private SoftwareReleaseEntry? _availableRelease;
    private CancellationTokenSource? _downloadCts;
    private readonly SemaphoreSlim _downloadLock = new(1, 1);

    public AppUpdateViewModel()
    {
        CheckForUpdatesCommand = new Command(async () => await CheckForUpdatesAsync(silent: false));
        StartDownloadCommand = new Command(async () => await StartDownloadAsync());
        CancelDownloadCommand = new Command(CancelDownload);
        RelaunchInstallerCommand = new Command(RelaunchInstaller);
        GrantPermissionCommand = new Command(GrantPermission);
        BackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));

        UpdateCanRequestInstalls();
    }

    public bool IsChecking
    {
        get => _isChecking;
        set
        {
            if (SetProperty(ref _isChecking, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }
        }
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        set
        {
            if (SetProperty(ref _isDownloading, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                OnPropertyChanged(nameof(DownloadButtonText));
            }
        }
    }

    public bool IsNotBusy => !IsDownloading && !IsChecking;

    public string DownloadButtonText => IsDownloading ? "Downloading Update..." : "Download & Install Update";

    public bool HasUpdate
    {
        get => _hasUpdate;
        set => SetProperty(ref _hasUpdate, value);
    }

    public bool IsUpToDate
    {
        get => _isUpToDate;
        set => SetProperty(ref _isUpToDate, value);
    }

    public bool IsFailed
    {
        get => _isFailed;
        set => SetProperty(ref _isFailed, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public string InstalledVersion
    {
        get => _installedVersion;
        set => SetProperty(ref _installedVersion, value);
    }

    public string AvailableVersion
    {
        get => _availableVersion;
        set => SetProperty(ref _availableVersion, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string DownloadStatusText
    {
        get => _downloadStatusText;
        set => SetProperty(ref _downloadStatusText, value);
    }

    public double DownloadProgressRatio
    {
        get => _downloadProgressRatio;
        set => SetProperty(ref _downloadProgressRatio, value);
    }

    public string DownloadProgressText
    {
        get => _downloadProgressText;
        set => SetProperty(ref _downloadProgressText, value);
    }

    public string DownloadedFilePath
    {
        get => _downloadedFilePath;
        set => SetProperty(ref _downloadedFilePath, value);
    }

    public bool IsInstallReady
    {
        get => _isInstallReady;
        set => SetProperty(ref _isInstallReady, value);
    }

    public bool CanRequestInstalls
    {
        get => _canRequestInstalls;
        set
        {
            if (SetProperty(ref _canRequestInstalls, value))
            {
                OnPropertyChanged(nameof(NeedsInstallPermission));
            }
        }
    }

    public bool NeedsInstallPermission => !CanRequestInstalls;

    public SoftwareReleaseEntry? AvailableRelease
    {
        get => _availableRelease;
        set => SetProperty(ref _availableRelease, value);
    }

    public ICommand CheckForUpdatesCommand { get; }
    public ICommand StartDownloadCommand { get; }
    public ICommand CancelDownloadCommand { get; }
    public ICommand RelaunchInstallerCommand { get; }
    public ICommand GrantPermissionCommand { get; }
    public ICommand BackCommand { get; }

    public void UpdateCanRequestInstalls()
    {
        CanRequestInstalls = AndroidAppUpdateHandler.CanRequestPackageInstalls();
    }

    public async Task CheckForUpdatesAsync(bool silent = false)
    {
        if (IsDownloading) return;

        IsChecking = true;
        IsFailed = false;
        ErrorMessage = string.Empty;
        StatusMessage = "Checking online catalog for updates...";

        try
        {
            var result = await AppUpdateService.CheckForUpdatesAsync();

            InstalledVersion = !string.IsNullOrEmpty(result.InstalledVersionString)
                ? result.InstalledVersionString
                : "Unversioned / Dev";

            AvailableRelease = result.AvailableRelease;
            AvailableVersion = result.AvailableRelease?.ApplicationVersion ?? "...";

            HasUpdate = result.HasUpdate;
            IsUpToDate = !result.HasUpdate && !result.IsDevelopmentOrUnversioned;
            StatusMessage = result.Message ?? string.Empty;
        }
        catch (Exception ex)
        {
            IsFailed = true;
            ErrorMessage = ex.Message;
            StatusMessage = "Failed to check for updates.";
        }
        finally
        {
            IsChecking = false;
            UpdateCanRequestInstalls();
        }
    }

    public async Task StartDownloadAsync()
    {
        if (IsDownloading || !await _downloadLock.WaitAsync(0))
        {
            return;
        }

        try
        {
            if (AvailableRelease == null || string.IsNullOrWhiteSpace(AvailableRelease.InstallerUrl))
            {
                StatusMessage = "No update available to download.";
                if (Shell.Current != null)
                {
                    await Shell.Current.DisplayAlertAsync("Update", "No update is available to download.", "OK");
                }
                return;
            }

            UpdateCanRequestInstalls();
            if (!CanRequestInstalls)
            {
                if (Shell.Current != null)
                {
                    var openSettings = await Shell.Current.DisplayAlertAsync(
                        "Permission Required",
                        "Android requires permission to install unknown apps for PW Viewer before the update can proceed.\n\nTap 'Open Settings' to enable 'Allow from this source', then return here to install.",
                        "Open Settings",
                        "Cancel");

                    if (openSettings)
                    {
                        GrantPermission();
                    }
                    return;
                }
            }

            IsDownloading = true;
            IsFailed = false;
            IsInstallReady = false;
            ErrorMessage = string.Empty;
            DownloadProgressRatio = 0;
            DownloadProgressText = "0%";
            DownloadStatusText = "Connecting to update server...";

            _downloadCts = new CancellationTokenSource();

            var progress = new Progress<(long bytesDownloaded, long totalBytes, double percent)>(p =>
            {
                DownloadProgressRatio = Math.Clamp(p.percent / 100.0, 0.0, 1.0);
                DownloadProgressText = $"{p.percent:F0}%";
            });

            var savedPath = await AppUpdateService.DownloadAndExecuteInstallerAsync(
                AvailableRelease,
                progress,
                status => DownloadStatusText = status,
                _downloadCts.Token);

            DownloadedFilePath = savedPath;
            IsInstallReady = true;
            StatusMessage = "Download complete. Starting installer...";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Download cancelled.";
        }
        catch (Exception ex)
        {
            // If the package was already downloaded or exists, avoid showing a false-alarm error dialog
            if (!string.IsNullOrEmpty(DownloadedFilePath) && File.Exists(DownloadedFilePath))
            {
                IsInstallReady = true;
                StatusMessage = "Update downloaded. Ready to install.";
            }
            else
            {
                IsFailed = true;
                ErrorMessage = ex.Message;
                StatusMessage = "Download failed: " + ex.Message;
                if (Shell.Current != null)
                {
                    await Shell.Current.DisplayAlertAsync("Update Error", $"Failed to download or install update:\n\n{ex.Message}", "OK");
                }
            }
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
            UpdateCanRequestInstalls();
            _downloadLock.Release();
        }
    }

    public void CancelDownload()
    {
        _downloadCts?.Cancel();
    }

    public async void RelaunchInstaller()
    {
        try
        {
            if (!string.IsNullOrEmpty(DownloadedFilePath) && File.Exists(DownloadedFilePath))
            {
                AndroidAppUpdateHandler.LaunchPackageInstaller(DownloadedFilePath);
            }
            else
            {
                await StartDownloadAsync();
            }
        }
        catch (Exception ex)
        {
            if (Shell.Current != null)
            {
                await Shell.Current.DisplayAlertAsync("Install Error", ex.Message, "OK");
            }
        }
    }

    public void GrantPermission()
    {
        AndroidAppUpdateHandler.RequestInstallUnknownAppsPermission();
    }
}
