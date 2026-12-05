using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenSilver;
using PointedWaymarks.Services;

namespace PointedWaymarks.Controls;

public partial class PmTilesConfigControl : UserControl
{
    public event EventHandler? CloseRequested;
    public event EventHandler? ApplyAndUseRequested;
    public event EventHandler? ViewErrorLogRequested;
    public event EventHandler? CheckUpdatesRequested;

    private bool _unitsIsMetric;

    public PmTilesConfigControl()
    {
        InitializeComponent();
        Loaded += PmTilesConfigControl_Loaded;

        ThemeManager.Current.ThemeChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(UpdateTheme);
        };

        OfflineDataService.ConfigChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() => RefreshView());
        };

        AppSettingsService.UnitsChanged += (_, _) =>
        {
            _unitsIsMetric = AppSettingsService.LoadUnitsIsMetric();
            Dispatcher.BeginInvoke(UpdateUnitsButtons);
        };
    }

    private void PmTilesConfigControl_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            UpdateTheme();
            RefreshView(forceRescan: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] Loaded error: {ex.Message}");
        }
    }

    public void ShowWithLoading(bool forceRescan = false)
    {
        if (LoadingPanel != null) LoadingPanel.Visibility = Visibility.Visible;
        if (DialogScrollViewer != null) DialogScrollViewer.Visibility = Visibility.Collapsed;

        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(35);
            try
            {
                RefreshView(forceRescan);
            }
            finally
            {
                if (LoadingPanel != null) LoadingPanel.Visibility = Visibility.Collapsed;
                if (DialogScrollViewer != null) DialogScrollViewer.Visibility = Visibility.Visible;
            }
        });
    }

    public void RefreshView(bool forceRescan = false)
    {
        try
        {
            // 1. Units
            _unitsIsMetric = AppSettingsService.LoadUnitsIsMetric();
            UpdateUnitsButtons();

            // 2. GeoNames
            if (TxtGeoNamesUsername != null)
            {
                TxtGeoNamesUsername.Text = AppSettingsService.LoadGeoNamesUsername();
            }
            if (TxtGeoNamesStatus != null)
            {
                TxtGeoNamesStatus.Text = GeoNamesService.IsConfigured
                    ? $"✓ Active account: {GeoNamesService.Username}"
                    : "No username set. Location search is disabled until set.";
                TxtGeoNamesStatus.Foreground = GeoNamesService.IsConfigured
                    ? ThemeManager.Current.Accent
                    : ThemeManager.Current.TextMuted;
            }

            // 3. MapTiler
            if (TxtMapTilerApiKey != null)
            {
                TxtMapTilerApiKey.Text = AppSettingsService.LoadMapTilerApiKey();
            }
            if (TxtMapTilerStatus != null)
            {
                TxtMapTilerStatus.Text = MapTilerService.IsConfigured
                    ? "✓ MapTiler API key is configured. Weather overlays are available."
                    : "No key set. Weather overlay button is hidden until set.";
                TxtMapTilerStatus.Foreground = MapTilerService.IsConfigured
                    ? ThemeManager.Current.Accent
                    : ThemeManager.Current.TextMuted;
            }

            // 4. Error log count
            UpdateErrorStatus();

            // 5. Directories
            if (TxtPmTilesDir != null) TxtPmTilesDir.Text = OfflineDataService.PmTilesDirectory;
            if (TxtDemDir != null) TxtDemDir.Text = OfflineDataService.DemDirectory;
            if (TxtGpxDir != null) TxtGpxDir.Text = OfflineDataService.GpxDirectory;

            var canConfig = OfflineDataService.CanConfigurePaths;
            if (TxtPmTilesDir != null) TxtPmTilesDir.IsReadOnly = !canConfig;
            if (TxtDemDir != null) TxtDemDir.IsReadOnly = !canConfig;
            if (TxtGpxDir != null) TxtGpxDir.IsReadOnly = !canConfig;
            if (BtnResetPmTiles != null) BtnResetPmTiles.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            if (BtnResetDem != null) BtnResetDem.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            if (BtnResetGpx != null) BtnResetGpx.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;

            var demCount = OfflineDataService.GetLocalDemFileCount();
            var peaksCount = OfflineDataService.GetLocalPeaksFileCount();
            if (TxtDemStatus != null)
            {
                TxtDemStatus.Text = demCount > 0 || peaksCount > 0
                    ? $"Local DEM: {demCount} .hgt tile{(demCount == 1 ? "" : "s")}, {peaksCount} summit gazetteer{(peaksCount == 1 ? "" : "s")}"
                    : "Local DEM: No .hgt files found in directory (downloading on demand)";
            }

            UpdateTheme();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] RefreshView error: {ex.Message}");
        }
    }

    public void UpdateErrorStatus()
    {
        if (TxtErrorLogStatus == null) return;
        var count = AppErrorLogService.GetRecentErrorCount();
        if (count == 0)
        {
            TxtErrorLogStatus.Text = "No errors recorded in the last 48 hours.";
            TxtErrorLogStatus.Foreground = ThemeManager.Current.TextSecondary;
        }
        else
        {
            TxtErrorLogStatus.Text = $"⚠️ {count} error{(count == 1 ? "" : "s")} recorded in the last 48 hours.";
            TxtErrorLogStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
        }

        if (BtnViewErrorLog != null)
        {
            BtnViewErrorLog.Content = count == 0 ? "📋 View Error Log..." : $"📋 View Error Log ({count})...";
        }
    }

    private void UpdateUnitsButtons()
    {
        var tm = ThemeManager.Current;

        if (BtnUnitsFeet != null)
        {
            if (!_unitsIsMetric)
            {
                BtnUnitsFeet.Background = tm.ButtonActiveBackground;
                BtnUnitsFeet.BorderBrush = tm.ButtonActiveBorder;
                BtnUnitsFeet.Foreground = tm.ButtonActiveForeground;
            }
            else
            {
                BtnUnitsFeet.Background = tm.ButtonInactiveBackground;
                BtnUnitsFeet.BorderBrush = tm.ButtonInactiveBorder;
                BtnUnitsFeet.Foreground = tm.TextPrimary;
            }
        }

        if (BtnUnitsMeters != null)
        {
            if (_unitsIsMetric)
            {
                BtnUnitsMeters.Background = tm.ButtonActiveBackground;
                BtnUnitsMeters.BorderBrush = tm.ButtonActiveBorder;
                BtnUnitsMeters.Foreground = tm.ButtonActiveForeground;
            }
            else
            {
                BtnUnitsMeters.Background = tm.ButtonInactiveBackground;
                BtnUnitsMeters.BorderBrush = tm.ButtonInactiveBorder;
                BtnUnitsMeters.Foreground = tm.TextPrimary;
            }
        }
    }

    private void BtnUnitsFeet_Click(object sender, RoutedEventArgs e)
    {
        _unitsIsMetric = false;
        AppSettingsService.SaveUnitsIsMetric(false);
        UpdateUnitsButtons();
    }

    private void BtnUnitsMeters_Click(object sender, RoutedEventArgs e)
    {
        _unitsIsMetric = true;
        AppSettingsService.SaveUnitsIsMetric(true);
        UpdateUnitsButtons();
    }

    private void BtnSaveGeoNames_Click(object sender, RoutedEventArgs e)
    {
        var username = TxtGeoNamesUsername?.Text?.Trim() ?? string.Empty;
        AppSettingsService.SaveGeoNamesUsername(username);
        GeoNamesService.SetUsername(username);

        if (TxtGeoNamesStatus != null)
        {
            TxtGeoNamesStatus.Text = GeoNamesService.IsConfigured
                ? $"✓ Saved! Active account: {GeoNamesService.Username}"
                : "GeoNames username cleared.";
            TxtGeoNamesStatus.Foreground = GeoNamesService.IsConfigured
                ? ThemeManager.Current.Accent
                : ThemeManager.Current.TextMuted;
        }
    }

    private void BtnSaveMapTiler_Click(object sender, RoutedEventArgs e)
    {
        var apiKey = TxtMapTilerApiKey?.Text?.Trim() ?? string.Empty;
        AppSettingsService.SaveMapTilerApiKey(apiKey);
        MapTilerService.SetApiKey(apiKey);

        if (TxtMapTilerStatus != null)
        {
            TxtMapTilerStatus.Text = MapTilerService.IsConfigured
                ? "✓ Saved! Weather overlay options enabled."
                : "MapTiler key cleared.";
            TxtMapTilerStatus.Foreground = MapTilerService.IsConfigured
                ? ThemeManager.Current.Accent
                : ThemeManager.Current.TextMuted;
        }
    }

    private void BtnViewErrorLog_Click(object sender, RoutedEventArgs e)
    {
        ViewErrorLogRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnResetPmTiles_Click(object sender, RoutedEventArgs e)
    {
        if (TxtPmTilesDir != null) TxtPmTilesDir.Text = OfflineDataService.DefaultPhotinoPmTilesDir;
    }

    private void BtnResetDem_Click(object sender, RoutedEventArgs e)
    {
        if (TxtDemDir != null) TxtDemDir.Text = OfflineDataService.DefaultPhotinoDemDir;
    }

    private void BtnResetGpx_Click(object sender, RoutedEventArgs e)
    {
        if (TxtGpxDir != null) TxtGpxDir.Text = OfflineDataService.DefaultPhotinoGpxDir;
    }

    private void BtnSaveOnly_Click(object sender, RoutedEventArgs e)
    {
        SaveAllSettings();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnApplyAndUse_Click(object sender, RoutedEventArgs e)
    {
        SaveAllSettings();
        ApplyAndUseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SaveAllSettings()
    {
        if (OfflineDataService.CanConfigurePaths)
        {
            var pmtiles = TxtPmTilesDir?.Text;
            var dem = TxtDemDir?.Text;
            var gpx = TxtGpxDir?.Text;
            OfflineDataService.SetCustomPaths(pmtiles, dem, gpx);
        }

        if (TxtGeoNamesUsername != null)
        {
            var u = TxtGeoNamesUsername.Text.Trim();
            AppSettingsService.SaveGeoNamesUsername(u);
            GeoNamesService.SetUsername(u);
        }

        if (TxtMapTilerApiKey != null)
        {
            var k = TxtMapTilerApiKey.Text.Trim();
            AppSettingsService.SaveMapTilerApiKey(k);
            MapTilerService.SetApiKey(k);
        }
    }

    public void UpdateTheme()
    {
        var tm = ThemeManager.Current;

        if (CardBorder != null)
        {
            CardBorder.Background = tm.HeaderBackground;
            CardBorder.BorderBrush = tm.HeaderBorder;
        }

        if (Divider1 != null) Divider1.Background = tm.HeaderBorder;
        if (TxtDialogTitle != null) TxtDialogTitle.Foreground = tm.TextPrimary;

        if (StorageInfoBadge != null)
        {
            StorageInfoBadge.Background = tm.ButtonInactiveBackground;
            StorageInfoBadge.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (TxtDemStatus != null) TxtDemStatus.Foreground = tm.TextPrimary;
        if (TxtStorageHint != null) TxtStorageHint.Foreground = tm.TextSecondary;

        UpdateUnitsButtons();
    }

    private void BtnClose_Click(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
