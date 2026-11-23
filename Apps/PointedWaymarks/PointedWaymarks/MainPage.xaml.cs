#nullable enable
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
            KeyDown += MainPage_KeyDown;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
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
            try
            {
                var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] MainPage_Loaded started\n");
            }
            catch { }

            if (ModalOverlay != null)
            {
                ModalOverlay.Visibility = (_viewModel != null && _viewModel.IsPmTilesConfigOpen) ? Visibility.Visible : Visibility.Collapsed;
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
                    try
                    {
                        var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                        System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] Loading sample track...\n");
                    }
                    catch { }

                    await _viewModel.LoadSampleTrackAsync();

                    try
                    {
                        var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                        System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] Sample track loaded. OpenDocuments count={_viewModel.OpenDocuments.Count}\n");
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainPage] Loaded error: {ex.Message}");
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
                }
            }
        }

        private void TriggerMapResize()
        {
            try
            {
                OpenSilver.Interop.ExecuteJavaScriptVoid("if (window.PointedWaymarksMap && window.PointedWaymarksMap.resize) window.PointedWaymarksMap.resize();");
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
                // While a track is being edited, it is always the selected item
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

        private void StorageConfigDialog_CloseRequested(object? sender, EventArgs e)
        {
            if (_viewModel != null) _viewModel.IsPmTilesConfigOpen = false;
            if (ModalOverlay != null) ModalOverlay.Visibility = Visibility.Collapsed;
        }

        private void ModalOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ModalOverlay)
            {
                if (_viewModel != null) _viewModel.IsPmTilesConfigOpen = false;
                if (ModalOverlay != null) ModalOverlay.Visibility = Visibility.Collapsed;
            }
        }
    }
}
