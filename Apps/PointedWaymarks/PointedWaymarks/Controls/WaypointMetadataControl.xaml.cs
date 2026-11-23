#nullable enable
using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PointedWaymarks.Models;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class WaypointMetadataControl : UserControl
    {
        private WaypointModel? _currentWpt;
        private WaypointModel? _loadedSnapshot;
        private bool _isSyncing;

        public WaypointMetadataControl()
        {
            InitializeComponent();
            DataContextChanged += WaypointMetadataControl_DataContextChanged;
        }

        private void WaypointMetadataControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is MainViewModel oldVm)
            {
                oldVm.PropertyChanged -= Vm_PropertyChanged;
            }
            if (DataContext is MainViewModel newVm)
            {
                newVm.PropertyChanged += Vm_PropertyChanged;
                AttachWaypoint(newVm.ActiveWaypoint);
            }
            else
            {
                AttachWaypoint(null);
            }
        }

        private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveWaypoint))
            {
                if (DataContext is MainViewModel vm)
                {
                    AttachWaypoint(vm.ActiveWaypoint);
                }
            }
        }

        private void AttachWaypoint(WaypointModel? wpt)
        {
            if (_currentWpt != null)
            {
                _currentWpt.PropertyChanged -= Wpt_PropertyChanged;
            }
            _currentWpt = wpt;
            if (_currentWpt != null)
            {
                _currentWpt.PropertyChanged += Wpt_PropertyChanged;
                _loadedSnapshot = _currentWpt.Clone();
            }
            else
            {
                _loadedSnapshot = null;
            }
            SyncFieldsFromWaypoint();
        }

        private void Wpt_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_isSyncing)
            {
                _loadedSnapshot = _currentWpt?.Clone();
                SyncFieldsFromWaypoint();
            }
        }

        private void SyncFieldsFromWaypoint()
        {
            if (_currentWpt == null)
            {
                TxtName.Text = "";
                TxtLat.Text = "";
                TxtLon.Text = "";
                TxtEle.Text = "";
                TxtDesc.Text = "";
                TxtComment.Text = "";
                TxtType.Text = "";
                return;
            }

            _isSyncing = true;
            try
            {
                TxtName.Text = _currentWpt.Name ?? "";
                TxtLat.Text = _currentWpt.Latitude.ToString("F7", CultureInfo.InvariantCulture);
                TxtLon.Text = _currentWpt.Longitude.ToString("F7", CultureInfo.InvariantCulture);
                TxtEle.Text = _currentWpt.ElevationInMeters?.ToString("F1", CultureInfo.InvariantCulture) ?? "";
                TxtDesc.Text = _currentWpt.Description ?? "";
                TxtComment.Text = _currentWpt.Comment ?? "";
                TxtType.Text = _currentWpt.Type ?? "";

                for (int i = 0; i < CmbSymbol.Items.Count; i++)
                {
                    if (CmbSymbol.Items[i] is ComboBoxItem item &&
                        string.Equals(item.Content?.ToString(), _currentWpt.Symbol, StringComparison.OrdinalIgnoreCase))
                    {
                        CmbSymbol.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            ApplyWaypointEdits();
        }

        public void ApplyWaypointEdits()
        {
            if (DataContext is MainViewModel vm && _currentWpt != null && vm.ActiveDocument is TrackDocument doc)
            {
                var oldState = _loadedSnapshot ?? _currentWpt.Clone();
                var newState = _currentWpt.Clone();

                newState.Name = TxtName.Text.Trim();
                if (double.TryParse(TxtLat.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat))
                {
                    newState.Latitude = lat;
                }
                if (double.TryParse(TxtLon.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                {
                    newState.Longitude = lon;
                }
                if (double.TryParse(TxtEle.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ele))
                {
                    newState.ElevationInMeters = ele;
                }
                else
                {
                    newState.ElevationInMeters = null;
                }
                newState.Description = TxtDesc.Text.Trim();
                newState.Comment = TxtComment.Text.Trim();
                newState.Type = TxtType.Text.Trim();
                if (CmbSymbol.SelectedItem is ComboBoxItem symItem)
                {
                    newState.Symbol = symItem.Content?.ToString() ?? "Flag";
                }

                // Only create command if something actually changed
                if (oldState.Name != newState.Name ||
                    Math.Abs(oldState.Latitude - newState.Latitude) > 1e-9 ||
                    Math.Abs(oldState.Longitude - newState.Longitude) > 1e-9 ||
                    oldState.ElevationInMeters != newState.ElevationInMeters ||
                    oldState.Description != newState.Description ||
                    oldState.Comment != newState.Comment ||
                    oldState.Type != newState.Type ||
                    oldState.Symbol != newState.Symbol)
                {
                    var wptRef = _currentWpt;
                    var cmd = new EditWaypointMetadataCommand(wptRef, oldState, newState, () =>
                    {
                        doc.MarkDirty();
                        vm.UpdateProjectedWaypoints();
                        vm.RequestMapRefresh();
                        if (vm.ActiveWaypoint == wptRef)
                        {
                            SyncFieldsFromWaypoint();
                        }
                    });

                    vm.UndoRedo.ExecuteCommand(cmd);
                    _loadedSnapshot = newState.Clone();
                    vm.StatusMessage = $"Updated metadata for '{wptRef.Name}'.";
                }
            }
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            SyncFieldsFromWaypoint();
        }

        private void Field_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyWaypointEdits();
            }
        }

        private void BtnCenterMap_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm && _currentWpt != null)
            {
                vm.CenterMapOnPoint(_currentWpt.Latitude, _currentWpt.Longitude);
                vm.TriggerHoverScrub(_currentWpt.Latitude, _currentWpt.Longitude);
            }
        }
    }
}
