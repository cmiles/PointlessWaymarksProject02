#nullable enable
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenSilver;
using PointedWaymarks.Models;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class TrackDetailsControl : UserControl
    {
        private MainViewModel? _vm;
        private bool _isSyncingSelection;

        public TrackDetailsControl()
        {
            InitializeComponent();
            DataContextChanged += TrackDetailsControl_DataContextChanged;
            Loaded += TrackDetailsControl_Loaded;
            Unloaded += TrackDetailsControl_Unloaded;
        }

        private void TrackDetailsControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_vm == null && DataContext is MainViewModel vm)
            {
                HookViewModel(vm);
            }
            UpdateTrackDropdownToolTip();
        }

        private void TrackDetailsControl_Unloaded(object sender, RoutedEventArgs e)
        {
            UnhookViewModel();
        }

        private void TrackDetailsControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UnhookViewModel();
            if (DataContext is MainViewModel vm)
            {
                HookViewModel(vm);
            }
        }

        private void HookViewModel(MainViewModel vm)
        {
            _vm = vm;
            _vm.PropertyChanged += Vm_PropertyChanged;
            _vm.TrackPointsSelectionFromMap += Vm_TrackPointsSelectionFromMap;
            UpdateTrackDropdownToolTip();
        }

        private void UnhookViewModel()
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= Vm_PropertyChanged;
                _vm.TrackPointsSelectionFromMap -= Vm_TrackPointsSelectionFromMap;
                _vm = null;
            }
        }

        private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_vm == null) return;

            if (e.PropertyName == nameof(MainViewModel.SelectedProfilePoint))
            {
                if (_isSyncingSelection) return;
                if (!_vm.IsTrackEditingMode && _vm.SelectedProfilePoint != null)
                {
                    _isSyncingSelection = true;
                    try
                    {
                        if (LstPoints.SelectedItem != _vm.SelectedProfilePoint)
                        {
                            LstPoints.SelectedItem = _vm.SelectedProfilePoint;
                            LstPoints.ScrollIntoView(_vm.SelectedProfilePoint);
                        }
                    }
                    finally
                    {
                        _isSyncingSelection = false;
                    }
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.ActiveDocument))
            {
                UpdateTrackDropdownToolTip();
            }
            else if (e.PropertyName == nameof(MainViewModel.ActiveTrack) || e.PropertyName == nameof(MainViewModel.IsTrackEditingMode))
            {
                _isSyncingSelection = true;
                try
                {
                    LstPoints.SelectedItems.Clear();
                }
                finally
                {
                    _isSyncingSelection = false;
                }

                if (e.PropertyName == nameof(MainViewModel.ActiveTrack))
                {
                    UpdateTrackDropdownToolTip();
                }
            }
        }

        private void UpdateTrackDropdownToolTip()
        {
            if (CmbTracks == null) return;

            var doc = _vm?.ActiveDocument;
            var track = _vm?.ActiveTrack;

            string? tip = null;
            if (doc != null)
            {
                string fileName = !string.IsNullOrWhiteSpace(doc.FilePath) ? doc.FilePath! : doc.Name;
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    if (track != null && !string.IsNullOrWhiteSpace(track.Name) &&
                        !string.Equals(track.Name, Path.GetFileNameWithoutExtension(fileName), StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(track.Name, fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        tip = $"{fileName}\nTrack: {track.Name}";
                    }
                    else
                    {
                        tip = fileName;
                    }
                }
            }
            else if (track != null && !string.IsNullOrWhiteSpace(track.Name))
            {
                tip = track.Name;
            }

            ToolTipService.SetToolTip(CmbTracks, tip);

            try
            {
                object? dom = Interop.GetDiv(CmbTracks);
                if (dom != null)
                {
                    Interop.ExecuteJavaScriptVoid(@"
                        (function(el, title) {
                            if (!el) return;
                            if (title) el.title = title;
                            else el.removeAttribute('title');
                        })($0, $1);
                    ", dom, tip ?? string.Empty);
                }
            }
            catch { }
        }

        private void Vm_TrackPointsSelectionFromMap(object? sender, int[] indices)
        {
            if (DataContext is not MainViewModel vm || vm.ActiveTrack == null) return;

            _isSyncingSelection = true;
            try
            {
                LstPoints.SelectedItems.Clear();
                TrackPointModel? first = null;
                if (indices != null)
                {
                    foreach (var idx in indices)
                    {
                        if (idx >= 0 && idx < vm.ActiveTrack.Points.Count)
                        {
                            var pt = vm.ActiveTrack.Points[idx];
                            LstPoints.SelectedItems.Add(pt);
                            first ??= pt;
                        }
                    }
                }
                if (first != null)
                {
                    LstPoints.ScrollIntoView(first);
                }
            }
            finally
            {
                _isSyncingSelection = false;
            }
        }

        private void LstPoints_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingSelection) return;
            if (DataContext is not MainViewModel vm || vm.ActiveTrack == null) return;

            var selectedPoints = LstPoints.SelectedItems.Cast<TrackPointModel>().ToList();

            if (vm.IsTrackEditingMode)
            {
                vm.SetSelectedTrackPointsFromList(selectedPoints, notifyMap: true);
            }
            else
            {
                vm.SetSelectedTrackPointsFromList(selectedPoints, notifyMap: true);

                if (LstPoints.SelectedItem is TrackPointModel pt)
                {
                    vm.SelectProfilePoint(pt, zoomIfNeeded: false);
                }
                else if (selectedPoints.Count == 0)
                {
                    vm.SelectedProfilePoint = null;
                    vm.TriggerClearHoverScrub();
                }
            }
        }

        private void LstPoints_KeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;

            if (e.Key == Key.Delete && vm.IsTrackEditingMode)
            {
                if (vm.DeleteSelectedPointsCommand.CanExecute(null))
                {
                    vm.DeleteSelectedPointsCommand.Execute(null);
                    e.Handled = true;
                }
            }
        }

        private void LstPoints_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            if (LstPoints.SelectedItem is TrackPointModel pt)
            {
                vm.CenterMapOnPoint(pt.Latitude, pt.Longitude);
                if (!vm.IsTrackEditingMode)
                {
                    vm.SelectProfilePoint(pt, zoomIfNeeded: false);
                }
            }
        }

        private void TrackPointGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount >= 2 && DataContext is MainViewModel vm && sender is FrameworkElement fe && fe.DataContext is TrackPointModel pt)
            {
                vm.CenterMapOnPoint(pt.Latitude, pt.Longitude);
                if (!vm.IsTrackEditingMode)
                {
                    vm.SelectProfilePoint(pt, zoomIfNeeded: false);
                }
                e.Handled = true;
            }
        }

        private void TrackPointGrid_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            if (sender is not FrameworkElement fe || fe.DataContext is not TrackPointModel pt) return;

            e.Handled = true;

            // If the right-clicked item is not already selected, select it as the active point
            if (!vm.SelectedTrackPoints.Contains(pt))
            {
                _isSyncingSelection = true;
                try
                {
                    LstPoints.SelectedItems.Clear();
                    LstPoints.SelectedItems.Add(pt);
                }
                finally
                {
                    _isSyncingSelection = false;
                }
                vm.SetSelectedTrackPointsFromList(new[] { pt }, notifyMap: true);
                if (!vm.IsTrackEditingMode)
                {
                    vm.SelectProfilePoint(pt, zoomIfNeeded: false);
                }
            }

            var cm = new ContextMenu();

            var centerItem = new MenuItem { Header = "🎯 Center on Waypoint" };
            centerItem.Click += (s, args) =>
            {
                vm.CenterMapOnPoint(pt.Latitude, pt.Longitude);
            };
            cm.Items.Add(centerItem);

            if (vm.IsTrackEditingMode)
            {
                var splitItem = new MenuItem { Header = "✂ Split Track Here" };
                bool canSplit = pt.Index > 0 && pt.Index < (vm.ActiveTrack?.Points.Count ?? 0) - 1;
                splitItem.IsEnabled = canSplit;
                splitItem.Click += (s, args) =>
                {
                    vm.SplitActiveTrackAtPoint(pt);
                };
                cm.Items.Add(splitItem);

                var deleteItem = new MenuItem { Header = "🗑 Delete Selected Point(s)" };
                deleteItem.IsEnabled = vm.SelectedTrackPoints.Count > 0;
                deleteItem.Click += (s, args) =>
                {
                    if (vm.DeleteSelectedPointsCommand.CanExecute(null))
                    {
                        vm.DeleteSelectedPointsCommand.Execute(null);
                    }
                };
                cm.Items.Add(deleteItem);
            }

            cm.Closed += (s, args) =>
            {
                ContextMenuService.SetContextMenu(fe, null);
            };

            ContextMenuService.SetContextMenu(fe, cm);
            cm.IsOpen = true;
        }
    }
}
