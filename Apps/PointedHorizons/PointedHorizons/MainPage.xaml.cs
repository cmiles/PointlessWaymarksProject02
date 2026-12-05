using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OpenSilver;
using PointedHorizons.Services;
using PointedHorizons.ViewModels;

namespace PointedHorizons;

public partial class MainPage
{
    private string _currentTab = "FullScreenMap";
    private bool _isSmallScreen;
    private double _lastWindowWidth;

    private DispatcherTimer? _longPressRecordTimer;
    private DispatcherTimer? _longPressGpsTimer;
    private DispatcherTimer? _toastTimer;
    private bool _isLongPressTriggered;
    private bool _isRecordButtonPressed;
    private bool _isGpsLongPressTriggered;
    private bool _isGpsButtonPressed;
    private bool? _lastRecordingState;

    public MainViewModel ViewModel { get; }

    public MainPage()
    {
        InitializeComponent();

        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ThemeManager.Current.ThemeChanged += ThemeManager_ThemeChanged;
        Loaded += MainPage_Loaded;
        SizeChanged += MainPage_SizeChanged;

        if (BtnTitleRecordTrack != null)
        {
            BtnTitleRecordTrack.PreviewMouseLeftButtonDown += BtnTitleRecordTrack_PointerDown;
            BtnTitleRecordTrack.AddHandler(UIElement.MouseLeftButtonDownEvent,
                new MouseButtonEventHandler(BtnTitleRecordTrack_PointerDown), true);

            BtnTitleRecordTrack.PreviewMouseLeftButtonUp += BtnTitleRecordTrack_PointerUp;
            BtnTitleRecordTrack.AddHandler(UIElement.MouseLeftButtonUpEvent,
                new MouseButtonEventHandler(BtnTitleRecordTrack_PointerUp), true);

            BtnTitleRecordTrack.MouseLeave += BtnTitleRecordTrack_MouseLeave;
            BtnTitleRecordTrack.LostMouseCapture += BtnTitleRecordTrack_LostCapture;
            BtnTitleRecordTrack.ContextMenuOpening += (s, e) => e.Handled = true;
        }

        if (BtnTitleToggleGps != null)
        {
            BtnTitleToggleGps.PreviewMouseLeftButtonDown += BtnTitleToggleGps_PointerDown;
            BtnTitleToggleGps.AddHandler(UIElement.MouseLeftButtonDownEvent,
                new MouseButtonEventHandler(BtnTitleToggleGps_PointerDown), true);

            BtnTitleToggleGps.PreviewMouseLeftButtonUp += BtnTitleToggleGps_PointerUp;
            BtnTitleToggleGps.AddHandler(UIElement.MouseLeftButtonUpEvent,
                new MouseButtonEventHandler(BtnTitleToggleGps_PointerUp), true);

            BtnTitleToggleGps.MouseLeave += BtnTitleToggleGps_MouseLeave;
            BtnTitleToggleGps.LostMouseCapture += BtnTitleToggleGps_LostCapture;
            BtnTitleToggleGps.ContextMenuOpening += (s, e) => e.Handled = true;
        }

        if (FullScreenMapControlView != null)
        {
            FullScreenMapControlView.ConfigurePmTilesRequested += (s, e) => ShowPmTilesModal();
            FullScreenMapControlView.OpenTracksPageRequested += (s, e) => SwitchTab("Tracks");
            FullScreenMapControlView.TrackRecovered += (s, track) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    ShowTrackActionToast($"Previous track '{track.Name}' stopped and saved", "⏹️");
                });
            };
            FullScreenMapControlView.RecordingStateChanged += (s, isRecording) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    UpdateTitleBarButtonsState();
                    // Only show notification when the state actually transitions from a known prior state
                    if (_lastRecordingState.HasValue && _lastRecordingState.Value != isRecording)
                    {
                        ShowTrackActionToast(
                            isRecording ? "Track recording started" : "Track recording stopped and saved",
                            isRecording ? "⏺️" : "⏹️");
                    }

                    _lastRecordingState = isRecording;
                });
            };
            FullScreenMapControlView.GpsStateChanged += (s, e) => Dispatcher.BeginInvoke(UpdateTitleBarButtonsState);
            FullScreenMapControlView.GpsStatusChanged += (s, e) => Dispatcher.BeginInvoke(UpdateTitleBarButtonsState);
        }

        if (TracksControlView != null)
        {
            TracksControlView.TrackZoomRequested += (s, track) =>
            {
                SwitchTab("FullScreenMap");
                FullScreenMapControlView?.ZoomToTrack(track);
            };
        }

        if (ViewMap != null)
        {
            ViewMap.ConfigurePmTilesRequested += (s, e) => ShowPmTilesModal();
        }

        if (PmTilesConfigModal != null)
        {
            PmTilesConfigModal.CloseRequested += (s, e) => HidePmTilesModal();
            PmTilesConfigModal.ApplyAndUseRequested += (s, e) => ApplyPmTilesOnMaps();
        }

        if (ViewCelestialTab != null)
        {
            ViewCelestialTab.MouseWheel += (s, e) =>
            {
                CelestialPageView?.HandleExternalMouseWheel(e.Delta);
                e.Handled = true;
            };
        }

        if (ViewOptionsTab != null)
        {
            ViewOptionsTab.MouseWheel += (s, e) =>
            {
                if (OptionsScrollViewer != null)
                {
                    OptionsScrollViewer.ScrollToVerticalOffset(OptionsScrollViewer.VerticalOffset - (e.Delta / 2.0));
                    e.Handled = true;
                }
            };
        }

        if (OptionsScrollViewer != null)
        {
            OptionsScrollViewer.MouseWheel += (s, e) =>
            {
                OptionsScrollViewer.ScrollToVerticalOffset(OptionsScrollViewer.VerticalOffset - (e.Delta / 2.0));
                e.Handled = true;
            };
        }

        if (OptionsPageContainer != null)
        {
            OptionsPageContainer.MouseWheel += (s, e) =>
            {
                if (OptionsScrollViewer != null)
                {
                    OptionsScrollViewer.ScrollToVerticalOffset(OptionsScrollViewer.VerticalOffset - (e.Delta / 2.0));
                    e.Handled = true;
                }
            };
        }

        SetupOptionsInputAutoScroll();
    }

    private void ThemeManager_ThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() => { UpdateTheme(ThemeManager.Current.IsDark); });
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsDarkTheme):
                UpdateTheme(ViewModel.IsDarkTheme);
                break;
            case nameof(MainViewModel.IsMetric):
                UpdateUnitsButtonsTheme(ViewModel.IsDarkTheme);
                break;
        }
    }

    private void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!OfflineDataService.IsPmTilesSupported)
        {
            if (BtnOpenPmTilesConfig != null) BtnOpenPmTilesConfig.Visibility = Visibility.Collapsed;
            if (TxtSectionOffline != null) TxtSectionOffline.Visibility = Visibility.Collapsed;
            if (CardOptionsOffline != null) CardOptionsOffline.Visibility = Visibility.Collapsed;
            if (PmTilesConfigModal != null) PmTilesConfigModal.Visibility = Visibility.Collapsed;
            if (PmTilesModalBackdrop != null) PmTilesModalBackdrop.Visibility = Visibility.Collapsed;
        }

        UpdateTheme(ViewModel.IsDarkTheme);
        UpdateResponsiveLayout(ActualWidth, ActualHeight);
        UpdateUnitsButtonsTheme(ViewModel.IsDarkTheme);
        UpdateTitleBarButtonsState();
        _lastRecordingState = FullScreenMapControlView?.IsRecordingActive ?? false;

        // 1. Make the full screen map the first page on launch
        SwitchTab("FullScreenMap");

        // Start background scan of GPX track folder
        TrackIndexService.InitializeBackgroundScan();

        // Schedule background horizon calculations so data is ready when navigating to Horizon
        ViewModel.ScheduleHorizonGeneration(immediate: true);
        ViewModel.ScheduleFarthestVisibleFeatureCalculation();

        // Wire up GeoNames search modal
        if (GeoNamesSearchModal != null)
        {
            GeoNamesSearchModal.CloseRequested += (s, ev) => HideGeoNamesSearchModal();
            GeoNamesSearchModal.LocationSelected += (s, loc) =>
            {
                ViewModel.SetLocation(loc.Latitude, loc.Longitude, loc.TitleDisplay, panMap: true);
                if (loc.ElevationM is > -500)
                {
                    ViewModel.ObserverElevationM = loc.ElevationM.Value;
                }

                if (_currentTab != "FullScreenMap")
                {
                    SwitchTab("FullScreenMap");
                }

                FullScreenMapControlView?.CenterOn(loc.Latitude, loc.Longitude);

                HideGeoNamesSearchModal();
            };
        }

        // Wire up location search requested from full screen map menu
        if (FullScreenMapControlView != null)
        {
            FullScreenMapControlView.SearchLocationRequested += (s, ev) => ShowGeoNamesSearchModal();
        }

        CelestialPageView?.PrepareAsPage();

        GeoNamesService.ConfigurationChanged += (s, ev) => { Dispatcher.BeginInvoke(UpdateGeoNamesConfigDisplay); };
        UpdateGeoNamesConfigDisplay();

        MapTilerService.ApiKeyChanged += (s, ev) => { Dispatcher.BeginInvoke(UpdateMapTilerConfigDisplay); };
        UpdateMapTilerConfigDisplay();

        DropboxSyncService.Initialize();
        DropboxSyncService.ConfigurationChanged += (s, ev) => { Dispatcher.BeginInvoke(UpdateDropboxConfigDisplay); };
        DropboxSyncService.SyncStatusChanged += (s, msg) => { Dispatcher.BeginInvoke(UpdateDropboxConfigDisplay); };
        UpdateDropboxConfigDisplay();

        AppErrorLogService.Initialize();
        AppErrorLogService.ErrorsChanged += (s, ev) => { Dispatcher.BeginInvoke(UpdateErrorLogDisplay); };
        UpdateErrorLogDisplay();

        // Check for application updates silently on startup (Photino and Android)
        if (!OperatingSystem.IsBrowser())
        {
            _ = ViewModel.CheckForUpdatesAsync(silent: true);
        }

        try
        {
            Interop.ExecuteJavaScriptVoid("if (typeof window.hideAppLoadingSplash === 'function') window.hideAppLoadingSplash();");
        }
        catch { }
    }

    private void MainPage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateResponsiveLayout(double width, double height)
    {
        if (width <= 0) return;
        _lastWindowWidth = width;

        var isSmall = width < 768 || height is > 0 and < 600;
        var modeChanged = isSmall != _isSmallScreen;
        _isSmallScreen = isSmall;

        if (isSmall)
        {
            // Top App Bar: Touch-friendly on small screen mobile
            if (TopHeaderBorder != null)
            {
                TopHeaderBorder.Padding = new Thickness(10, 8, 10, 8);
            }

            if (AppBrandingPanel != null)
            {
                if (width < 540)
                {
                    AppBrandingPanel.Visibility = Visibility.Collapsed;
                }
                else
                {
                    AppBrandingPanel.Visibility = Visibility.Visible;
                    if (TxtAppTitle != null)
                    {
                        TxtAppTitle.Visibility = Visibility.Visible;
                        TxtAppTitle.Text = width < 700 ? "Horizons" : "Pointed Horizons";
                        TxtAppTitle.FontSize = 16;
                    }
                }
            }

            if (TabsBorder != null)
            {
                TabsBorder.Visibility = Visibility.Collapsed;
            }

            if (CompactNavBorder != null)
            {
                CompactNavBorder.Visibility = Visibility.Visible;
            }

            // Title bar action buttons: wider, finger-friendly touch targets on small screen mobile
            if (BtnTitleRecordTrack != null)
            {
                BtnTitleRecordTrack.MinHeight = 44;
                BtnTitleRecordTrack.MinWidth = 56;
                BtnTitleRecordTrack.Padding = new Thickness(14, 8, 14, 8);
                BtnTitleRecordTrack.FontSize = 18;
                if (IconTitleRecordTrack != null) IconTitleRecordTrack.IconSize = 22;
            }

            if (BtnTitleToggleGps != null)
            {
                BtnTitleToggleGps.MinHeight = 44;
                BtnTitleToggleGps.MinWidth = 56;
                BtnTitleToggleGps.Padding = new Thickness(6, 3, 6, 3);
                if (IconTitleGps != null) IconTitleGps.IconSize = 34;
            }

            // Page choice button: Finger friendly on small screen mobile, sized to never collide with action buttons
            var actionButtonsWidth = 124.0;
            var brandingWidth = AppBrandingPanel is { Visibility: Visibility.Visible } ? 95.0 : 0.0;
            var availableForNav = width - 20.0 - actionButtonsWidth - brandingWidth - 16.0;

            if (BtnCompactNav != null)
            {
                BtnCompactNav.MinHeight = 44;
                BtnCompactNav.Padding = new Thickness(14, 8, 14, 8);
                BtnCompactNav.FontSize = 13.5;
                BtnCompactNav.FontWeight = FontWeights.Bold;
                if (availableForNav > 60)
                {
                    BtnCompactNav.MaxWidth = availableForNav;
                }
                else
                {
                    BtnCompactNav.ClearValue(FrameworkElement.MaxWidthProperty);
                }
            }

            UpdateCompactNavContent(width);

            // Page Navigation dropdown panel & buttons: All uniform height (MinHeight=48)
            if (BtnNavPageMap != null)
            {
                BtnNavPageMap.MinHeight = 48;
                BtnNavPageMap.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageMap.FontSize = 14.5;
            }

            if (BtnNavPageCelestial != null)
            {
                BtnNavPageCelestial.MinHeight = 48;
                BtnNavPageCelestial.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageCelestial.FontSize = 14.5;
            }

            if (BtnNavPageAimMap != null)
            {
                BtnNavPageAimMap.MinHeight = 48;
                BtnNavPageAimMap.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageAimMap.FontSize = 14.5;
            }

            if (BtnNavPageHorizon != null)
            {
                BtnNavPageHorizon.MinHeight = 48;
                BtnNavPageHorizon.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageHorizon.FontSize = 14.5;
            }

            if (BtnNavPageTracks != null)
            {
                BtnNavPageTracks.MinHeight = 48;
                BtnNavPageTracks.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageTracks.FontSize = 14.5;
            }

            if (BtnNavPageOptions != null)
            {
                BtnNavPageOptions.MinHeight = 48;
                BtnNavPageOptions.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageOptions.FontSize = 14.5;
            }

            if (BtnNavPageAbout != null)
            {
                BtnNavPageAbout.MinHeight = 48;
                BtnNavPageAbout.Padding = new Thickness(14, 12, 14, 12);
                BtnNavPageAbout.FontSize = 14.5;
            }

            if (BtnCloseCompactNav != null)
            {
                BtnCloseCompactNav.MinHeight = 36;
                BtnCloseCompactNav.MinWidth = 36;
                BtnCloseCompactNav.FontSize = 14;
            }

            // Display toast notifications center screen
            if (TrackActionToast != null)
            {
                TrackActionToast.HorizontalAlignment = HorizontalAlignment.Center;
                TrackActionToast.VerticalAlignment = VerticalAlignment.Center;
                TrackActionToast.Margin = new Thickness(0);
            }

            // Content button in Horizon view: Twice as big
            if (BtnRefresh != null)
            {
                BtnRefresh.MinHeight = 44;
                BtnRefresh.Padding = new Thickness(14, 8, 14, 8);
                BtnRefresh.FontSize = 13;
            }

            if (SplitBarBorder != null)
            {
                SplitBarBorder.Height = double.NaN;
            }

            // Application options buttons: Twice as big on mobile
            if (BtnUnitFeet != null)
            {
                BtnUnitFeet.MinHeight = 44;
                BtnUnitFeet.Padding = new Thickness(12, 10, 12, 10);
                BtnUnitFeet.FontSize = 12.5;
            }

            if (BtnUnitMeters != null)
            {
                BtnUnitMeters.MinHeight = 44;
                BtnUnitMeters.Padding = new Thickness(12, 10, 12, 10);
                BtnUnitMeters.FontSize = 12.5;
            }

            if (BtnOpenPmTilesConfig != null)
            {
                BtnOpenPmTilesConfig.MinHeight = 48;
                BtnOpenPmTilesConfig.Padding = new Thickness(10, 12, 10, 12);
                BtnOpenPmTilesConfig.FontSize = 12.5;
                BtnOpenPmTilesConfig.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (BtnToggleAppTheme != null)
            {
                BtnToggleAppTheme.MinHeight = 48;
                BtnToggleAppTheme.Padding = new Thickness(10, 12, 10, 12);
                BtnToggleAppTheme.FontSize = 12.5;
                BtnToggleAppTheme.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (BtnSaveGeoNamesUsername != null)
            {
                BtnSaveGeoNamesUsername.MinHeight = 44;
                BtnSaveGeoNamesUsername.Padding = new Thickness(12, 8, 12, 8);
                BtnSaveGeoNamesUsername.FontSize = 12.5;
            }

            if (BtnSaveMapTilerApiKey != null)
            {
                BtnSaveMapTilerApiKey.MinHeight = 44;
                BtnSaveMapTilerApiKey.Padding = new Thickness(12, 8, 12, 8);
                BtnSaveMapTilerApiKey.FontSize = 12.5;
            }

            if (BtnCheckUpdates != null)
            {
                BtnCheckUpdates.MinHeight = 48;
                BtnCheckUpdates.Padding = new Thickness(10, 12, 10, 12);
                BtnCheckUpdates.FontSize = 12.5;
                BtnCheckUpdates.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (GridGeoNamesInput != null && TxtGeoNamesUsernameInput != null && BtnSaveGeoNamesUsername != null)
            {
                Grid.SetRow(TxtGeoNamesUsernameInput, 0);
                Grid.SetColumn(TxtGeoNamesUsernameInput, 0);
                Grid.SetColumnSpan(TxtGeoNamesUsernameInput, 2);
                TxtGeoNamesUsernameInput.Margin = new Thickness(0, 0, 0, 8);

                Grid.SetRow(BtnSaveGeoNamesUsername, 1);
                Grid.SetColumn(BtnSaveGeoNamesUsername, 0);
                Grid.SetColumnSpan(BtnSaveGeoNamesUsername, 2);
                BtnSaveGeoNamesUsername.Margin = new Thickness(0, 0, 0, 0);
                BtnSaveGeoNamesUsername.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (GridMapTilerInput != null && TxtMapTilerApiKeyInput != null && BtnSaveMapTilerApiKey != null)
            {
                Grid.SetRow(TxtMapTilerApiKeyInput, 0);
                Grid.SetColumn(TxtMapTilerApiKeyInput, 0);
                Grid.SetColumnSpan(TxtMapTilerApiKeyInput, 2);
                TxtMapTilerApiKeyInput.Margin = new Thickness(0, 0, 0, 8);

                Grid.SetRow(BtnSaveMapTilerApiKey, 1);
                Grid.SetColumn(BtnSaveMapTilerApiKey, 0);
                Grid.SetColumnSpan(BtnSaveMapTilerApiKey, 2);
                BtnSaveMapTilerApiKey.Margin = new Thickness(0, 0, 0, 0);
                BtnSaveMapTilerApiKey.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (GridErrorLogSection != null && PanelErrorLogInfo != null && BtnViewErrorLog != null)
            {
                Grid.SetRow(PanelErrorLogInfo, 0);
                Grid.SetColumn(PanelErrorLogInfo, 0);
                Grid.SetColumnSpan(PanelErrorLogInfo, 2);
                PanelErrorLogInfo.Margin = new Thickness(0, 0, 0, 8);

                Grid.SetRow(BtnViewErrorLog, 1);
                Grid.SetColumn(BtnViewErrorLog, 0);
                Grid.SetColumnSpan(BtnViewErrorLog, 2);
                BtnViewErrorLog.Margin = new Thickness(0, 0, 0, 0);
                BtnViewErrorLog.HorizontalAlignment = HorizontalAlignment.Stretch;
                BtnViewErrorLog.MinHeight = 44;
            }

            if (BtnLoginDropboxOAuth != null)
            {
                BtnLoginDropboxOAuth.MinHeight = 44;
                BtnLoginDropboxOAuth.Padding = new Thickness(14, 10, 14, 10);
                BtnLoginDropboxOAuth.FontSize = 12.5;
                BtnLoginDropboxOAuth.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (BtnConnectDropbox != null)
            {
                BtnConnectDropbox.MinHeight = 44;
                BtnConnectDropbox.Padding = new Thickness(12, 8, 12, 8);
                BtnConnectDropbox.FontSize = 12.5;
            }

            if (BtnSyncDropboxNow != null)
            {
                BtnSyncDropboxNow.MinHeight = 44;
                BtnSyncDropboxNow.Padding = new Thickness(12, 8, 12, 8);
                BtnSyncDropboxNow.FontSize = 12;
            }

            if (BtnDisconnectDropbox != null)
            {
                BtnDisconnectDropbox.MinHeight = 44;
                BtnDisconnectDropbox.Padding = new Thickness(12, 8, 12, 8);
                BtnDisconnectDropbox.FontSize = 12;
            }

            if (BtnViewErrorLog != null)
            {
                BtnViewErrorLog.MinHeight = 44;
                BtnViewErrorLog.Padding = new Thickness(12, 8, 12, 8);
                BtnViewErrorLog.FontSize = 12;
            }

            if (GridDropboxInput != null && TxtDropboxTokenInput != null && BtnConnectDropbox != null)
            {
                Grid.SetRow(TxtDropboxTokenInput, 0);
                Grid.SetColumn(TxtDropboxTokenInput, 0);
                Grid.SetColumnSpan(TxtDropboxTokenInput, 2);
                TxtDropboxTokenInput.Margin = new Thickness(0, 0, 0, 8);

                Grid.SetRow(BtnConnectDropbox, 1);
                Grid.SetColumn(BtnConnectDropbox, 0);
                Grid.SetColumnSpan(BtnConnectDropbox, 2);
                BtnConnectDropbox.Margin = new Thickness(0, 0, 0, 0);
                BtnConnectDropbox.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (OptionsPageContainer != null)
            {
                OptionsPageContainer.Margin = new Thickness(10, 12, 10, 16);
            }

            if (OptionsBottomSpacer != null)
            {
                OptionsBottomSpacer.Height = 320;
            }

            if (CompactNavPanel != null)
            {
                CompactNavPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
                CompactNavPanel.Width = double.NaN;
                CompactNavPanel.Margin = new Thickness(10, 68, 10, 10);
            }
        }
        else
        {
            if (TopHeaderBorder != null)
            {
                TopHeaderBorder.Padding = new Thickness(12, 8, 12, 8);
            }

            if (AppBrandingPanel != null)
            {
                AppBrandingPanel.Visibility = Visibility.Visible;
            }

            if (TxtAppTitle != null)
            {
                TxtAppTitle.Visibility = Visibility.Visible;
                TxtAppTitle.Text = "Pointed Horizons";
                TxtAppTitle.FontSize = 15;
            }

            if (TabsBorder != null)
            {
                TabsBorder.Visibility = Visibility.Visible;
            }

            if (CompactNavBorder != null)
            {
                CompactNavBorder.Visibility = Visibility.Collapsed;
            }

            if (BtnCompactNav != null)
            {
                BtnCompactNav.MinHeight = 0;
                BtnCompactNav.Padding = new Thickness(10, 4, 10, 4);
                BtnCompactNav.FontSize = 11;
                BtnCompactNav.ClearValue(FrameworkElement.MaxWidthProperty);
            }

            // Title bar action buttons: wider, finger-friendly on desktop
            if (BtnTitleRecordTrack != null)
            {
                BtnTitleRecordTrack.MinHeight = 32;
                BtnTitleRecordTrack.MinWidth = 44;
                BtnTitleRecordTrack.Padding = new Thickness(12, 4, 12, 4);
                BtnTitleRecordTrack.FontSize = 13.5;
                if (IconTitleRecordTrack != null) IconTitleRecordTrack.IconSize = 18;
            }

            if (BtnTitleToggleGps != null)
            {
                BtnTitleToggleGps.MinHeight = 32;
                BtnTitleToggleGps.MinWidth = 44;
                BtnTitleToggleGps.Padding = new Thickness(5, 2, 5, 2);
                if (IconTitleGps != null) IconTitleGps.IconSize = 26;
            }

            CloseCompactNav();

            // Tab button labels and availability (when header tabs are visible on large screens)
            if (BtnTabMap != null)
            {
                BtnTabMap.Content = "🗺️ Map";
            }

            if (BtnTabCelestial != null)
            {
                BtnTabCelestial.Content = "☀️ Sun & Moon";
            }

            if (BtnTabAimMap != null)
            {
                BtnTabAimMap.Visibility = Visibility.Collapsed;
            }

            if (BtnTabHorizon != null)
            {
                BtnTabHorizon.Content = "🌄 Horizon View";
            }

            if (BtnTabTracks != null)
            {
                BtnTabTracks.Content = "📁 Gpx Files";
            }

            if (BtnTabOptions != null)
            {
                BtnTabOptions.Content = "⚙️ Options";
            }

            if (BtnRefresh != null)
            {
                BtnRefresh.MinHeight = 0;
                BtnRefresh.Padding = new Thickness(10, 4, 10, 4);
                BtnRefresh.FontSize = 11;
            }

            if (BtnNavPageMap != null)
            {
                BtnNavPageMap.MinHeight = 0;
                BtnNavPageMap.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageMap.FontSize = 11;
            }

            if (BtnNavPageCelestial != null)
            {
                BtnNavPageCelestial.MinHeight = 0;
                BtnNavPageCelestial.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageCelestial.FontSize = 11;
            }

            if (BtnNavPageAimMap != null)
            {
                BtnNavPageAimMap.MinHeight = 0;
                BtnNavPageAimMap.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageAimMap.FontSize = 11;
            }

            if (BtnNavPageHorizon != null)
            {
                BtnNavPageHorizon.MinHeight = 0;
                BtnNavPageHorizon.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageHorizon.FontSize = 11;
            }

            if (BtnNavPageTracks != null)
            {
                BtnNavPageTracks.MinHeight = 0;
                BtnNavPageTracks.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageTracks.FontSize = 11;
            }

            if (BtnNavPageOptions != null)
            {
                BtnNavPageOptions.MinHeight = 0;
                BtnNavPageOptions.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageOptions.FontSize = 11;
            }

            if (BtnNavPageAbout != null)
            {
                BtnNavPageAbout.MinHeight = 0;
                BtnNavPageAbout.Padding = new Thickness(10, 7, 10, 7);
                BtnNavPageAbout.FontSize = 11;
            }

            if (BtnCloseCompactNav != null)
            {
                BtnCloseCompactNav.MinHeight = 0;
                BtnCloseCompactNav.MinWidth = 0;
                BtnCloseCompactNav.FontSize = 10;
            }

            if (TrackActionToast != null)
            {
                TrackActionToast.HorizontalAlignment = HorizontalAlignment.Center;
                TrackActionToast.VerticalAlignment = VerticalAlignment.Center;
                TrackActionToast.Margin = new Thickness(0);
            }

            if (SplitBarBorder != null)
            {
                SplitBarBorder.Height = 36;
            }

            if (BtnUnitFeet != null)
            {
                BtnUnitFeet.MinHeight = 0;
                BtnUnitFeet.Padding = new Thickness(12, 5, 12, 5);
                BtnUnitFeet.FontSize = 11;
            }

            if (BtnUnitMeters != null)
            {
                BtnUnitMeters.MinHeight = 0;
                BtnUnitMeters.Padding = new Thickness(12, 5, 12, 5);
                BtnUnitMeters.FontSize = 11;
            }

            if (BtnOpenPmTilesConfig != null)
            {
                BtnOpenPmTilesConfig.MinHeight = 0;
                BtnOpenPmTilesConfig.Padding = new Thickness(8, 5, 8, 5);
                BtnOpenPmTilesConfig.FontSize = 11;
                BtnOpenPmTilesConfig.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (BtnToggleAppTheme != null)
            {
                BtnToggleAppTheme.MinHeight = 0;
                BtnToggleAppTheme.Padding = new Thickness(8, 5, 8, 5);
                BtnToggleAppTheme.FontSize = 11;
                BtnToggleAppTheme.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (BtnSaveGeoNamesUsername != null)
            {
                BtnSaveGeoNamesUsername.MinHeight = 0;
                BtnSaveGeoNamesUsername.Padding = new Thickness(10, 4, 10, 4);
                BtnSaveGeoNamesUsername.FontSize = 10;
            }

            if (BtnSaveMapTilerApiKey != null)
            {
                BtnSaveMapTilerApiKey.MinHeight = 0;
                BtnSaveMapTilerApiKey.Padding = new Thickness(10, 4, 10, 4);
                BtnSaveMapTilerApiKey.FontSize = 10;
            }

            if (BtnCheckUpdates != null)
            {
                BtnCheckUpdates.MinHeight = 0;
                BtnCheckUpdates.Padding = new Thickness(8, 5, 8, 5);
                BtnCheckUpdates.FontSize = 11;
                BtnCheckUpdates.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (GridGeoNamesInput != null && TxtGeoNamesUsernameInput != null && BtnSaveGeoNamesUsername != null)
            {
                Grid.SetRow(TxtGeoNamesUsernameInput, 0);
                Grid.SetColumn(TxtGeoNamesUsernameInput, 0);
                Grid.SetColumnSpan(TxtGeoNamesUsernameInput, 1);
                TxtGeoNamesUsernameInput.Margin = new Thickness(0, 0, 0, 0);

                Grid.SetRow(BtnSaveGeoNamesUsername, 0);
                Grid.SetColumn(BtnSaveGeoNamesUsername, 1);
                Grid.SetColumnSpan(BtnSaveGeoNamesUsername, 1);
                BtnSaveGeoNamesUsername.Margin = new Thickness(8, 0, 0, 0);
                BtnSaveGeoNamesUsername.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (GridMapTilerInput != null && TxtMapTilerApiKeyInput != null && BtnSaveMapTilerApiKey != null)
            {
                Grid.SetRow(TxtMapTilerApiKeyInput, 0);
                Grid.SetColumn(TxtMapTilerApiKeyInput, 0);
                Grid.SetColumnSpan(TxtMapTilerApiKeyInput, 1);
                TxtMapTilerApiKeyInput.Margin = new Thickness(0, 0, 0, 0);

                Grid.SetRow(BtnSaveMapTilerApiKey, 0);
                Grid.SetColumn(BtnSaveMapTilerApiKey, 1);
                Grid.SetColumnSpan(BtnSaveMapTilerApiKey, 1);
                BtnSaveMapTilerApiKey.Margin = new Thickness(8, 0, 0, 0);
                BtnSaveMapTilerApiKey.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (GridErrorLogSection != null && PanelErrorLogInfo != null && BtnViewErrorLog != null)
            {
                Grid.SetRow(PanelErrorLogInfo, 0);
                Grid.SetColumn(PanelErrorLogInfo, 0);
                Grid.SetColumnSpan(PanelErrorLogInfo, 1);
                PanelErrorLogInfo.Margin = new Thickness(0, 0, 0, 0);

                Grid.SetRow(BtnViewErrorLog, 0);
                Grid.SetColumn(BtnViewErrorLog, 1);
                Grid.SetColumnSpan(BtnViewErrorLog, 1);
                BtnViewErrorLog.Margin = new Thickness(8, 0, 0, 0);
                BtnViewErrorLog.HorizontalAlignment = HorizontalAlignment.Right;
                BtnViewErrorLog.MinHeight = 0;
            }

            if (BtnLoginDropboxOAuth != null)
            {
                BtnLoginDropboxOAuth.MinHeight = 0;
                BtnLoginDropboxOAuth.Padding = new Thickness(16, 8, 16, 8);
                BtnLoginDropboxOAuth.FontSize = 12;
                BtnLoginDropboxOAuth.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (BtnConnectDropbox != null)
            {
                BtnConnectDropbox.MinHeight = 0;
                BtnConnectDropbox.Padding = new Thickness(10, 4, 10, 4);
                BtnConnectDropbox.FontSize = 11;
            }

            if (BtnSyncDropboxNow != null)
            {
                BtnSyncDropboxNow.MinHeight = 0;
                BtnSyncDropboxNow.Padding = new Thickness(10, 4, 10, 4);
                BtnSyncDropboxNow.FontSize = 11;
            }

            if (BtnDisconnectDropbox != null)
            {
                BtnDisconnectDropbox.MinHeight = 0;
                BtnDisconnectDropbox.Padding = new Thickness(10, 4, 10, 4);
                BtnDisconnectDropbox.FontSize = 11;
            }

            if (BtnViewErrorLog != null)
            {
                BtnViewErrorLog.MinHeight = 0;
                BtnViewErrorLog.Padding = new Thickness(14, 6, 14, 6);
                BtnViewErrorLog.FontSize = 11;
            }

            if (GridDropboxInput != null && TxtDropboxTokenInput != null && BtnConnectDropbox != null)
            {
                Grid.SetRow(TxtDropboxTokenInput, 0);
                Grid.SetColumn(TxtDropboxTokenInput, 0);
                Grid.SetColumnSpan(TxtDropboxTokenInput, 1);
                TxtDropboxTokenInput.Margin = new Thickness(0, 0, 0, 0);

                Grid.SetRow(BtnConnectDropbox, 0);
                Grid.SetColumn(BtnConnectDropbox, 1);
                Grid.SetColumnSpan(BtnConnectDropbox, 1);
                BtnConnectDropbox.Margin = new Thickness(8, 0, 0, 0);
                BtnConnectDropbox.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (OptionsPageContainer != null)
            {
                OptionsPageContainer.Margin = new Thickness(16, 20, 16, 20);
            }

            if (OptionsBottomSpacer != null)
            {
                OptionsBottomSpacer.Height = 24;
            }

            if (CompactNavPanel != null)
            {
                CompactNavPanel.HorizontalAlignment = HorizontalAlignment.Center;
                CompactNavPanel.Width = 230;
                CompactNavPanel.Margin = new Thickness(0, 52, 0, 0);
            }
        }

        HorizonViewer?.SetCompactMode(isSmall);
        CelestialPageView?.SetCompactMode(isSmall);
        FullScreenMapControlView?.UpdateResponsiveLayout(width, height);
        PmTilesConfigModal?.SetCompactMode(isSmall);

        if (ErrorLogModal != null)
        {
            if (isSmall)
            {
                ErrorLogModal.Margin = new Thickness(10);
                ErrorLogModal.MaxWidth = double.PositiveInfinity;
                ErrorLogModal.MaxHeight = Math.Max(260, height - 32);
            }
            else
            {
                ErrorLogModal.Margin = new Thickness(16);
                ErrorLogModal.MaxWidth = 620;
                ErrorLogModal.MaxHeight = 520;
            }
        }

        if (modeChanged)
        {
            if (!isSmall && _currentTab == "HorizonMap")
            {
                _currentTab = "Horizon";
            }

            ApplyTabLayout();
        }
    }

    public void SwitchTab(string tabName)
    {
        // On large screens, "HorizonMap" collapses into the split "Horizon" view
        if (!_isSmallScreen && tabName == "HorizonMap")
        {
            tabName = "Horizon";
        }

        _currentTab = tabName;
        ApplyTabLayout();
    }

    private void ApplyTabLayout()
    {
        var tm = ThemeManager.Current;

        if (_currentTab == "FullScreenMap")
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Visible;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Collapsed;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Collapsed;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Collapsed;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Collapsed;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Collapsed;

            FullScreenMapControlView?.ResizeMap();
        }
        else if (_currentTab == "Celestial")
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Collapsed;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Visible;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Collapsed;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Collapsed;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Collapsed;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Collapsed;
        }
        else if (_currentTab == "Tracks")
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Collapsed;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Collapsed;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Collapsed;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Visible;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Collapsed;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Collapsed;

            TracksControlView?.RefreshView();
        }
        else if (_currentTab == "Options")
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Collapsed;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Collapsed;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Collapsed;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Collapsed;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Visible;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Collapsed;

            UpdateUnitsButtonsTheme(ThemeManager.Current.IsDark);
            UpdateGeoNamesConfigDisplay();
            UpdateMapTilerConfigDisplay();
        }
        else if (_currentTab == "About")
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Collapsed;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Collapsed;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Collapsed;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Collapsed;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Collapsed;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Visible;

            AboutPageView?.UpdateTheme(ThemeManager.Current.IsDark);
        }
        else
        {
            if (ViewFullScreenMapTab != null) ViewFullScreenMapTab.Visibility = Visibility.Collapsed;
            if (ViewCelestialTab != null) ViewCelestialTab.Visibility = Visibility.Collapsed;
            if (ViewHorizonTab != null) ViewHorizonTab.Visibility = Visibility.Visible;
            if (ViewTracksTab != null) ViewTracksTab.Visibility = Visibility.Collapsed;
            if (ViewOptionsTab != null) ViewOptionsTab.Visibility = Visibility.Collapsed;
            if (ViewAboutTab != null) ViewAboutTab.Visibility = Visibility.Collapsed;

            if (_isSmallScreen)
            {
                // On small screens, make each view in Horizon its own full page
                if (_currentTab == "HorizonMap")
                {
                    // Dedicated Horizon Aiming Map Page (100% height)
                    if (RowHorizonTop != null)
                    {
                        RowHorizonTop.Height = new GridLength(0);
                        RowHorizonTop.MinHeight = 0;
                    }

                    if (RowDirectionsBar != null)
                    {
                        RowDirectionsBar.Height = new GridLength(0);
                    }

                    if (RowHorizonBottom != null)
                    {
                        RowHorizonBottom.Height = new GridLength(1, GridUnitType.Star);
                        RowHorizonBottom.MinHeight = 0;
                    }

                    if (HorizonViewer != null) HorizonViewer.Visibility = Visibility.Collapsed;
                    if (SplitBarBorder != null) SplitBarBorder.Visibility = Visibility.Collapsed;
                    if (ViewMap != null)
                    {
                        ViewMap.Visibility = Visibility.Visible;
                        ViewMap.ResizeMap();
                        ViewMap.SyncMapFromViewModel(panTo: true);

                        Dispatcher.BeginInvoke(async () =>
                        {
                            await System.Threading.Tasks.Task.Delay(100);
                            if (_currentTab == "HorizonMap" && ViewMap != null)
                            {
                                ViewMap.ResizeMap();
                                ViewMap.SyncMapFromViewModel(panTo: true);
                            }
                        });
                    }
                }
                else
                {
                    // Dedicated Horizon Ray-Traced Panorama Page (100% height)
                    if (RowHorizonTop != null)
                    {
                        RowHorizonTop.Height = new GridLength(1, GridUnitType.Star);
                        RowHorizonTop.MinHeight = 0;
                    }

                    if (RowDirectionsBar != null)
                    {
                        RowDirectionsBar.Height = GridLength.Auto;
                    }

                    if (RowHorizonBottom != null)
                    {
                        RowHorizonBottom.Height = new GridLength(0);
                        RowHorizonBottom.MinHeight = 0;
                    }

                    if (HorizonViewer != null)
                    {
                        HorizonViewer.Visibility = Visibility.Visible;
                        HorizonViewer.Redraw();
                    }

                    if (SplitBarBorder != null) SplitBarBorder.Visibility = Visibility.Visible;
                    if (DirectionsBar != null)
                    {
                        DirectionsBar.Redraw();
                        Dispatcher.BeginInvoke(async () =>
                        {
                            await System.Threading.Tasks.Task.Delay(80);
                            if (_currentTab == "Horizon" && DirectionsBar != null)
                            {
                                DirectionsBar.Redraw();
                            }
                        });
                    }
                    if (ViewMap != null) ViewMap.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                // On large screens, Split View with both Horizon on top and Map on bottom
                if (RowHorizonTop != null)
                {
                    RowHorizonTop.Height = new GridLength(1.1, GridUnitType.Star);
                    RowHorizonTop.MinHeight = 220;
                }

                if (RowDirectionsBar != null)
                {
                    RowDirectionsBar.Height = GridLength.Auto;
                }

                if (RowHorizonBottom != null)
                {
                    RowHorizonBottom.Height = new GridLength(1.0, GridUnitType.Star);
                    RowHorizonBottom.MinHeight = 200;
                }

                if (HorizonViewer != null)
                {
                    HorizonViewer.Visibility = Visibility.Visible;
                    HorizonViewer.Redraw();
                }

                if (SplitBarBorder != null) SplitBarBorder.Visibility = Visibility.Visible;
                if (DirectionsBar != null) DirectionsBar.Redraw();
                if (ViewMap != null)
                {
                    ViewMap.Visibility = Visibility.Visible;
                    ViewMap.ResizeMap();
                    ViewMap.SyncMapFromViewModel(panTo: false);
                }
            }
        }

        UpdateCompactNavContent(_lastWindowWidth);

        UpdateTabButtonsTheme(tm.IsDark);
        UpdateCompactNavButtonsTheme(tm.IsDark);
    }

    private void UpdateCompactNavContent(double width)
    {
        if (BtnCompactNav == null) return;

        // If screen width is very compact (< 480px), use concise labels to ensure zero collision with action buttons
        var isVeryCompact = width is > 0 and < 480;

        BtnCompactNav.Content = _currentTab switch
        {
            "FullScreenMap" => "🗺️ Map ▾",
            "Celestial" => isVeryCompact ? "☀️ Sun/Moon ▾" : "☀️ Sun & Moon ▾",
            "HorizonMap" => isVeryCompact ? "🧭 View ▾" : "🧭 View Map ▾",
            "Horizon" => isVeryCompact ? "🌄 Horizon ▾" : "🌄 Horizon View ▾",
            "Tracks" => isVeryCompact ? "📁 GPX ▾" : "📁 Gpx Files ▾",
            "Options" => "⚙️ Options ▾",
            "About" => "ℹ️ About ▾",
            _ => "🗺️ Map ▾"
        };
    }

    private void BtnTabMap_Click(object sender, RoutedEventArgs e) => SwitchTab("FullScreenMap");
    private void BtnTabCelestial_Click(object sender, RoutedEventArgs e) => SwitchTab("Celestial");
    private void BtnTabAimMap_Click(object sender, RoutedEventArgs e) => SwitchTab("HorizonMap");
    private void BtnTabHorizon_Click(object sender, RoutedEventArgs e) => SwitchTab("Horizon");
    private void BtnTabTracks_Click(object sender, RoutedEventArgs e) => SwitchTab("Tracks");
    private void BtnTabOptions_Click(object sender, RoutedEventArgs e) => SwitchTab("Options");
    private void BtnTabAbout_Click(object sender, RoutedEventArgs e) => SwitchTab("About");

    private void BtnCompactNav_Click(object sender, RoutedEventArgs e)
    {
        if (CompactNavPanel == null) return;
        var willShow = CompactNavPanel.Visibility != Visibility.Visible;
        CompactNavPanel.Visibility = willShow ? Visibility.Visible : Visibility.Collapsed;
        if (CompactNavBackdrop != null)
        {
            CompactNavBackdrop.Visibility = willShow ? Visibility.Visible : Visibility.Collapsed;
        }

        if (willShow)
        {
            UpdateCompactNavButtonsTheme(ThemeManager.Current.IsDark);
        }
    }

    private void BtnCloseCompactNav_Click(object sender, RoutedEventArgs e)
    {
        CloseCompactNav();
    }

    private void CloseCompactNav()
    {
        if (CompactNavPanel != null) CompactNavPanel.Visibility = Visibility.Collapsed;
        if (CompactNavBackdrop != null) CompactNavBackdrop.Visibility = Visibility.Collapsed;
    }

    private void BtnNavPageMap_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("FullScreenMap");
        CloseCompactNav();
    }

    private void BtnNavPageCelestial_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("Celestial");
        CloseCompactNav();
    }

    private void BtnNavPageAimMap_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("HorizonMap");
        CloseCompactNav();
    }

    private void BtnNavPageHorizon_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("Horizon");
        CloseCompactNav();
    }

    private void BtnNavPageTracks_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("Tracks");
        CloseCompactNav();
    }

    private void BtnNavPageOptions_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("Options");
        CloseCompactNav();
    }

    private void BtnNavPageAbout_Click(object sender, RoutedEventArgs e)
    {
        SwitchTab("About");
        CloseCompactNav();
    }

    #region Title Bar Action Buttons (Record Track & GPS Toggle)

    private void BtnTitleRecordTrack_PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_isRecordButtonPressed) return;
        _isRecordButtonPressed = true;
        _isLongPressTriggered = false;

        if (BtnTitleRecordTrack != null)
        {
            BtnTitleRecordTrack.Opacity = 0.75;
        }

        if (_longPressRecordTimer == null)
        {
            _longPressRecordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            _longPressRecordTimer.Tick += LongPressRecordTimer_Tick;
        }

        _longPressRecordTimer.Stop();
        _longPressRecordTimer.Start();
    }

    private void LongPressRecordTimer_Tick(object? sender, EventArgs e)
    {
        _longPressRecordTimer?.Stop();
        if (!_isRecordButtonPressed) return;

        _isLongPressTriggered = true;
        _isRecordButtonPressed = false;

        if (BtnTitleRecordTrack != null)
        {
            BtnTitleRecordTrack.Opacity = 1.0;
        }

        if (FullScreenMapControlView == null) return;
        FullScreenMapControlView.ToggleRecording();
    }

    private void BtnTitleRecordTrack_PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (_longPressRecordTimer is { IsEnabled: true })
        {
            _longPressRecordTimer.Stop();
        }
    }

    private void BtnTitleRecordTrack_MouseLeave(object sender, MouseEventArgs e)
    {
        CancelRecordLongPress();
    }

    private void BtnTitleRecordTrack_LostCapture(object sender, MouseEventArgs e)
    {
        CancelRecordLongPress();
    }

    private void CancelRecordLongPress()
    {
        if (_longPressRecordTimer is { IsEnabled: true })
        {
            _longPressRecordTimer.Stop();
        }

        _isRecordButtonPressed = false;
        if (BtnTitleRecordTrack != null)
        {
            BtnTitleRecordTrack.Opacity = 1.0;
        }
    }

    private void BtnTitleRecordTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_longPressRecordTimer is { IsEnabled: true })
        {
            _longPressRecordTimer.Stop();
        }

        if (BtnTitleRecordTrack != null)
        {
            BtnTitleRecordTrack.Opacity = 1.0;
        }

        if (_isLongPressTriggered)
        {
            // Already handled by long press timer tick
            _isLongPressTriggered = false;
            _isRecordButtonPressed = false;
            return;
        }

        _isRecordButtonPressed = false;

        // Normal tap/click without holding: do NOT start/stop recording, prompt user to long press
        var isRecording = FullScreenMapControlView?.IsRecordingActive ?? false;
        ShowTrackActionToast(isRecording ? "Long press to stop recording" : "Long press to start recording");
    }

    private void BtnTitleToggleGps_PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_isGpsButtonPressed) return;
        _isGpsButtonPressed = true;
        _isGpsLongPressTriggered = false;

        if (BtnTitleToggleGps != null)
        {
            BtnTitleToggleGps.Opacity = 0.65;
        }

        if (_longPressGpsTimer == null)
        {
            _longPressGpsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            _longPressGpsTimer.Tick += LongPressGpsTimer_Tick;
        }

        _longPressGpsTimer.Stop();
        _longPressGpsTimer.Start();
    }

    private void LongPressGpsTimer_Tick(object? sender, EventArgs e)
    {
        _longPressGpsTimer?.Stop();
        if (!_isGpsButtonPressed) return;

        _isGpsLongPressTriggered = true;
        _isGpsButtonPressed = false;

        if (BtnTitleToggleGps != null)
        {
            BtnTitleToggleGps.Opacity = 1.0;
        }

        if (FullScreenMapControlView == null) return;
        if (FullScreenMapControlView.IsRecordingActive)
        {
            ShowTrackActionToast("GPS cannot be turned off while recording track", "⚠️");
            return;
        }

        FullScreenMapControlView.ToggleGps();
        var isGpsNow = FullScreenMapControlView.IsGpsActive;
        ShowTrackActionToast(isGpsNow ? "GPS turned on" : "GPS turned off", "🛰️");
    }

    private void BtnTitleToggleGps_PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (_longPressGpsTimer is { IsEnabled: true })
        {
            _longPressGpsTimer.Stop();
        }
    }

    private void BtnTitleToggleGps_MouseLeave(object sender, MouseEventArgs e)
    {
        CancelGpsLongPress();
    }

    private void BtnTitleToggleGps_LostCapture(object sender, MouseEventArgs e)
    {
        CancelGpsLongPress();
    }

    private void CancelGpsLongPress()
    {
        if (_longPressGpsTimer is { IsEnabled: true })
        {
            _longPressGpsTimer.Stop();
        }

        _isGpsButtonPressed = false;
        if (BtnTitleToggleGps != null)
        {
            BtnTitleToggleGps.Opacity = 1.0;
        }
    }

    private void BtnTitleToggleGps_Click(object sender, RoutedEventArgs e)
    {
        if (_longPressGpsTimer is { IsEnabled: true })
        {
            _longPressGpsTimer.Stop();
        }

        if (BtnTitleToggleGps != null)
        {
            BtnTitleToggleGps.Opacity = 1.0;
        }

        if (_isGpsLongPressTriggered)
        {
            _isGpsLongPressTriggered = false;
            _isGpsButtonPressed = false;
            return;
        }

        _isGpsButtonPressed = false;

        if (FullScreenMapControlView is { IsRecordingActive: true })
        {
            ShowTrackActionToast("GPS cannot be turned off while recording track", "⚠️");
            return;
        }

        var isGps = FullScreenMapControlView?.IsGpsActive ?? false;
        ShowTrackActionToast(isGps ? "Long press to turn off GPS" : "Long press to turn on GPS", "🛰️");
    }

    public void ShowTrackActionToast(string message, string icon = "ℹ️")
    {
        if (TrackActionToast == null || TxtTrackActionToast == null) return;

        TxtTrackActionToast.Text = message;
        if (TxtTrackActionToastIcon != null)
        {
            TxtTrackActionToastIcon.Text = icon;
        }

        TrackActionToast.Visibility = Visibility.Visible;

        if (_toastTimer == null)
        {
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                if (TrackActionToast != null)
                {
                    TrackActionToast.Visibility = Visibility.Collapsed;
                }
            };
        }
        else
        {
            _toastTimer.Stop();
        }

        _toastTimer.Start();
    }

    private void UpdateTitleBarButtonsState()
    {
        var tm = ThemeManager.Current;
        var isRecording = FullScreenMapControlView?.IsRecordingActive ?? false;
        var isGps = FullScreenMapControlView?.IsGpsActive ?? false;
        var gpsStatus = FullScreenMapControlView?.CurrentGpsStatusText ?? (isGps ? "GPS On" : "GPS Off");

        // 1. Record Track Button
        if (BtnTitleRecordTrack != null)
        {
            if (isRecording)
            {
                BtnTitleRecordTrack.Content = "⏹️";
                BtnTitleRecordTrack.Background = new SolidColorBrush(Color.FromArgb(255, 220, 38, 38)); // Red-600
                BtnTitleRecordTrack.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
                BtnTitleRecordTrack.Foreground = new SolidColorBrush(Colors.White);
                ToolTipService.SetToolTip(BtnTitleRecordTrack,
                    "Recording Track (Active) - Long press to stop recording");
            }
            else
            {
                if (IconTitleRecordTrack != null)
                {
                    IconTitleRecordTrack.IsRecording = false;
                    BtnTitleRecordTrack.Content = IconTitleRecordTrack;
                }

                BtnTitleRecordTrack.Background = tm.ButtonInactiveBackground;
                BtnTitleRecordTrack.BorderBrush = tm.ButtonInactiveBorder;
                BtnTitleRecordTrack.Foreground = tm.TextPrimary;
                ToolTipService.SetToolTip(BtnTitleRecordTrack, "Record Track - Long press to start recording");
            }
        }

        // 2. GPS On/Off Button
        if (BtnTitleToggleGps != null)
        {
            if (IconTitleGps != null)
            {
                BtnTitleToggleGps.Content = IconTitleGps;
            }

            if (isRecording)
            {
                // GPS must stay ON while track recording is active
                BtnTitleToggleGps.Background = tm.ButtonActiveBackground;
                BtnTitleToggleGps.BorderBrush = tm.ButtonActiveBorder;
                BtnTitleToggleGps.Foreground = tm.ButtonActiveForeground;
                BtnTitleToggleGps.Opacity = 0.95;
                ToolTipService.SetToolTip(BtnTitleToggleGps,
                    $"🛰️ {gpsStatus} (Track recording active - GPS cannot be turned off)");
            }
            else if (isGps)
            {
                BtnTitleToggleGps.Background = tm.ButtonActiveBackground;
                BtnTitleToggleGps.BorderBrush = tm.ButtonActiveBorder;
                BtnTitleToggleGps.Foreground = tm.ButtonActiveForeground;
                BtnTitleToggleGps.Opacity = 1.0;
                ToolTipService.SetToolTip(BtnTitleToggleGps, $"🛰️ {gpsStatus} - Long press to turn off GPS");
            }
            else
            {
                BtnTitleToggleGps.Background = tm.ButtonInactiveBackground;
                BtnTitleToggleGps.BorderBrush = tm.ButtonInactiveBorder;
                BtnTitleToggleGps.Foreground = tm.ButtonInactiveForeground;
                BtnTitleToggleGps.Opacity = 0.65;
                ToolTipService.SetToolTip(BtnTitleToggleGps, "🛰️ GPS: OFF - Long press to turn on GPS");
            }
        }
    }

    #endregion

    private void BtnUnitFeet_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsMetric = false;
        UpdateUnitsButtonsTheme(ThemeManager.Current.IsDark);
    }

    private void BtnUnitMeters_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsMetric = true;
        UpdateUnitsButtonsTheme(ThemeManager.Current.IsDark);
    }

    private void BtnToggleAppTheme_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsDarkTheme = !ViewModel.IsDarkTheme;
    }

    private void UpdateUnitsButtonsTheme(bool isDark)
    {
        var tm = ThemeManager.Current;
        var isMetric = ViewModel.IsMetric;

        void StyleUnitBtn(Button? btn, bool active)
        {
            if (btn == null) return;
            btn.Background = active ? tm.ButtonActiveBackground : tm.ButtonInactiveBackground;
            btn.BorderBrush = active ? tm.ButtonActiveBorder : tm.ButtonInactiveBorder;
            btn.Foreground = active ? tm.ButtonActiveForeground : tm.ButtonInactiveForeground;
            btn.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
        }

        StyleUnitBtn(BtnUnitFeet, !isMetric);
        StyleUnitBtn(BtnUnitMeters, isMetric);
    }

    public void ShowPmTilesModal()
    {
        if (!OfflineDataService.IsPmTilesSupported) return;

        if (PmTilesModalBackdrop != null) PmTilesModalBackdrop.Visibility = Visibility.Visible;
        if (PmTilesConfigModal != null)
        {
            PmTilesConfigModal.SetCompactMode(_isSmallScreen);
            PmTilesConfigModal.Visibility = Visibility.Visible;
            PmTilesConfigModal.ShowWithLoading();
        }
    }

    public void HidePmTilesModal()
    {
        if (PmTilesModalBackdrop != null) PmTilesModalBackdrop.Visibility = Visibility.Collapsed;
        if (PmTilesConfigModal != null) PmTilesConfigModal.Visibility = Visibility.Collapsed;
        FullScreenMapControlView?.SyncElevationLayers();
    }

    public void ShowGeoNamesSearchModal()
    {
        if (GeoNamesSearchBackdrop != null) GeoNamesSearchBackdrop.Visibility = Visibility.Visible;
        if (GeoNamesSearchModal != null)
        {
            GeoNamesSearchModal.Visibility = Visibility.Visible;
            GeoNamesSearchModal.FocusSearchInput();
        }
    }

    public void HideGeoNamesSearchModal()
    {
        if (GeoNamesSearchBackdrop != null) GeoNamesSearchBackdrop.Visibility = Visibility.Collapsed;
        if (GeoNamesSearchModal != null) GeoNamesSearchModal.Visibility = Visibility.Collapsed;
    }

    private void BtnCloseGeoNamesSearch_Click(object sender, RoutedEventArgs e)
    {
        HideGeoNamesSearchModal();
    }

    public void ShowCelestialInfo()
    {
        SwitchTab("Celestial");
    }

    private void UpdateGeoNamesConfigDisplay()
    {
        var isConfigured = GeoNamesService.IsConfigured;
        if (TxtGeoNamesUsernameInput != null)
        {
            TxtGeoNamesUsernameInput.Text = GeoNamesService.Username ?? "";
        }

        if (TxtGeoNamesConfigStatus != null)
        {
            if (isConfigured)
            {
                TxtGeoNamesConfigStatus.Text = $"Active account: {GeoNamesService.Username}";
                TxtGeoNamesConfigStatus.Foreground = ThemeManager.Current.Accent;
            }
            else
            {
                TxtGeoNamesConfigStatus.Text =
                    "No username configured. Register free at geonames.org to enable location search.";
                TxtGeoNamesConfigStatus.Foreground = ThemeManager.Current.TextMuted;
            }
        }

        GeoNamesSearchModal?.UpdateAccountInfo();
    }

    private void BtnSaveGeoNamesUsername_Click(object sender, RoutedEventArgs e)
    {
        var username = TxtGeoNamesUsernameInput?.Text?.Trim() ?? "";
        GeoNamesService.Username = username;
        UpdateGeoNamesConfigDisplay();
        if (GeoNamesService.IsConfigured && TxtGeoNamesConfigStatus != null)
        {
            TxtGeoNamesConfigStatus.Text = $"Saved! Active account: {GeoNamesService.Username}";
            TxtGeoNamesConfigStatus.Foreground = ThemeManager.Current.Accent;
        }
    }

    private void UpdateMapTilerConfigDisplay()
    {
        var isConfigured = MapTilerService.IsConfigured;
        if (TxtMapTilerApiKeyInput != null)
        {
            TxtMapTilerApiKeyInput.Text = MapTilerService.ApiKey ?? "";
        }

        if (TxtMapTilerConfigStatus != null)
        {
            if (isConfigured)
            {
                var key = MapTilerService.ApiKey ?? "";
                var masked = key.Length > 8 ? $"{key.Substring(0, 4)}...{key.Substring(key.Length - 4)}" : key;
                TxtMapTilerConfigStatus.Text = $"Active API key configured: {masked}";
                TxtMapTilerConfigStatus.Foreground = ThemeManager.Current.Accent;
            }
            else
            {
                TxtMapTilerConfigStatus.Text =
                    "No API key configured. Sign up free at maptiler.com to enable weather overlays.";
                TxtMapTilerConfigStatus.Foreground = ThemeManager.Current.TextMuted;
            }
        }

        FullScreenMapControlView?.UpdateMapTilerState();
    }

    private void BtnSaveMapTilerApiKey_Click(object sender, RoutedEventArgs e)
    {
        var apiKey = TxtMapTilerApiKeyInput?.Text?.Trim() ?? "";
        MapTilerService.ApiKey = apiKey;
        UpdateMapTilerConfigDisplay();
        if (MapTilerService.IsConfigured && TxtMapTilerConfigStatus != null)
        {
            TxtMapTilerConfigStatus.Text = "Saved! MapTiler weather overlays enabled in map tools menu.";
            TxtMapTilerConfigStatus.Foreground = ThemeManager.Current.Accent;
        }
    }

    private void UpdateDropboxConfigDisplay()
    {
        var isConfigured = DropboxSyncService.IsConfigured;
        if (TxtDropboxStatusHeader != null)
        {
            if (isConfigured)
            {
                TxtDropboxStatusHeader.Text = $"Status: Connected as {DropboxSyncService.AccountInfo ?? "Dropbox Account"}";
                TxtDropboxStatusHeader.Foreground = ThemeManager.Current.Accent;
            }
            else
            {
                TxtDropboxStatusHeader.Text = "Status: Not Connected";
                TxtDropboxStatusHeader.Foreground = ThemeManager.Current.TextMuted;
            }
        }

        if (TxtDropboxStatusDetail != null)
        {
            if (isConfigured)
            {
                var pendingCount = DropboxSyncService.PendingCount;
                if (DropboxSyncService.IsCircuitBreakerTripped)
                {
                    TxtDropboxStatusDetail.Text = $"Connection paused (offline or server error). {pendingCount} item(s) pending sync when online.";
                }
                else if (DropboxSyncService.LastSyncUtc.HasValue)
                {
                    TxtDropboxStatusDetail.Text = $"Last synced: {DropboxSyncService.LastSyncUtc.Value.ToLocalTime():g} · {pendingCount} item(s) pending";
                }
                else if (!string.IsNullOrEmpty(DropboxSyncService.LastStatusMessage))
                {
                    TxtDropboxStatusDetail.Text = $"{DropboxSyncService.LastStatusMessage} · {pendingCount} item(s) pending";
                }
                else
                {
                    TxtDropboxStatusDetail.Text = $"Ready to sync · {pendingCount} item(s) pending";
                }
            }
            else
            {
                TxtDropboxStatusDetail.Text = "Enter an access token below to connect your Dropbox account.";
            }
        }

        if (PanelDropboxConnect != null)
        {
            PanelDropboxConnect.Visibility = isConfigured ? Visibility.Collapsed : Visibility.Visible;
        }

        if (TxtDropboxAppKeyInput != null && string.IsNullOrEmpty(TxtDropboxAppKeyInput.Text))
        {
            TxtDropboxAppKeyInput.Text = DropboxSyncService.AppKey ?? "";
        }

        if (TxtDropboxRedirectUriValue != null)
        {
            TxtDropboxRedirectUriValue.Text = DropboxSyncService.OAuthRedirectUri;
        }

        if (PanelDropboxActions != null)
        {
            PanelDropboxActions.Visibility = isConfigured ? Visibility.Visible : Visibility.Collapsed;
        }

        if (ChkDropboxSyncTracksWaypoints != null)
        {
            ChkDropboxSyncTracksWaypoints.IsChecked = DropboxSyncService.AutoSyncTracksAndWaypoints;
        }
        if (ChkDropboxSyncPings != null)
        {
            ChkDropboxSyncPings.IsChecked = DropboxSyncService.AutoSyncHourlyPings;
        }
    }

    private async void BtnLoginDropboxOAuth_Click(object sender, RoutedEventArgs e)
    {
        var appKey = TxtDropboxAppKeyInput?.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(appKey))
        {
            appKey = DropboxSyncService.AppKey ?? "";
        }

        if (string.IsNullOrWhiteSpace(appKey))
        {
            if (TxtDropboxStatusDetail != null)
            {
                TxtDropboxStatusDetail.Text = "Please enter your Dropbox App Key (Client ID) in the field below to launch 1-click login.";
                TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.OrangeRed);
            }
            return;
        }

        // Save app key so user doesn't have to retype it
        AppSettingsService.SaveDropboxAppKey(appKey);
        DropboxSyncService.AppKey = appKey;

        if (BtnLoginDropboxOAuth != null)
        {
            BtnLoginDropboxOAuth.IsEnabled = false;
            BtnLoginDropboxOAuth.Content = "⏳ Waiting for browser...";
        }

        if (TxtDropboxStatusDetail != null)
        {
            TxtDropboxStatusDetail.Text = "Browser opened. Click 'Allow' in Dropbox to complete authorization.";
            TxtDropboxStatusDetail.Foreground = ThemeManager.Current.Accent;
        }

        try
        {
            var res = await DropboxSyncService.StartOAuthPkceFlowAsync(appKey);
            if (res.Success)
            {
                UpdateDropboxConfigDisplay();
            }
            else
            {
                if (TxtDropboxStatusDetail != null)
                {
                    TxtDropboxStatusDetail.Text = $"Authorization failed: {res.ErrorMessage}";
                    TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.Red);
                }
            }
        }
        catch (Exception ex)
        {
            if (TxtDropboxStatusDetail != null)
            {
                TxtDropboxStatusDetail.Text = $"Error: {ex.Message}";
                TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.Red);
            }
        }
        finally
        {
            if (BtnLoginDropboxOAuth != null)
            {
                BtnLoginDropboxOAuth.IsEnabled = true;
                BtnLoginDropboxOAuth.Content = "☁️ Log In with Dropbox (1-Click)";
            }
        }
    }

    private void BtnToggleDropboxInstructions_Click(object sender, RoutedEventArgs e)
    {
        if (PanelDropboxInstructions == null) return;
        var isVisible = PanelDropboxInstructions.Visibility == Visibility.Visible;
        PanelDropboxInstructions.Visibility = isVisible ? Visibility.Collapsed : Visibility.Visible;
        if (BtnToggleDropboxInstructions != null)
        {
            BtnToggleDropboxInstructions.Content = isVisible
                ? "▶ How to Set Up a Dropbox App (Instructions & Permissions)"
                : "▲ Hide Dropbox App Setup Instructions";
        }
    }

    private void BtnToggleManualToken_Click(object sender, RoutedEventArgs e)
    {
        if (PanelManualTokenInput == null) return;
        var isVisible = PanelManualTokenInput.Visibility == Visibility.Visible;
        PanelManualTokenInput.Visibility = isVisible ? Visibility.Collapsed : Visibility.Visible;
        if (BtnToggleManualToken != null)
        {
            BtnToggleManualToken.Content = isVisible
                ? "▼ Or enter an Access Token manually"
                : "▲ Hide manual Access Token entry";
        }
    }

    private async void BtnConnectDropbox_Click(object sender, RoutedEventArgs e)
    {
        var token = TxtDropboxTokenInput?.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(token))
        {
            if (TxtDropboxStatusDetail != null)
            {
                TxtDropboxStatusDetail.Text = "Please paste a valid Dropbox access token first.";
                TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.Red);
            }
            return;
        }

        if (BtnConnectDropbox != null)
        {
            BtnConnectDropbox.IsEnabled = false;
            BtnConnectDropbox.Content = "Connecting...";
        }

        try
        {
            var res = await DropboxSyncService.ConnectWithTokenAsync(token);
            if (res.Success)
            {
                if (TxtDropboxTokenInput != null) TxtDropboxTokenInput.Text = "";
                UpdateDropboxConfigDisplay();
            }
            else
            {
                if (TxtDropboxStatusDetail != null)
                {
                    TxtDropboxStatusDetail.Text = $"Connection failed: {res.ErrorMessage}";
                    TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.Red);
                }
            }
        }
        catch (Exception ex)
        {
            if (TxtDropboxStatusDetail != null)
            {
                TxtDropboxStatusDetail.Text = $"Error connecting: {ex.Message}";
                TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Colors.Red);
            }
        }
        finally
        {
            if (BtnConnectDropbox != null)
            {
                BtnConnectDropbox.IsEnabled = true;
                BtnConnectDropbox.Content = "Connect";
            }
        }
    }

    private void BtnDisconnectDropbox_Click(object sender, RoutedEventArgs e)
    {
        DropboxSyncService.Disconnect();
        UpdateDropboxConfigDisplay();
    }

    private async void BtnSyncDropboxNow_Click(object sender, RoutedEventArgs e)
    {
        if (BtnSyncDropboxNow != null)
        {
            BtnSyncDropboxNow.IsEnabled = false;
            BtnSyncDropboxNow.Content = "⏳ Syncing...";
        }

        try
        {
            var res = await DropboxSyncService.ProcessPendingQueueAsync(forceAll: true);
            UpdateDropboxConfigDisplay();
            if (BtnSyncDropboxNow != null)
            {
                if (res.Success)
                {
                    BtnSyncDropboxNow.Content = "✓ Done";
                    await Task.Delay(2000);
                }
                else
                {
                    BtnSyncDropboxNow.Content = "⚠️ Sync Error";
                    if (TxtDropboxStatusDetail != null)
                    {
                        TxtDropboxStatusDetail.Text = $"Sync error: {res.ErrorMessage}";
                        TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
                    }
                    await Task.Delay(3500);
                }
            }
        }
        catch (Exception ex)
        {
            AppErrorLogService.LogError("Dropbox", $"Sync button error: {ex.Message}", ex);
            if (TxtDropboxStatusDetail != null)
            {
                TxtDropboxStatusDetail.Text = $"Sync error: {ex.Message}";
                TxtDropboxStatusDetail.Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
            }
        }
        finally
        {
            if (BtnSyncDropboxNow != null)
            {
                BtnSyncDropboxNow.Content = "🔄 Sync Pending Now";
                BtnSyncDropboxNow.IsEnabled = true;
            }
        }
    }

    private void ChkDropboxSyncTracksWaypoints_Click(object sender, RoutedEventArgs e)
    {
        var enabled = ChkDropboxSyncTracksWaypoints?.IsChecked == true;
        DropboxSyncService.AutoSyncTracksAndWaypoints = enabled;
        AppSettingsService.SaveDropboxSyncTracksWaypoints(enabled);
        UpdateDropboxConfigDisplay();
    }

    private void ChkDropboxSyncPings_Click(object sender, RoutedEventArgs e)
    {
        var enabled = ChkDropboxSyncPings?.IsChecked == true;
        DropboxSyncService.AutoSyncHourlyPings = enabled;
        AppSettingsService.SaveDropboxSyncPings(enabled);
        UpdateDropboxConfigDisplay();
    }

    #region Error Log Modal and Card

    private void UpdateErrorLogDisplay()
    {
        var count = AppErrorLogService.GetRecentErrorCount();
        var tm = ThemeManager.Current;

        if (count == 0)
        {
            if (TxtErrorLogStatus != null)
            {
                TxtErrorLogStatus.Text = "No errors in the last 24 hours";
                TxtErrorLogStatus.Foreground = tm.TextPrimary;
            }
            if (TxtErrorLogDetail != null)
            {
                TxtErrorLogDetail.Text = "All background services running smoothly.";
                TxtErrorLogDetail.Foreground = tm.TextSecondary;
            }
            if (BtnViewErrorLog != null)
            {
                BtnViewErrorLog.Content = "📋 View Error Log";
            }
        }
        else
        {
            if (TxtErrorLogStatus != null)
            {
                TxtErrorLogStatus.Text = $"⚠️ {count} error{(count > 1 ? "s" : "")} recorded in the last 24 hours";
                TxtErrorLogStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
            }
            if (TxtErrorLogDetail != null)
            {
                TxtErrorLogDetail.Text = "Review error details to troubleshoot background sync or operations.";
                TxtErrorLogDetail.Foreground = tm.TextSecondary;
            }
            if (BtnViewErrorLog != null)
            {
                BtnViewErrorLog.Content = $"📋 View Error Log ({count})";
            }
        }
    }

    private void BtnViewErrorLog_Click(object sender, RoutedEventArgs e)
    {
        ShowErrorLogModal();
    }

    public void ShowErrorLogModal()
    {
        PopulateErrorLogModalItems();
        if (ErrorLogModalBackdrop != null) ErrorLogModalBackdrop.Visibility = Visibility.Visible;
        if (ErrorLogModal != null) ErrorLogModal.Visibility = Visibility.Visible;
        ErrorLogScrollViewer?.ScrollToTop();
    }

    public void HideErrorLogModal()
    {
        if (ErrorLogModalBackdrop != null) ErrorLogModalBackdrop.Visibility = Visibility.Collapsed;
        if (ErrorLogModal != null) ErrorLogModal.Visibility = Visibility.Collapsed;
    }

    private void BtnCloseErrorLog_Click(object sender, RoutedEventArgs e)
    {
        HideErrorLogModal();
    }

    private void BtnClearErrorLog_Click(object sender, RoutedEventArgs e)
    {
        AppErrorLogService.Clear();
        PopulateErrorLogModalItems();
        UpdateErrorLogDisplay();
    }

    private async void BtnCopyErrorLog_Click(object sender, RoutedEventArgs e)
    {
        var logText = AppErrorLogService.ExportLogAsText();
        try
        {
            await System.Windows.Clipboard.SetTextAsync(logText);
        }
        catch { }

        try
        {
            Interop.ExecuteJavaScriptVoid(@"
                if (navigator.clipboard && navigator.clipboard.writeText) {
                    navigator.clipboard.writeText($0);
                }
            ", logText);
        }
        catch { }

        if (BtnCopyErrorLog != null)
        {
            var origContent = BtnCopyErrorLog.Content;
            BtnCopyErrorLog.Content = "✓ Copied!";
            await Task.Delay(2000);
            BtnCopyErrorLog.Content = origContent;
        }
    }

    private void PopulateErrorLogModalItems()
    {
        if (PanelErrorLogItems == null) return;
        PanelErrorLogItems.Children.Clear();

        var tm = ThemeManager.Current;
        var errors = AppErrorLogService.GetRecentErrors();

        if (errors.Count == 0)
        {
            var emptyPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40, 0, 40)
            };

            var icon = new TextBlock
            {
                Text = "✓",
                FontSize = 36,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };

            var title = new TextBlock
            {
                Text = "No errors recorded in the last 24 hours.",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = tm.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var subtitle = new TextBlock
            {
                Text = "Background synchronization and operations are running normally.",
                FontSize = 11,
                Foreground = tm.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };

            emptyPanel.Children.Add(icon);
            emptyPanel.Children.Add(title);
            emptyPanel.Children.Add(subtitle);
            PanelErrorLogItems.Children.Add(emptyPanel);
            return;
        }

        foreach (var entry in errors)
        {
            var itemBorder = new Border
            {
                Background = tm.ButtonInactiveBackground,
                BorderBrush = tm.ButtonInactiveBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var itemStack = new StackPanel { Orientation = Orientation.Vertical };

            // Header row: Category Badge & Timestamp
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var categoryBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(50, 239, 68, 68)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 239, 68, 68)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            categoryBadge.Child = new TextBlock
            {
                Text = entry.Category.ToUpperInvariant(),
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
            };
            Grid.SetColumn(categoryBadge, 0);
            headerGrid.Children.Add(categoryBadge);

            var timeBlock = new TextBlock
            {
                Text = entry.FormattedTime,
                FontSize = 9.5,
                Foreground = tm.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(timeBlock, 1);
            headerGrid.Children.Add(timeBlock);

            itemStack.Children.Add(headerGrid);

            // Message text
            var msgBlock = new TextBlock
            {
                Text = entry.Message,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = tm.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            itemStack.Children.Add(msgBlock);

            // Details block (if present)
            if (entry.HasDetails)
            {
                var detailsBorder = new Border
                {
                    Background = tm.HeaderBackground,
                    BorderBrush = tm.HeaderBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 6, 0, 0)
                };
                detailsBorder.Child = new TextBlock
                {
                    Text = entry.Details,
                    FontSize = 9.5,
                    Foreground = tm.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Consolas, Courier New, monospace")
                };
                itemStack.Children.Add(detailsBorder);
            }

            itemBorder.Child = itemStack;
            PanelErrorLogItems.Children.Add(itemBorder);
        }
    }

    #endregion

    private void SetupOptionsInputAutoScroll()
    {
        if (TxtMapTilerApiKeyInput != null)
        {
            TxtMapTilerApiKeyInput.GotFocus += (s, e) =>
            {
                ScrollOptionsCardIntoView(CardOptionsMapTiler);
            };
        }

        if (TxtGeoNamesUsernameInput != null)
        {
            TxtGeoNamesUsernameInput.GotFocus += (s, e) =>
            {
                ScrollOptionsCardIntoView(CardOptionsGeoNames);
            };
        }

        if (TxtDropboxTokenInput != null)
        {
            TxtDropboxTokenInput.GotFocus += (s, e) =>
            {
                ScrollOptionsCardIntoView(CardOptionsDropbox);
            };
        }

        if (TxtDropboxAppKeyInput != null)
        {
            TxtDropboxAppKeyInput.GotFocus += (s, e) =>
            {
                ScrollOptionsCardIntoView(CardOptionsDropbox);
            };
        }
    }

    private void ScrollOptionsCardIntoView(FrameworkElement? card)
    {
        if (OptionsScrollViewer == null || OptionsPageContainer == null || card == null) return;

        double offset = 0;
        foreach (UIElement child in OptionsPageContainer.Children)
        {
            if (child == card) break;
            if (child is FrameworkElement fe && fe.Visibility == Visibility.Visible)
            {
                offset += fe.ActualHeight + fe.Margin.Top + fe.Margin.Bottom;
            }
        }

        // Scroll so the card is near the top of the viewport (with a 16px top buffer)
        var targetOffset = Math.Max(0, offset - 16);
        OptionsScrollViewer.ScrollToVerticalOffset(targetOffset);

        // Re-apply after short delay to account for soft keyboard slide animation
        Dispatcher.BeginInvoke(async () =>
        {
            await System.Threading.Tasks.Task.Delay(280);
            OptionsScrollViewer.ScrollToVerticalOffset(targetOffset);
        });
    }

    private void BtnOpenPmTilesConfig_Click(object sender, RoutedEventArgs e)
    {
        ShowPmTilesModal();
    }

    private void BtnClosePmTilesModal_Click(object sender, RoutedEventArgs e)
    {
        HidePmTilesModal();
    }

    private void ApplyPmTilesOnMaps()
    {
        if (!OfflineDataService.IsPmTilesSupported) return;

        FullScreenMapControlView?.UpdatePmTilesLayers();
        FullScreenMapControlView?.SyncElevationLayers();
        FullScreenMapControlView?.SetBaseLayer("pmtiles");
        ViewMap?.UpdatePmTilesLayers();
        ViewMap?.SetBaseLayer("pmtiles");
        ViewModel.StatusMessage = "Applied offline PMTiles map layer(s).";
    }

    private void UpdateTheme(bool isDark)
    {
        var tm = ThemeManager.Current;

        // 1. Top Bar & App Header
        if (TopHeaderBorder != null)
        {
            TopHeaderBorder.Background = tm.HeaderBackground;
            TopHeaderBorder.BorderBrush = tm.HeaderBorder;
        }

        if (TxtAppTitle != null)
        {
            TxtAppTitle.Foreground = tm.TextPrimary;
        }

        // Tabs container
        if (TabsBorder != null)
        {
            TabsBorder.Background = tm.ButtonInactiveBackground;
            TabsBorder.BorderBrush = tm.ButtonInactiveBorder;
        }

        // Header Action Buttons
        UpdateTitleBarButtonsState();

        // 2. Main Root Grid Background
        if (MainRootGrid != null)
        {
            MainRootGrid.Background = tm.PageBackground;
        }

        // 3. Middle Split Directions Bar & Refresh Button
        if (SplitBarBorder != null)
        {
            SplitBarBorder.Background = tm.SplitBarBackground;
            SplitBarBorder.BorderBrush = tm.SplitBarBorder;
        }

        if (BtnRefresh != null)
        {
            BtnRefresh.Background = tm.ButtonInactiveBackground;
            BtnRefresh.BorderBrush = tm.ButtonInactiveBorder;
            BtnRefresh.Foreground = tm.Accent;
        }

        // 4. Options Full-Sized Page Card Styling
        var cardBg = isDark
            ? new SolidColorBrush(Color.FromArgb(255, 30, 41, 59))
            : new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
        var cardBorder = isDark
            ? new SolidColorBrush(Color.FromArgb(255, 51, 65, 85))
            : new SolidColorBrush(Color.FromArgb(255, 226, 232, 240));

        void StyleOptionsCard(Border? card)
        {
            if (card == null) return;
            card.Background = cardBg;
            card.BorderBrush = cardBorder;
        }

        StyleOptionsCard(OptionsHeaderCard);
        StyleOptionsCard(CardOptionsUnits);
        StyleOptionsCard(CardOptionsOffline);
        StyleOptionsCard(CardOptionsTheme);
        StyleOptionsCard(CardOptionsGeoNames);
        StyleOptionsCard(CardOptionsMapTiler);
        StyleOptionsCard(CardOptionsDropbox);
        StyleOptionsCard(CardOptionsErrors);
        StyleOptionsCard(CardOptionsUpdates);

        if (TxtOptionsPageTitle != null) TxtOptionsPageTitle.Foreground = tm.TextPrimary;
        if (TxtOptionsPageSubtitle != null) TxtOptionsPageSubtitle.Foreground = tm.TextSecondary;
        if (TxtSectionUnits != null) TxtSectionUnits.Foreground = tm.TextPrimary;
        if (TxtUnitsHelp != null) TxtUnitsHelp.Foreground = tm.TextSecondary;
        if (TxtSectionOffline != null) TxtSectionOffline.Foreground = tm.TextPrimary;
        if (TxtOfflineHelp != null) TxtOfflineHelp.Foreground = tm.TextSecondary;
        if (TxtSectionTheme != null) TxtSectionTheme.Foreground = tm.TextPrimary;
        if (TxtThemeHelp != null) TxtThemeHelp.Foreground = tm.TextSecondary;
        if (TxtSectionGeoNames != null) TxtSectionGeoNames.Foreground = tm.TextPrimary;
        if (TxtGeoNamesHelp != null) TxtGeoNamesHelp.Foreground = tm.TextSecondary;
        if (TxtGeoNamesUsernameInput != null)
        {
            TxtGeoNamesUsernameInput.Background = tm.ButtonInactiveBackground;
            TxtGeoNamesUsernameInput.Foreground = tm.TextPrimary;
            TxtGeoNamesUsernameInput.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (BtnSaveGeoNamesUsername != null)
        {
            BtnSaveGeoNamesUsername.Background = tm.ButtonInactiveBackground;
            BtnSaveGeoNamesUsername.BorderBrush = tm.ButtonInactiveBorder;
            BtnSaveGeoNamesUsername.Foreground = tm.TextPrimary;
        }

        if (TxtSectionMapTiler != null) TxtSectionMapTiler.Foreground = tm.TextPrimary;
        if (TxtMapTilerHelp != null) TxtMapTilerHelp.Foreground = tm.TextSecondary;
        if (TxtMapTilerApiKeyInput != null)
        {
            TxtMapTilerApiKeyInput.Background = tm.ButtonInactiveBackground;
            TxtMapTilerApiKeyInput.Foreground = tm.TextPrimary;
            TxtMapTilerApiKeyInput.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (BtnSaveMapTilerApiKey != null)
        {
            BtnSaveMapTilerApiKey.Background = tm.ButtonInactiveBackground;
            BtnSaveMapTilerApiKey.BorderBrush = tm.ButtonInactiveBorder;
            BtnSaveMapTilerApiKey.Foreground = tm.TextPrimary;
        }

        if (TxtSectionDropbox != null) TxtSectionDropbox.Foreground = tm.TextPrimary;
        if (TxtDropboxHelp != null) TxtDropboxHelp.Foreground = tm.TextSecondary;
        if (BorderDropboxStatus != null)
        {
            BorderDropboxStatus.Background = tm.ButtonInactiveBackground;
            BorderDropboxStatus.BorderBrush = tm.ButtonInactiveBorder;
        }
        if (TxtDropboxStatusHeader != null)
        {
            TxtDropboxStatusHeader.Foreground = DropboxSyncService.IsConfigured ? tm.Accent : tm.TextMuted;
        }
        if (TxtDropboxStatusDetail != null) TxtDropboxStatusDetail.Foreground = tm.TextSecondary;
        if (BtnLoginDropboxOAuth != null)
        {
            BtnLoginDropboxOAuth.Background = tm.Accent;
            BtnLoginDropboxOAuth.BorderBrush = tm.Accent;
            BtnLoginDropboxOAuth.Foreground = new SolidColorBrush(Colors.White);
        }
        if (TxtDropboxAppKeyLabel != null) TxtDropboxAppKeyLabel.Foreground = tm.TextPrimary;
        if (TxtDropboxAppKeyInput != null)
        {
            TxtDropboxAppKeyInput.Background = tm.ButtonInactiveBackground;
            TxtDropboxAppKeyInput.Foreground = tm.TextPrimary;
            TxtDropboxAppKeyInput.BorderBrush = tm.ButtonInactiveBorder;
        }
        if (BtnToggleDropboxInstructions != null)
        {
            BtnToggleDropboxInstructions.Foreground = tm.Accent;
        }
        if (PanelDropboxInstructions != null)
        {
            PanelDropboxInstructions.Background = tm.ButtonInactiveBackground;
            PanelDropboxInstructions.BorderBrush = tm.ButtonInactiveBorder;
        }
        if (TxtDropboxInstructTitle != null) TxtDropboxInstructTitle.Foreground = tm.TextPrimary;
        if (TxtDropboxStep1 != null) TxtDropboxStep1.Foreground = tm.TextPrimary;
        if (TxtDropboxConsoleUrl != null) TxtDropboxConsoleUrl.Foreground = tm.Accent;
        if (TxtDropboxStep2 != null) TxtDropboxStep2.Foreground = tm.TextPrimary;
        if (TxtDropboxStep2Detail != null) TxtDropboxStep2Detail.Foreground = tm.TextSecondary;
        if (TxtDropboxStep3 != null) TxtDropboxStep3.Foreground = tm.TextPrimary;
        if (TxtDropboxStep3Permissions != null) TxtDropboxStep3Permissions.Foreground = tm.Accent;
        if (TxtDropboxStep3Note != null) TxtDropboxStep3Note.Foreground = tm.TextSecondary;
        if (TxtDropboxStep4 != null) TxtDropboxStep4.Foreground = tm.TextPrimary;
        if (TxtDropboxStep4Detail != null) TxtDropboxStep4Detail.Foreground = tm.TextSecondary;
        if (TxtDropboxRedirectUriValue != null) TxtDropboxRedirectUriValue.Foreground = tm.Accent;
        if (TxtDropboxStep5 != null) TxtDropboxStep5.Foreground = tm.TextPrimary;

        if (BtnToggleManualToken != null)
        {
            BtnToggleManualToken.Foreground = tm.TextSecondary;
        }
        if (TxtDropboxTokenLabel != null) TxtDropboxTokenLabel.Foreground = tm.TextPrimary;
        if (TxtDropboxTokenHint != null) TxtDropboxTokenHint.Foreground = tm.TextSecondary;
        if (TxtDropboxTokenInput != null)
        {
            TxtDropboxTokenInput.Background = tm.ButtonInactiveBackground;
            TxtDropboxTokenInput.Foreground = tm.TextPrimary;
            TxtDropboxTokenInput.BorderBrush = tm.ButtonInactiveBorder;
        }
        if (BtnConnectDropbox != null)
        {
            BtnConnectDropbox.Background = tm.ButtonInactiveBackground;
            BtnConnectDropbox.BorderBrush = tm.ButtonInactiveBorder;
            BtnConnectDropbox.Foreground = tm.TextPrimary;
        }
        if (BtnSyncDropboxNow != null)
        {
            BtnSyncDropboxNow.Background = tm.ButtonInactiveBackground;
            BtnSyncDropboxNow.BorderBrush = tm.ButtonInactiveBorder;
            BtnSyncDropboxNow.Foreground = tm.TextPrimary;
        }
        if (BtnDisconnectDropbox != null)
        {
            BtnDisconnectDropbox.Background = tm.ButtonInactiveBackground;
            BtnDisconnectDropbox.BorderBrush = tm.ButtonInactiveBorder;
            BtnDisconnectDropbox.Foreground = tm.TextPrimary;
        }
        if (ChkDropboxSyncTracksWaypoints != null) ChkDropboxSyncTracksWaypoints.Foreground = tm.TextPrimary;
        if (ChkDropboxSyncPings != null) ChkDropboxSyncPings.Foreground = tm.TextPrimary;

        if (TxtSectionErrors != null) TxtSectionErrors.Foreground = tm.TextPrimary;
        if (TxtErrorsHelp != null) TxtErrorsHelp.Foreground = tm.TextSecondary;
        if (TxtErrorLogDetail != null) TxtErrorLogDetail.Foreground = tm.TextSecondary;
        if (BtnViewErrorLog != null)
        {
            BtnViewErrorLog.Background = tm.ButtonInactiveBackground;
            BtnViewErrorLog.BorderBrush = tm.ButtonInactiveBorder;
            BtnViewErrorLog.Foreground = tm.TextPrimary;
        }

        if (ErrorLogModal != null)
        {
            ErrorLogModal.Background = cardBg;
            ErrorLogModal.BorderBrush = cardBorder;
        }
        if (ErrorLogHeader != null)
        {
            ErrorLogHeader.Background = tm.HeaderBackground;
            ErrorLogHeader.BorderBrush = tm.HeaderBorder;
        }
        if (TxtErrorLogModalTitle != null) TxtErrorLogModalTitle.Foreground = tm.TextPrimary;
        if (BtnCloseErrorLogHeader != null)
        {
            BtnCloseErrorLogHeader.Background = tm.ButtonInactiveBackground;
            BtnCloseErrorLogHeader.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseErrorLogHeader.Foreground = tm.TextPrimary;
        }
        if (ErrorLogFooter != null)
        {
            ErrorLogFooter.Background = tm.HeaderBackground;
            ErrorLogFooter.BorderBrush = tm.HeaderBorder;
        }
        if (BtnCopyErrorLog != null)
        {
            BtnCopyErrorLog.Background = tm.ButtonInactiveBackground;
            BtnCopyErrorLog.BorderBrush = tm.ButtonInactiveBorder;
            BtnCopyErrorLog.Foreground = tm.TextPrimary;
        }
        if (BtnClearErrorLog != null)
        {
            BtnClearErrorLog.Background = tm.ButtonInactiveBackground;
            BtnClearErrorLog.BorderBrush = tm.ButtonInactiveBorder;
            BtnClearErrorLog.Foreground = tm.TextSecondary;
        }
        if (BtnCloseErrorLogFooter != null)
        {
            BtnCloseErrorLogFooter.Background = tm.Accent;
            BtnCloseErrorLogFooter.BorderBrush = tm.Accent;
            BtnCloseErrorLogFooter.Foreground = new SolidColorBrush(Colors.White);
        }

        UpdateErrorLogDisplay();
        if (ErrorLogModal?.Visibility == Visibility.Visible)
        {
            PopulateErrorLogModalItems();
        }

        if (TxtSectionUpdates != null) TxtSectionUpdates.Foreground = tm.TextPrimary;
        if (TxtUpdatesHelp != null) TxtUpdatesHelp.Foreground = tm.TextSecondary;
        if (BtnCheckUpdates != null)
        {
            BtnCheckUpdates.Background = tm.ButtonInactiveBackground;
            BtnCheckUpdates.BorderBrush = tm.ButtonInactiveBorder;
            BtnCheckUpdates.Foreground = tm.Accent;
        }

        if (BtnOpenPmTilesConfig != null)
        {
            BtnOpenPmTilesConfig.Background = tm.ButtonInactiveBackground;
            BtnOpenPmTilesConfig.BorderBrush = tm.ButtonInactiveBorder;
            BtnOpenPmTilesConfig.Foreground = tm.TextPrimary;
        }

        if (BtnToggleAppTheme != null)
        {
            BtnToggleAppTheme.Background = tm.ButtonInactiveBackground;
            BtnToggleAppTheme.BorderBrush = tm.ButtonInactiveBorder;
            BtnToggleAppTheme.Foreground = tm.ButtonInactiveForeground;
        }

        // Compact Nav selector & popup styling
        if (BtnCompactNav != null)
        {
            BtnCompactNav.Background = tm.ButtonInactiveBackground;
            BtnCompactNav.BorderBrush = tm.ButtonInactiveBorder;
            BtnCompactNav.Foreground = tm.TextPrimary;
        }

        if (CompactNavPanel != null)
        {
            CompactNavPanel.Background = tm.HeaderBackground;
            CompactNavPanel.BorderBrush = tm.HeaderBorder;
        }

        if (CompactNavDivider != null) CompactNavDivider.Background = tm.HeaderBorder;
        if (TxtCompactNavTitle != null) TxtCompactNavTitle.Foreground = tm.TextSecondary;
        if (BtnCloseCompactNav != null)
        {
            BtnCloseCompactNav.Background = tm.ButtonInactiveBackground;
            BtnCloseCompactNav.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseCompactNav.Foreground = tm.TextPrimary;
        }

        GeoNamesSearchModal?.UpdateTheme(isDark);
        CelestialPageView?.UpdateTheme(isDark);
        AboutPageView?.UpdateTheme(isDark);

        // 5. Update Tab Buttons & Compact Nav Buttons
        UpdateTabButtonsTheme(isDark);
        UpdateCompactNavButtonsTheme(isDark);
        UpdateUnitsButtonsTheme(isDark);
    }

    private void UpdateTabButtonsTheme(bool isDark)
    {
        var tm = ThemeManager.Current;

        void StyleTabBtn(Button? btn, bool isSelected)
        {
            if (btn == null) return;
            btn.Background = isSelected ? tm.ButtonActiveBackground : Brushes.Transparent;
            btn.BorderBrush = isSelected ? tm.ButtonActiveBorder : Brushes.Transparent;
            btn.Foreground = isSelected ? tm.ButtonActiveForeground : tm.TextPrimary;
            btn.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
        }

        StyleTabBtn(BtnTabMap, _currentTab == "FullScreenMap");
        StyleTabBtn(BtnTabCelestial, _currentTab == "Celestial");
        StyleTabBtn(BtnTabAimMap, _currentTab == "HorizonMap");
        StyleTabBtn(BtnTabHorizon, _currentTab == "Horizon");
        StyleTabBtn(BtnTabTracks, _currentTab == "Tracks");
        StyleTabBtn(BtnTabOptions, _currentTab == "Options");
        StyleTabBtn(BtnTabAbout, _currentTab == "About");
    }

    private void UpdateCompactNavButtonsTheme(bool isDark)
    {
        var tm = ThemeManager.Current;

        void StyleNavBtn(Button? btn, bool isSelected)
        {
            if (btn == null) return;
            btn.Background = isSelected ? tm.ButtonActiveBackground : tm.ButtonInactiveBackground;
            btn.BorderBrush = isSelected ? tm.ButtonActiveBorder : tm.ButtonInactiveBorder;
            btn.Foreground = isSelected ? tm.ButtonActiveForeground : tm.ButtonInactiveForeground;
            btn.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
        }

        StyleNavBtn(BtnNavPageMap, _currentTab == "FullScreenMap");
        StyleNavBtn(BtnNavPageCelestial, _currentTab == "Celestial");
        StyleNavBtn(BtnNavPageAimMap, _currentTab == "HorizonMap");
        StyleNavBtn(BtnNavPageHorizon, _currentTab == "Horizon");
        StyleNavBtn(BtnNavPageTracks, _currentTab == "Tracks");
        StyleNavBtn(BtnNavPageOptions, _currentTab == "Options");
        StyleNavBtn(BtnNavPageAbout, _currentTab == "About");
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        DemService.ClearMemoryCache();
        ViewModel.ScheduleHorizonGeneration(immediate: true);
    }

    private void BtnUpdates_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.CheckForUpdatesAsync(silent: false);
    }
}