using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PointedWaymarks.Services;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class LayerViewOptionsControl : UserControl
    {
        private bool _isSyncingBaseLayer;
        private MainViewModel? _subscribedVm;

        public event EventHandler? WeatherOptionsRequested;

        public LayerViewOptionsControl()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                UpdateWeatherButtonVisibility();
                SyncBaseLayerComboBox();
            };
            DataContextChanged += LayerViewOptionsControl_DataContextChanged;
            MapTilerService.ApiKeyChanged += (_, _) => Dispatcher.BeginInvoke(UpdateWeatherButtonVisibility);
        }

        private void LayerViewOptionsControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_subscribedVm != null)
            {
                _subscribedVm.LayerOptions.PropertyChanged -= LayerOptions_PropertyChanged;
                _subscribedVm = null;
            }

            if (DataContext is MainViewModel vm)
            {
                _subscribedVm = vm;
                vm.LayerOptions.PropertyChanged += LayerOptions_PropertyChanged;
            }

            SyncBaseLayerComboBox();
        }

        private void LayerOptions_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LayerOptionsViewModel.SelectedBaseLayer))
            {
                Dispatcher.BeginInvoke(SyncBaseLayerComboBox);
            }
        }

        private void SyncBaseLayerComboBox()
        {
            if (CmbBaseLayer == null) return;
            if (DataContext is not MainViewModel vm) return;

            int targetIndex = vm.LayerOptions.SelectedBaseLayer switch
            {
                "topo" => 0,
                "osm" => 1,
                "satellite" => 2,
                "hybrid" => 3,
                "quads" => 4,
                "opentopo" => 5,
                "pmtiles" => 6,
                _ => 0
            };

            if (CmbBaseLayer.SelectedIndex != targetIndex)
            {
                _isSyncingBaseLayer = true;
                try
                {
                    CmbBaseLayer.SelectedIndex = targetIndex;
                }
                finally
                {
                    _isSyncingBaseLayer = false;
                }
            }
        }

        public void UpdateWeatherButtonVisibility()
        {
            if (BtnWeatherOptions != null)
            {
                BtnWeatherOptions.Visibility = MapTilerService.IsConfigured ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void BtnWeatherOptions_Click(object sender, RoutedEventArgs e)
        {
            WeatherOptionsRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CmbBaseLayer_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingBaseLayer || CmbBaseLayer == null || CmbBaseLayer.SelectedIndex < 0) return;

            var vm = DataContext as MainViewModel;
            if (vm == null) return;

            vm.LayerOptions.SelectedBaseLayer = CmbBaseLayer.SelectedIndex switch
            {
                0 => "topo",
                1 => "osm",
                2 => "satellite",
                3 => "hybrid",
                4 => "quads",
                5 => "opentopo",
                6 => "pmtiles",
                _ => "topo"
            };
        }
    }
}
