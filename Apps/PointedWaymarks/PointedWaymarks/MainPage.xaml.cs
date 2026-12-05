#nullable enable
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenSilver;
using PointedWaymarks.Services;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks
{
    public partial class MainPage : UserControl
    {
        private readonly MainViewModel _viewModel;

        public MainPage()
        {
            InitializeComponent();

            _viewModel = new MainViewModel();
            DataContext = _viewModel;

            Loaded += MainPage_Loaded;
            SizeChanged += (_, _) =>
            {
                if (_viewModel.IsToolsMenuOpen)
                {
                    UpdateToolsMenuCardPosition();
                }
            };
            KeyDown += MainPage_KeyDown;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;

            _viewModel.OpenGeoNamesSearchRequested += (_, _) => ShowGeoNamesSearch();
            _viewModel.OpenWeatherOptionsRequested += (_, _) => ShowWeatherOptions();
            _viewModel.OpenErrorLogRequested += (_, _) => ShowErrorLog();

            if (PnlLayerViewOptions != null)
            {
                PnlLayerViewOptions.WeatherOptionsRequested += (_, _) => ShowWeatherOptions();
            }
        }

        private void MainPage_KeyDown(object sender, KeyEventArgs e)
        {
            var isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (isCtrl && e.Key == Key.Z)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                {
                    if (_viewModel.RedoCommand.CanExecute(null))
                    {
                        _viewModel.RedoCommand.Execute(null);
                        e.Handled = true;
                    }
                }
                else
                {
                    if (_viewModel.UndoCommand.CanExecute(null))
                    {
                        _viewModel.UndoCommand.Execute(null);
                        e.Handled = true;
                    }
                }
            }
            else if (isCtrl && e.Key == Key.Y)
            {
                if (_viewModel.RedoCommand.CanExecute(null))
                {
                    _viewModel.RedoCommand.Execute(null);
                    e.Handled = true;
                }
            }
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (ModalOverlay != null)
            {
                ModalOverlay.Visibility = (_viewModel != null && _viewModel.IsPmTilesConfigOpen) ? Visibility.Visible : Visibility.Collapsed;
            }
            if (PmTilesSettingsModal != null)
            {
                PmTilesSettingsModal.Visibility = (_viewModel != null && _viewModel.IsPmTilesSettingsOpen) ? Visibility.Visible : Visibility.Collapsed;
            }

            try
            {
                // Initialize drag and drop for GPX/FIT files
                FileDropHelper.Initialize(async (fileName, bytes) =>
                {
                    using var ms = new MemoryStream(bytes);
                    await _viewModel.LoadFromStreamAsync(ms, fileName);
                });

                // Auto-load sample track on startup for instant interactive editing
                if (_viewModel.OpenDocuments.Count == 0)
                {
                    var hasSavedView = AppSettingsService.LoadMapViewState() != null;
                    await _viewModel.LoadSampleTrackAsync(zoomToTrack: !hasSavedView);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainPage] Loaded error: {ex.Message}");
                AppErrorLogService.LogError("MainPage", $"Loaded initialization error: {ex.Message}", ex);
            }
        }

        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (ColLeft == null || ColRight == null || RowBottom == null || _viewModel == null) return;

            if (e.PropertyName == nameof(MainViewModel.IsLeftPanelOpen))
            {
                bool open = _viewModel.IsLeftPanelOpen;
                ColLeft.MinWidth = open ? 220 : 0;
                ColLeft.Width = new GridLength(open ? 280 : 0);
                if (PnlLeft != null) PnlLeft.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (SplitterLeft != null) SplitterLeft.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                TriggerMapResize();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsRightPanelOpen))
            {
                bool open = _viewModel.IsRightPanelOpen;
                ColRight.MinWidth = open ? 280 : 0;
                ColRight.Width = new GridLength(open ? 360 : 0);
                if (PnlRight != null) PnlRight.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (SplitterRight != null) SplitterRight.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                TriggerMapResize();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsBottomPanelOpen))
            {
                bool open = _viewModel.IsBottomPanelOpen;
                RowBottom.MinHeight = open ? 140 : 0;
                RowBottom.Height = new GridLength(open ? 230 : 0);
                if (PnlBottom != null) PnlBottom.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (SplitterBottom != null) SplitterBottom.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open)
                {
                    PnlElevationProfile?.RenderChart();
                }
                TriggerMapResize();
            }
            else if (e.PropertyName == nameof(MainViewModel.ActiveWaypoint))
            {
                if (RightTabs != null && _viewModel.ActiveWaypoint != null)
                {
                    RightTabs.SelectedIndex = 1;
                }
                UpdateBottomPanelSelection(preferTrack: false);
            }
            else if (e.PropertyName == nameof(MainViewModel.ActiveTrack))
            {
                if (RightTabs != null && _viewModel.ActiveTrack != null)
                {
                    RightTabs.SelectedIndex = 0;
                }
                UpdateBottomPanelSelection(preferTrack: true);
            }
            else if (e.PropertyName == nameof(MainViewModel.IsTrackEditingMode))
            {
                if (_viewModel != null && _viewModel.IsTrackEditingMode)
                {
                    if (RightTabs != null) RightTabs.SelectedIndex = 0;
                    UpdateBottomPanelSelection(preferTrack: true);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.IsPmTilesConfigOpen))
            {
                if (ModalOverlay != null)
                {
                    ModalOverlay.Visibility = (_viewModel != null && _viewModel.IsPmTilesConfigOpen) ? Visibility.Visible : Visibility.Collapsed;
                    if (_viewModel != null && _viewModel.IsPmTilesConfigOpen)
                    {
                        StorageConfigDialog?.RefreshView();
                    }
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.IsToolsMenuOpen) && _viewModel.IsToolsMenuOpen)
            {
                UpdateToolsMenuCardPosition();
                Dispatcher.BeginInvoke(UpdateToolsMenuCardPosition);
            }
            else if (e.PropertyName == nameof(MainViewModel.IsPmTilesSettingsOpen))
            {
                if (PmTilesSettingsModal != null)
                {
                    PmTilesSettingsModal.Visibility = (_viewModel != null && _viewModel.IsPmTilesSettingsOpen) ? Visibility.Visible : Visibility.Collapsed;
                    if (_viewModel != null && _viewModel.IsPmTilesSettingsOpen)
                    {
                        PmTilesSettingsDialog?.ShowWithLoading(forceRescan: true);
                    }
                }
            }
        }

        private void TriggerMapResize()
        {
            try
            {
                Interop.ExecuteJavaScriptVoid("if (window.PointedWaymarksMap && window.PointedWaymarksMap.resize) window.PointedWaymarksMap.resize();");
            }
            catch { }
        }

        private void UpdateBottomPanelSelection(bool preferTrack = false)
        {
            if (PnlWaypointMetadata == null || PnlElevationProfile == null || _viewModel == null) return;

            if (preferTrack || _viewModel.ActiveWaypoint == null)
            {
                PnlWaypointMetadata.Visibility = Visibility.Collapsed;
                PnlElevationProfile.Visibility = Visibility.Visible;
                PnlElevationProfile.RenderChart();
            }
            else
            {
                PnlWaypointMetadata.Visibility = Visibility.Visible;
                PnlElevationProfile.Visibility = Visibility.Collapsed;
            }
        }

        private void RightTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PnlWaypointMetadata == null || PnlElevationProfile == null || _viewModel == null) return;

            if (_viewModel.IsTrackEditingMode)
            {
                if (RightTabs != null && RightTabs.SelectedIndex != 0)
                {
                    RightTabs.SelectedIndex = 0;
                }
                UpdateBottomPanelSelection(preferTrack: true);
                return;
            }

            if (sender is TabControl tab)
            {
                if (tab.SelectedIndex == 1) // Waypoints Tab
                {
                    UpdateBottomPanelSelection(preferTrack: false);
                }
                else // Tracks Tab
                {
                    UpdateBottomPanelSelection(preferTrack: true);
                }
            }
        }

        #region Settings / Storage Modal

        private void StorageConfigDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.IsPmTilesConfigOpen = false;
                _viewModel.RefreshSearchButtonVisibility();
            }
            if (ModalOverlay != null) ModalOverlay.Visibility = Visibility.Collapsed;
            PnlLayerViewOptions?.UpdateWeatherButtonVisibility();
        }

        private void StorageConfigDialog_ApplyAndUseRequested(object? sender, EventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.IsPmTilesConfigOpen = false;
                _viewModel.RefreshSearchButtonVisibility();
                _viewModel.RequestMapRefresh();
            }
            if (ModalOverlay != null) ModalOverlay.Visibility = Visibility.Collapsed;
            PnlLayerViewOptions?.UpdateWeatherButtonVisibility();
        }

        private void StorageConfigDialog_ViewErrorLogRequested(object? sender, EventArgs e)
        {
            ShowErrorLog();
        }

        private void StorageConfigDialog_CheckUpdatesRequested(object? sender, EventArgs e)
        {
            _ = _viewModel.CheckForUpdatesAsync(silent: false);
        }

        private void ModalOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ModalOverlay)
            {
                if (_viewModel != null)
                {
                    _viewModel.IsPmTilesConfigOpen = false;
                    _viewModel.RefreshSearchButtonVisibility();
                }
                if (ModalOverlay != null) ModalOverlay.Visibility = Visibility.Collapsed;
                PnlLayerViewOptions?.UpdateWeatherButtonVisibility();
            }
        }

        private void PmTilesSettingsDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.IsPmTilesSettingsOpen = false;
            }
            if (PmTilesSettingsModal != null) PmTilesSettingsModal.Visibility = Visibility.Collapsed;
        }

        private void PmTilesSettingsDialog_ApplyAndUseRequested(object? sender, EventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.IsPmTilesSettingsOpen = false;
                _viewModel.RequestMapRefresh();
            }
            if (PmTilesSettingsModal != null) PmTilesSettingsModal.Visibility = Visibility.Collapsed;
        }

        private void PmTilesSettingsModal_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == PmTilesSettingsModal)
            {
                if (_viewModel != null)
                {
                    _viewModel.IsPmTilesSettingsOpen = false;
                }
                if (PmTilesSettingsModal != null) PmTilesSettingsModal.Visibility = Visibility.Collapsed;
            }
        }

        #endregion

        #region GeoNames Search Modal

        public void ShowGeoNamesSearch()
        {
            if (GeoNamesSearchModal != null) GeoNamesSearchModal.Visibility = Visibility.Visible;
            GeoNamesSearchDialog?.FocusSearchInput();
        }

        private void GeoNamesSearchDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (GeoNamesSearchModal != null) GeoNamesSearchModal.Visibility = Visibility.Collapsed;
        }

        private void GeoNamesSearchDialog_LocationSelected(object? sender, GeoNamesResult result)
        {
            if (GeoNamesSearchModal != null) GeoNamesSearchModal.Visibility = Visibility.Collapsed;
            _viewModel.CenterOnLocation(result.Latitude, result.Longitude);
            _viewModel.StatusMessage = $"Centered on {result.TitleDisplay} ({result.Latitude:F4}, {result.Longitude:F4})";
        }

        private void GeoNamesSearchModal_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == GeoNamesSearchModal)
            {
                if (GeoNamesSearchModal != null) GeoNamesSearchModal.Visibility = Visibility.Collapsed;
            }
        }

        #endregion

        #region Weather Options Modal

        public void ShowWeatherOptions()
        {
            if (WeatherOptionsModal != null) WeatherOptionsModal.Visibility = Visibility.Visible;
            WeatherOptionsDialog?.LoadState();
        }

        private void WeatherOptionsDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (WeatherOptionsModal != null) WeatherOptionsModal.Visibility = Visibility.Collapsed;
        }

        private void WeatherOptionsDialog_WeatherOverlayToggled(object? sender, (string Type, bool IsVisible) e)
        {
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setWeatherOverlayVisible) {
                        window.PointedWaymarksMap.setWeatherOverlayVisible($0, $1);
                    }
                ", e.Type, e.IsVisible);
            }
            catch { }
        }

        private void WeatherOptionsDialog_AllWeatherOverlaysTurnedOff(object? sender, EventArgs e)
        {
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.turnOffAllWeatherOverlays) {
                        window.PointedWaymarksMap.turnOffAllWeatherOverlays();
                    }
                ");
            }
            catch { }
        }

        private void WeatherOptionsModal_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == WeatherOptionsModal)
            {
                if (WeatherOptionsModal != null) WeatherOptionsModal.Visibility = Visibility.Collapsed;
            }
        }

        #endregion

        #region Error Log Modal

        public void ShowErrorLog()
        {
            if (ErrorLogModal != null) ErrorLogModal.Visibility = Visibility.Visible;
            ErrorLogDialog?.RefreshLog();
        }

        private void ErrorLogDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (ErrorLogModal != null) ErrorLogModal.Visibility = Visibility.Collapsed;
            StorageConfigDialog?.UpdateErrorStatus();
        }

        private void ErrorLogDialog_ErrorsUpdated(object? sender, EventArgs e)
        {
            StorageConfigDialog?.UpdateErrorStatus();
        }

        private void ErrorLogModal_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ErrorLogModal)
            {
                if (ErrorLogModal != null) ErrorLogModal.Visibility = Visibility.Collapsed;
                StorageConfigDialog?.UpdateErrorStatus();
            }
        }

        private void BtnTools_Click(object sender, RoutedEventArgs e)
        {
            UpdateToolsMenuCardPosition();
            Dispatcher.BeginInvoke(UpdateToolsMenuCardPosition);
        }

        private void UpdateToolsMenuCardPosition()
        {
            if (ToolsMenuCard == null) return;

            double left = 14;
            double top = 42;

            try
            {
                if (BtnTools != null && OuterRootGrid != null)
                {
                    var transform = BtnTools.TransformToVisual(OuterRootGrid);
                    Point btnPos = transform.TransformPoint(new Point(0, 0));
                    double btnWidth = BtnTools.ActualWidth > 0 ? BtnTools.ActualWidth : 65;
                    double btnHeight = BtnTools.ActualHeight > 0 ? BtnTools.ActualHeight : 28;

                    top = btnPos.Y + btnHeight + 4;
                    left = btnPos.X;

                    double menuWidth = ToolsMenuCard.ActualWidth > 0 ? ToolsMenuCard.ActualWidth : 340;
                    double windowWidth = OuterRootGrid.ActualWidth > 0 ? OuterRootGrid.ActualWidth : this.ActualWidth;

                    if (windowWidth > 0 && left + menuWidth > windowWidth - 14)
                    {
                        double rightAlignedLeft = btnPos.X + btnWidth - menuWidth;
                        left = Math.Max(14, Math.Min(rightAlignedLeft, windowWidth - menuWidth - 14));
                    }
                    else
                    {
                        left = Math.Max(14, left);
                    }
                }
                else if (TopBarBorder != null && TopBarBorder.ActualHeight > 0)
                {
                    top = TopBarBorder.ActualHeight + 4;
                }
            }
            catch
            {
                if (TopBarBorder != null && TopBarBorder.ActualHeight > 0)
                {
                    top = TopBarBorder.ActualHeight + 4;
                }
            }

            ToolsMenuCard.Margin = new Thickness(Math.Max(0, left), Math.Max(0, top), 0, 0);
        }

        private void ToolsMenu_Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _viewModel.IsToolsMenuOpen = false;
        }

        #endregion
    }
}
