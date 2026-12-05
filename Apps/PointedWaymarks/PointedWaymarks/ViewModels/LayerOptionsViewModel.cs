#nullable enable
using System;
using System.ComponentModel;
using System.Linq;
using PointedWaymarks.Services;

namespace PointedWaymarks.ViewModels
{
    public class LayerOptionsViewModel : INotifyPropertyChanged
    {
        private string _selectedBaseLayer = "topo";
        private bool _isPadUsEnabled;
        private bool _isHillshadeEnabled;
        private bool _isContoursEnabled;
        private bool _isWeatherEnabled;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? LayerSettingsChanged;

        public LayerOptionsViewModel()
        {
            _selectedBaseLayer = AppSettingsService.LoadBaseLayer();
            RefreshAvailableFiles();
            OfflineDataService.ConfigChanged += (_, _) =>
            {
                RefreshAvailableFiles();
                LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        public string SelectedBaseLayer
        {
            get => _selectedBaseLayer;
            set
            {
                var normalized = AppSettingsService.NormalizeBaseLayer(value);
                if (_selectedBaseLayer != normalized)
                {
                    _selectedBaseLayer = normalized;
                    AppSettingsService.SaveBaseLayer(normalized);
                    OnPropertyChanged(nameof(SelectedBaseLayer));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool IsPadUsEnabled
        {
            get => _isPadUsEnabled;
            set
            {
                if (_isPadUsEnabled != value)
                {
                    _isPadUsEnabled = value;
                    OnPropertyChanged(nameof(IsPadUsEnabled));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool Is3dTerrainEnabled
        {
            get => true; // Always considered true per requirement
            set { }
        }

        public bool IsHillshadeEnabled
        {
            get => _isHillshadeEnabled;
            set
            {
                if (_isHillshadeEnabled != value)
                {
                    _isHillshadeEnabled = value;
                    OnPropertyChanged(nameof(IsHillshadeEnabled));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool IsContoursEnabled
        {
            get => _isContoursEnabled;
            set
            {
                if (_isContoursEnabled != value)
                {
                    _isContoursEnabled = value;
                    OnPropertyChanged(nameof(IsContoursEnabled));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool IsWeatherEnabled
        {
            get => _isWeatherEnabled;
            set
            {
                if (_isWeatherEnabled != value)
                {
                    _isWeatherEnabled = value;
                    OnPropertyChanged(nameof(IsWeatherEnabled));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public string StorageSummaryText
        {
            get
            {
                if (!OfflineDataService.IsPmTilesSupported) return "Offline PMTiles: Unsupported in Web browser";
                var pmtiles = OfflineDataService.GetAvailablePmTileFiles();
                var activeCount = OfflineDataService.GetConfiguredLayers().Count(l => l.IsEnabled);
                return $"{activeCount} enabled / {pmtiles.Count} offline PMTiles available";
            }
        }

        public void RefreshAvailableFiles()
        {
            OnPropertyChanged(nameof(StorageSummaryText));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
