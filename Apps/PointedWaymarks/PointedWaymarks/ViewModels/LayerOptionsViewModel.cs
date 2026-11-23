#nullable enable
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using PointedWaymarks.Services;

namespace PointedWaymarks.ViewModels
{
    public class LayerOptionsViewModel : INotifyPropertyChanged
    {
        private string _selectedBaseLayer = "topo";
        private string _selectedStyle = OfflineDataService.DefaultStyleFileName;
        private bool _isPadUsEnabled;
        private bool _is3dTerrainEnabled;
        private bool _isHillshadeEnabled;
        private bool _isContoursEnabled;
        private bool _isWeatherEnabled;
        private string? _selectedPmTilesFile;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? LayerSettingsChanged;

        public ObservableCollection<string> AvailableStyles { get; } = new();
        public ObservableCollection<string> AvailablePmTilesFiles { get; } = new();

        public LayerOptionsViewModel()
        {
            RefreshAvailableFiles();
            OfflineDataService.ConfigChanged += (_, _) => RefreshAvailableFiles();
        }

        public string SelectedBaseLayer
        {
            get => _selectedBaseLayer;
            set
            {
                if (_selectedBaseLayer != value)
                {
                    _selectedBaseLayer = value;
                    OnPropertyChanged(nameof(SelectedBaseLayer));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public string SelectedStyle
        {
            get => _selectedStyle;
            set
            {
                if (_selectedStyle != value)
                {
                    _selectedStyle = value;
                    OfflineDataService.SelectedStyleFile = value;
                    OnPropertyChanged(nameof(SelectedStyle));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public string? SelectedPmTilesFile
        {
            get => _selectedPmTilesFile;
            set
            {
                if (_selectedPmTilesFile != value)
                {
                    _selectedPmTilesFile = value;
                    OnPropertyChanged(nameof(SelectedPmTilesFile));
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
            get => _is3dTerrainEnabled;
            set
            {
                if (_is3dTerrainEnabled != value)
                {
                    _is3dTerrainEnabled = value;
                    OnPropertyChanged(nameof(Is3dTerrainEnabled));
                    LayerSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
            }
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
                return $"{pmtiles.Count} offline PMTiles available";
            }
        }

        public void RefreshAvailableFiles()
        {
            AvailableStyles.Clear();
            var styles = OfflineDataService.GetAvailableStyleFiles();
            foreach (var s in styles) AvailableStyles.Add(s);

            if (!AvailableStyles.Contains(OfflineDataService.DefaultStyleFileName))
            {
                AvailableStyles.Insert(0, OfflineDataService.DefaultStyleFileName);
            }

            AvailablePmTilesFiles.Clear();
            var pmtiles = OfflineDataService.GetAvailablePmTileFiles();
            foreach (var f in pmtiles) AvailablePmTilesFiles.Add(f.FileName);

            if (AvailablePmTilesFiles.Count > 0 && string.IsNullOrEmpty(_selectedPmTilesFile))
            {
                _selectedPmTilesFile = AvailablePmTilesFiles[0];
                OnPropertyChanged(nameof(SelectedPmTilesFile));
            }

            OnPropertyChanged(nameof(StorageSummaryText));
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
