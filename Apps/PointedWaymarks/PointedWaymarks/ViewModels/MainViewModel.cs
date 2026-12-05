#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using PointedWaymarks.Models;
using PointedWaymarks.Services;

namespace PointedWaymarks.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private static readonly string[] DocumentPalette =
        [
            "#0284C7", // Sky Blue
            "#10B981", // Emerald
            "#F97316", // Orange
            "#8B5CF6", // Purple
            "#EF4444", // Red
            "#F59E0B", // Amber
            "#06B6D4", // Cyan
            "#EC4899"  // Pink
        ];

        private TrackDocument? _activeDocument;
        private TrackModel? _activeTrack;
        private WaypointModel? _activeWaypoint;
        private TrackPointModel? _selectedProfilePoint;

        private bool _isTrackEditingMode;
        private bool _isBoxSelectMode;
        private bool _isAddWaypointMode;

        private bool _isLeftPanelOpen = true;
        private bool _isRightPanelOpen = true;
        private bool _isBottomPanelOpen = true;
        private bool _isPmTilesConfigOpen;
        private bool _isPmTilesSettingsOpen;
        private bool _isToolsMenuOpen;
        private double _simplifyToleranceFeet = 15.0;
        private string _simplifyToleranceFeetText = "15";
        private double _simplifyPaceMph = 2.5;
        private string _simplifyPaceMphText = "2.5";

        private double _bufferDistanceMeters = ElevationBufferService.DefaultBufferMeters;
        private string _statusMessage = "Ready. Open a GPX or FIT file to begin.";
        private string _pointerLatLonText = "--, --";

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? MapRefreshRequested;
        public event EventHandler<(double MinLon, double MinLat, double MaxLon, double MaxLat)>? ZoomToRequested;
        public event EventHandler<(double Lat, double Lon)>? CenterOnPointRequested;
        public event EventHandler<(bool Enabled, string FileId, string TrackId, string PointsJson)>? TrackEditingStateChanged;
        public event EventHandler<int[]>? SelectedTrackPointsChanged;
        public event EventHandler<int[]>? TrackPointsSelectionFromMap;
        public event EventHandler<(double Lat, double Lon)>? HoverScrubRequested;
        public event EventHandler? ClearHoverScrubRequested;
        public event EventHandler<(TrackPointModel Point, bool ZoomIfNeeded)>? ProfilePointSelected;
        public event EventHandler? OpenGeoNamesSearchRequested;
        public event EventHandler? OpenWeatherOptionsRequested;
        public event EventHandler? OpenErrorLogRequested;

        public ObservableCollection<TrackDocument> OpenDocuments { get; } = new();
        public ObservableCollection<TrackPointModel> SelectedTrackPoints { get; } = new();
        public ObservableCollection<WaypointElevationMarker> ProjectedWaypointMarkers { get; } = new();

        public UndoRedoManager UndoRedo { get; } = new();
        public LayerOptionsViewModel LayerOptions { get; } = new();

        public RelayCommand OpenFileCommand { get; }
        public RelayCommand LoadSampleCommand { get; }
        public RelayCommand SaveActiveCommand { get; }
        public RelayCommand SaveAsGpxCommand { get; }
        public RelayCommand CloseActiveCommand { get; }
        public RelayCommand CloseAllCommand { get; }
        public RelayCommand UndoCommand { get; }
        public RelayCommand RedoCommand { get; }
        public RelayCommand ToggleTrackEditModeCommand { get; }
        public RelayCommand ToggleBoxSelectModeCommand { get; }
        public RelayCommand ToggleAddWaypointModeCommand { get; }
        public RelayCommand DeleteSelectedPointsCommand { get; }
        public RelayCommand SplitTrackCommand { get; }
        public RelayCommand ReverseTrackCommand { get; }
        public RelayCommand SimplifyTrackCommand { get; }
        public RelayCommand ToggleToolsMenuCommand { get; }
        public RelayCommand CloseToolsMenuCommand { get; }
        public RelayCommand SimplifyWithToleranceCommand { get; }
        public RelayCommand AddEndToBeginningCommand { get; }
        public RelayCommand SimplifyPaceCommand { get; }
        public RelayCommand ReplaceElevationsCommand { get; }
        public RelayCommand ClearPointsWithoutLocationCommand { get; }
        public RelayCommand AddWaypointCommand { get; }
        public RelayCommand DeleteActiveWaypointCommand { get; }
        public RelayCommand ZoomToActiveTrackCommand { get; }
        public RelayCommand ZoomToAllCommand { get; }
        public RelayCommand ToggleThemeCommand { get; }
        public RelayCommand ToggleLeftPanelCommand { get; }
        public RelayCommand ToggleRightPanelCommand { get; }
        public RelayCommand ToggleBottomPanelCommand { get; }
        public RelayCommand TogglePmTilesConfigCommand { get; }
        public RelayCommand TogglePmTilesSettingsCommand { get; }
        public RelayCommand OpenGeoNamesSearchCommand { get; }
        public RelayCommand OpenWeatherOptionsCommand { get; }
        public RelayCommand OpenErrorLogCommand { get; }
        public RelayCommand CloseUpdateWindowCommand { get; }
        public RelayCommand StartUpdateCommand { get; }
        public RelayCommand CheckForUpdatesManualCommand { get; }

        public MainViewModel()
        {
            OpenFileCommand = new RelayCommand(async () => await OpenFileAsync());
            LoadSampleCommand = new RelayCommand(async () => await LoadSampleTrackAsync());
            SaveActiveCommand = new RelayCommand(async () => await SaveActiveFileAsync(), () => ActiveDocument != null);
            SaveAsGpxCommand = new RelayCommand(async () => await SaveAsGpxAsync(), () => ActiveDocument != null);
            CloseActiveCommand = new RelayCommand(() => { if (ActiveDocument != null) CloseDocument(ActiveDocument); }, () => ActiveDocument != null);
            CloseAllCommand = new RelayCommand(CloseAllDocuments, () => OpenDocuments.Count > 0);

            UndoCommand = new RelayCommand(() =>
            {
                if (UndoRedo.CanUndo)
                {
                    var desc = UndoRedo.CurrentUndoDescription;
                    UndoRedo.Undo();
                    StatusMessage = $"Undid: {desc}";
                }
            }, () => UndoRedo.CanUndo);

            RedoCommand = new RelayCommand(() =>
            {
                if (UndoRedo.CanRedo)
                {
                    var desc = UndoRedo.CurrentRedoDescription;
                    UndoRedo.Redo();
                    StatusMessage = $"Redid: {desc}";
                }
            }, () => UndoRedo.CanRedo);

            UndoRedo.StateChanged += (_, _) =>
            {
                UndoCommand.RaiseCanExecuteChanged();
                RedoCommand.RaiseCanExecuteChanged();
                RequestMapRefresh();
                UpdateProjectedWaypoints();
            };

            ToggleTrackEditModeCommand = new RelayCommand(ToggleTrackEditMode, () => ActiveTrack != null && ActiveTrack.IsSelected && ActiveWaypoint == null);
            ToggleBoxSelectModeCommand = new RelayCommand(ToggleBoxSelectMode);
            ToggleAddWaypointModeCommand = new RelayCommand(ToggleAddWaypointMode);
            DeleteSelectedPointsCommand = new RelayCommand(DeleteSelectedTrackPoints, () => SelectedTrackPoints.Count > 0);
            SplitTrackCommand = new RelayCommand(SplitActiveTrackAtSelectedPoint, () => ActiveTrack != null && SelectedTrackPoints.Count == 1);
            ReverseTrackCommand = new RelayCommand(ReverseActiveTrack, () => ActiveTrack != null);
            SimplifyTrackCommand = new RelayCommand(SimplifyActiveTrack, () => ActiveTrack != null);
            ToggleToolsMenuCommand = new RelayCommand(() => IsToolsMenuOpen = !IsToolsMenuOpen);
            CloseToolsMenuCommand = new RelayCommand(() => IsToolsMenuOpen = false);
            SimplifyWithToleranceCommand = new RelayCommand(SimplifyWithTolerance, () => ActiveTrack != null && ActiveTrack.Points.Count >= 3);
            AddEndToBeginningCommand = new RelayCommand(AddEndToBeginningActiveTrack, () => ActiveTrack != null && ActiveTrack.Points.Count >= 2);
            SimplifyPaceCommand = new RelayCommand(SimplifyPaceActiveTrack, () => ActiveTrack != null && ActiveTrack.Points.Count > 0);
            ReplaceElevationsCommand = new RelayCommand(() => _ = ReplaceElevationsActiveTrackAsync(), () => ActiveTrack != null && ActiveTrack.Points.Count > 0);
            ClearPointsWithoutLocationCommand = new RelayCommand(ClearPointsWithoutLocationActiveTrack, () => ActiveTrack != null && ActiveTrack.Points.Count > 0);

            AddWaypointCommand = new RelayCommand(AddNewWaypointDefault, () => ActiveDocument != null);
            DeleteActiveWaypointCommand = new RelayCommand(DeleteActiveWaypoint, () => ActiveWaypoint != null && ActiveDocument != null);

            ZoomToActiveTrackCommand = new RelayCommand(ZoomToActiveTrack, () => ActiveTrack != null && ActiveTrack.Points.Count > 0);
            ZoomToAllCommand = new RelayCommand(ZoomToAll, () => OpenDocuments.Count > 0);

            ToggleThemeCommand = new RelayCommand(() => ThemeManager.Current.ToggleTheme());
            ThemeManager.Current.ThemeChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(EditTrackButtonBackground));
                OnPropertyChanged(nameof(EditTrackButtonForeground));
                OnPropertyChanged(nameof(EditTrackButtonBorderBrush));
            };
            ToggleLeftPanelCommand = new RelayCommand(() => IsLeftPanelOpen = !IsLeftPanelOpen);
            ToggleRightPanelCommand = new RelayCommand(() => IsRightPanelOpen = !IsRightPanelOpen);
            ToggleBottomPanelCommand = new RelayCommand(() => IsBottomPanelOpen = !IsBottomPanelOpen);
            TogglePmTilesConfigCommand = new RelayCommand(() => IsPmTilesConfigOpen = !IsPmTilesConfigOpen);
            TogglePmTilesSettingsCommand = new RelayCommand(() => IsPmTilesSettingsOpen = !IsPmTilesSettingsOpen);
            CloseUpdateWindowCommand = new RelayCommand(() =>
            {
                if (!IsDownloadingUpdate)
                {
                    IsUpdateWindowOpen = false;
                }
            }, () => !IsDownloadingUpdate);
            StartUpdateCommand = new RelayCommand(() => _ = StartUpdateAsync());
            CheckForUpdatesManualCommand = new RelayCommand(() => _ = CheckForUpdatesAsync(silent: false));
            OpenGeoNamesSearchCommand = new RelayCommand(() => OpenGeoNamesSearchRequested?.Invoke(this, EventArgs.Empty));
            OpenWeatherOptionsCommand = new RelayCommand(() => OpenWeatherOptionsRequested?.Invoke(this, EventArgs.Empty));
            OpenErrorLogCommand = new RelayCommand(() => OpenErrorLogRequested?.Invoke(this, EventArgs.Empty));

            GeoNamesService.ConfigurationChanged += (_, _) => RefreshSearchButtonVisibility();

            LayerOptions.LayerSettingsChanged += (_, _) => RequestMapRefresh();

            OpenDocuments.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null)
                {
                    foreach (TrackDocument doc in e.NewItems)
                    {
                        doc.PropertyChanged += OnDocumentPropertyChanged;
                        doc.Waypoints.CollectionChanged += OnDocumentWaypointsChanged;
                        doc.Tracks.CollectionChanged += OnDocumentTracksChanged;
                        foreach (var w in doc.Waypoints)
                        {
                            w.PropertyChanged += OnWaypointPropertyChanged;
                        }
                        foreach (var t in doc.Tracks)
                        {
                            t.PropertyChanged += OnTrackPropertyChanged;
                        }
                    }
                }
                if (e.OldItems != null)
                {
                    foreach (TrackDocument doc in e.OldItems)
                    {
                        doc.PropertyChanged -= OnDocumentPropertyChanged;
                        doc.Waypoints.CollectionChanged -= OnDocumentWaypointsChanged;
                        doc.Tracks.CollectionChanged -= OnDocumentTracksChanged;
                        foreach (var w in doc.Waypoints)
                        {
                            w.PropertyChanged -= OnWaypointPropertyChanged;
                        }
                        foreach (var t in doc.Tracks)
                        {
                            t.PropertyChanged -= OnTrackPropertyChanged;
                        }
                    }
                }
                OnPropertyChanged(nameof(HasNoOpenDocuments));
                RequestMapRefresh();
            };
        }

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TrackDocument.IsVisible))
            {
                if (sender is TrackDocument doc && !doc.IsVisible)
                {
                    if (ActiveTrack != null && doc.Tracks.Contains(ActiveTrack))
                    {
                        ActiveTrack = null;
                    }
                }
                RequestMapRefresh();
            }
            else if (e.PropertyName == nameof(TrackDocument.Color))
            {
                RequestMapRefresh();
            }
        }

        private void OnTrackPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TrackModel.IsVisible))
            {
                if (sender is TrackModel trk && !trk.IsVisible)
                {
                    if (ActiveTrack == trk)
                    {
                        ActiveTrack = null;
                    }
                }
                RequestMapRefresh();
            }
        }

        private void OnDocumentWaypointsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
            {
                foreach (WaypointModel w in e.NewItems)
                {
                    w.PropertyChanged += OnWaypointPropertyChanged;
                }
            }
            if (e.OldItems != null)
            {
                foreach (WaypointModel w in e.OldItems)
                {
                    w.PropertyChanged -= OnWaypointPropertyChanged;
                }
            }
            UpdateProjectedWaypoints();
            RequestMapRefresh();
        }

        private void OnDocumentTracksChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
            {
                foreach (TrackModel trk in e.NewItems)
                {
                    trk.PropertyChanged += OnTrackPropertyChanged;
                }
            }
            if (e.OldItems != null)
            {
                foreach (TrackModel trk in e.OldItems)
                {
                    trk.PropertyChanged -= OnTrackPropertyChanged;
                }
            }
            UpdateProjectedWaypoints();
            RequestMapRefresh();
        }

        private void OnWaypointPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WaypointModel.Latitude) ||
                e.PropertyName == nameof(WaypointModel.Longitude) ||
                e.PropertyName == nameof(WaypointModel.Name) ||
                e.PropertyName == nameof(WaypointModel.Symbol) ||
                e.PropertyName == nameof(WaypointModel.IsSelected))
            {
                UpdateProjectedWaypoints();
                RequestMapRefresh();
            }
        }

        public bool HasNoOpenDocuments => OpenDocuments.Count == 0;

        public TrackDocument? ActiveDocument
        {
            get => _activeDocument;
            set
            {
                if (IsTrackEditingMode && ActiveTrack != null && value != _activeDocument)
                {
                    // While a track is being edited, it is always the selected item.
                    return;
                }

                if (_activeDocument != value)
                {
                    if (_activeDocument != null) _activeDocument.IsSelected = false;
                    _activeDocument = value;
                    if (_activeDocument != null) _activeDocument.IsSelected = true;

                    OnPropertyChanged(nameof(ActiveDocument));
                    SaveActiveCommand.RaiseCanExecuteChanged();
                    SaveAsGpxCommand.RaiseCanExecuteChanged();
                    CloseActiveCommand.RaiseCanExecuteChanged();
                    AddWaypointCommand.RaiseCanExecuteChanged();

                    // Update active track and waypoint
                    if (_activeDocument?.IsVisible == true && _activeDocument?.Tracks.Count > 0)
                    {
                        ActiveWaypoint = null;
                        ActiveTrack = _activeDocument.Tracks[0];
                    }
                    else if (_activeDocument?.IsVisible == true && _activeDocument?.Waypoints.Count > 0)
                    {
                        ActiveTrack = null;
                        ActiveWaypoint = _activeDocument.Waypoints[0];
                    }
                    else
                    {
                        ActiveTrack = null;
                        ActiveWaypoint = null;
                    }

                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                }
            }
        }


        public TrackModel? ActiveTrack
        {
            get => _activeTrack;
            set
            {
                if (IsTrackEditingMode && _activeTrack != null && value != _activeTrack)
                {
                    // While in track edit mode, the editing track cannot be deselected or switched away
                    return;
                }

                if (_activeTrack != value)
                {
                    if (_activeTrack != null)
                    {
                        _activeTrack.IsSelected = false;
                        _activeTrack.IsEditing = false;
                    }
                    _activeTrack = value;
                    if (_activeTrack != null)
                    {
                        _activeTrack.IsSelected = true;
                        if (_activeWaypoint != null)
                        {
                            _activeWaypoint.IsSelected = false;
                            _activeWaypoint = null;
                            OnPropertyChanged(nameof(ActiveWaypoint));
                            DeleteActiveWaypointCommand.RaiseCanExecuteChanged();
                        }
                    }

                    IsTrackEditingMode = false;
                    SelectedTrackPoints.Clear();
                    SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                    SelectedProfilePoint = null;
                    TriggerClearHoverScrub();

                    OnPropertyChanged(nameof(ActiveTrack));
                    ToggleTrackEditModeCommand.RaiseCanExecuteChanged();
                    ZoomToActiveTrackCommand.RaiseCanExecuteChanged();
                    ReverseTrackCommand.RaiseCanExecuteChanged();
                    SimplifyTrackCommand.RaiseCanExecuteChanged();
                    SimplifyWithToleranceCommand.RaiseCanExecuteChanged();
                    AddEndToBeginningCommand.RaiseCanExecuteChanged();
                    SimplifyPaceCommand.RaiseCanExecuteChanged();
                    ReplaceElevationsCommand.RaiseCanExecuteChanged();
                    ClearPointsWithoutLocationCommand.RaiseCanExecuteChanged();

                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                }
                else if (_activeTrack != null)
                {
                    if (!_activeTrack.IsSelected)
                    {
                        _activeTrack.IsSelected = true;
                    }
                    if (_activeWaypoint != null)
                    {
                        _activeWaypoint.IsSelected = false;
                        _activeWaypoint = null;
                        OnPropertyChanged(nameof(ActiveWaypoint));
                        DeleteActiveWaypointCommand.RaiseCanExecuteChanged();
                    }
                    ToggleTrackEditModeCommand.RaiseCanExecuteChanged();
                    RequestMapRefresh();
                }
            }
        }


        public WaypointModel? ActiveWaypoint
        {
            get => _activeWaypoint;
            set
            {
                if (IsTrackEditingMode && ActiveTrack != null && value != null)
                {
                    // If a track is being edited, it is always the selected item. Nothing else can become selected.
                    return;
                }

                if (_activeWaypoint != value)
                {
                    if (_activeWaypoint != null) _activeWaypoint.IsSelected = false;
                    _activeWaypoint = value;
                    if (_activeWaypoint != null)
                    {
                        _activeWaypoint.IsSelected = true;
                        // Deselect track so waypoint is the sole selected entity
                        if (_activeTrack != null)
                        {
                            _activeTrack.IsSelected = false;
                        }
                        // Auto-open bottom panel on waypoint selection for instant metadata inspection
                        IsBottomPanelOpen = true;
                    }

                    OnPropertyChanged(nameof(ActiveWaypoint));
                    ToggleTrackEditModeCommand.RaiseCanExecuteChanged();
                    DeleteActiveWaypointCommand.RaiseCanExecuteChanged();
                    RequestMapRefresh();
                }
            }
        }


        public bool IsTrackEditingMode
        {
            get => _isTrackEditingMode;
            set
            {
                if (_isTrackEditingMode != value)
                {
                    _isTrackEditingMode = value;
                    SelectedTrackPoints.Clear();
                    SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                    if (ActiveTrack != null)
                    {
                        ActiveTrack.IsEditing = value;
                        if (value)
                        {
                            ActiveTrack.IsSelected = true;
                            if (_activeWaypoint != null)
                            {
                                _activeWaypoint.IsSelected = false;
                                _activeWaypoint = null;
                                OnPropertyChanged(nameof(ActiveWaypoint));
                            }
                            IsBottomPanelOpen = true;
                        }
                    }
                    OnPropertyChanged(nameof(IsTrackEditingMode));
                    OnPropertyChanged(nameof(EditTrackButtonBackground));
                    OnPropertyChanged(nameof(EditTrackButtonForeground));
                    OnPropertyChanged(nameof(EditTrackButtonBorderBrush));
                    OnPropertyChanged(nameof(EditTrackButtonFontWeight));
                    ToggleTrackEditModeCommand.RaiseCanExecuteChanged();

                    if (ActiveTrack != null && ActiveDocument != null)
                    {
                        var ptsJson = value ? JsonSerializer.Serialize(ActiveTrack.Points.Select(p => new { lat = p.Latitude, lon = p.Longitude, ele = p.Elevation })) : "";
                        TrackEditingStateChanged?.Invoke(this, (value, ActiveDocument.Id, ActiveTrack.Id, ptsJson));
                    }
                    else
                    {
                        TrackEditingStateChanged?.Invoke(this, (false, "", "", ""));
                    }
                    RequestMapRefresh();
                }
            }
        }

        public Brush EditTrackButtonBackground => IsTrackEditingMode
            ? new SolidColorBrush(Color.FromArgb(255, 234, 88, 12)) // Prominent vibrant orange #EA580C
            : (Application.Current?.Resources.Contains("ButtonBackgroundBrush") == true
                ? (Brush)Application.Current.Resources["ButtonBackgroundBrush"]
                : new SolidColorBrush(Color.FromArgb(255, 30, 41, 59)));

        public Brush EditTrackButtonForeground => IsTrackEditingMode
            ? new SolidColorBrush(Colors.White)
            : (Application.Current?.Resources.Contains("ButtonForegroundBrush") == true
                ? (Brush)Application.Current.Resources["ButtonForegroundBrush"]
                : new SolidColorBrush(Color.FromArgb(255, 248, 250, 252)));

        public Brush EditTrackButtonBorderBrush => IsTrackEditingMode
            ? new SolidColorBrush(Color.FromArgb(255, 251, 146, 60)) // #FB923C
            : (Application.Current?.Resources.Contains("ButtonBorderBrush") == true
                ? (Brush)Application.Current.Resources["ButtonBorderBrush"]
                : new SolidColorBrush(Color.FromArgb(255, 51, 65, 85)));

        public FontWeight EditTrackButtonFontWeight => IsTrackEditingMode ? FontWeights.Bold : FontWeights.SemiBold;

        public TrackPointModel? SelectedProfilePoint
        {
            get => _selectedProfilePoint;
            set
            {
                if (_selectedProfilePoint != value)
                {
                    _selectedProfilePoint = value;
                    OnPropertyChanged(nameof(SelectedProfilePoint));
                }
            }
        }

        public bool IsBoxSelectMode
        {
            get => _isBoxSelectMode;
            set
            {
                if (_isBoxSelectMode != value)
                {
                    _isBoxSelectMode = value;
                    OnPropertyChanged(nameof(IsBoxSelectMode));
                }
            }
        }

        public bool IsAddWaypointMode
        {
            get => _isAddWaypointMode;
            set
            {
                if (_isAddWaypointMode != value)
                {
                    _isAddWaypointMode = value;
                    OnPropertyChanged(nameof(IsAddWaypointMode));
                }
            }
        }

        public bool IsLeftPanelOpen
        {
            get => _isLeftPanelOpen;
            set { if (_isLeftPanelOpen != value) { _isLeftPanelOpen = value; OnPropertyChanged(nameof(IsLeftPanelOpen)); } }
        }

        public bool IsRightPanelOpen
        {
            get => _isRightPanelOpen;
            set { if (_isRightPanelOpen != value) { _isRightPanelOpen = value; OnPropertyChanged(nameof(IsRightPanelOpen)); } }
        }

        public bool IsBottomPanelOpen
        {
            get => _isBottomPanelOpen;
            set { if (_isBottomPanelOpen != value) { _isBottomPanelOpen = value; OnPropertyChanged(nameof(IsBottomPanelOpen)); } }
        }

        public bool IsPmTilesConfigOpen
        {
            get => _isPmTilesConfigOpen;
            set { if (_isPmTilesConfigOpen != value) { _isPmTilesConfigOpen = value; OnPropertyChanged(nameof(IsPmTilesConfigOpen)); } }
        }

        public bool IsPmTilesSettingsOpen
        {
            get => _isPmTilesSettingsOpen;
            set { if (_isPmTilesSettingsOpen != value) { _isPmTilesSettingsOpen = value; OnPropertyChanged(nameof(IsPmTilesSettingsOpen)); } }
        }

        public bool IsToolsMenuOpen
        {
            get => _isToolsMenuOpen;
            set
            {
                if (_isToolsMenuOpen != value)
                {
                    _isToolsMenuOpen = value;
                    OnPropertyChanged(nameof(IsToolsMenuOpen));
                    OnPropertyChanged(nameof(ToolsMenuVisibility));
                }
            }
        }

        public Visibility ToolsMenuVisibility => IsToolsMenuOpen ? Visibility.Visible : Visibility.Collapsed;

        public double SimplifyToleranceFeet
        {
            get => _simplifyToleranceFeet;
            set
            {
                if (Math.Abs(_simplifyToleranceFeet - value) > 1e-2)
                {
                    _simplifyToleranceFeet = value;
                    _simplifyToleranceFeetText = value.ToString("G");
                    OnPropertyChanged(nameof(SimplifyToleranceFeet));
                    OnPropertyChanged(nameof(SimplifyToleranceFeetText));
                }
            }
        }

        public string SimplifyToleranceFeetText
        {
            get => _simplifyToleranceFeetText;
            set
            {
                if (_simplifyToleranceFeetText != value)
                {
                    _simplifyToleranceFeetText = value;
                    if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                    {
                        _simplifyToleranceFeet = parsed;
                        OnPropertyChanged(nameof(SimplifyToleranceFeet));
                    }
                    OnPropertyChanged(nameof(SimplifyToleranceFeetText));
                }
            }
        }

        public double SimplifyPaceMph
        {
            get => _simplifyPaceMph;
            set
            {
                if (Math.Abs(_simplifyPaceMph - value) > 1e-2)
                {
                    _simplifyPaceMph = value;
                    _simplifyPaceMphText = value.ToString("G");
                    OnPropertyChanged(nameof(SimplifyPaceMph));
                    OnPropertyChanged(nameof(SimplifyPaceMphText));
                }
            }
        }

        public string SimplifyPaceMphText
        {
            get => _simplifyPaceMphText;
            set
            {
                if (_simplifyPaceMphText != value)
                {
                    _simplifyPaceMphText = value;
                    if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                    {
                        _simplifyPaceMph = parsed;
                        OnPropertyChanged(nameof(SimplifyPaceMph));
                    }
                    OnPropertyChanged(nameof(SimplifyPaceMphText));
                }
            }
        }

        public double BufferDistanceMeters
        {
            get => _bufferDistanceMeters;
            set
            {
                if (Math.Abs(_bufferDistanceMeters - value) > 1e-2)
                {
                    _bufferDistanceMeters = value;
                    OnPropertyChanged(nameof(BufferDistanceMeters));
                    UpdateProjectedWaypoints();
                }
            }
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set { if (_statusMessage != value) { _statusMessage = value; OnPropertyChanged(nameof(StatusMessage)); } }
        }

        public string PointerLatLonText
        {
            get => _pointerLatLonText;
            set { if (_pointerLatLonText != value) { _pointerLatLonText = value; OnPropertyChanged(nameof(PointerLatLonText)); } }
        }

        // File Operations

        public async Task OpenFileAsync()
        {
            try
            {
                var dialog = new OpenSilver.Controls.OpenFileDialog
                {
                    Filter = "Track & GPS Files (*.gpx, *.fit)|*.gpx;*.fit|GPX Files (*.gpx)|*.gpx|Garmin FIT Files (*.fit)|*.fit|All Files (*.*)|*.*",
                    Multiselect = true
                };

                bool? result = await dialog.ShowDialogAsync();
                if (result == true && dialog.Files != null)
                {
                    foreach (var file in dialog.Files)
                    {
                        using var stream = file.OpenRead();
                        await LoadFromStreamAsync(stream, file.Name);
                    }
                }
                else if (result == true && dialog.File != null)
                {
                    using var stream = dialog.File.OpenRead();
                    await LoadFromStreamAsync(stream, dialog.File.Name);
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error opening file: {ex.Message}";
            }
        }

        public async Task LoadFromStreamAsync(Stream stream, string fileName, bool zoomToTrack = true)
        {
            try
            {
                StatusMessage = $"Loading {Path.GetFileName(fileName)}...";
                var ext = Path.GetExtension(fileName).ToLowerInvariant();

                TrackDocument doc;
                if (ext == ".fit")
                {
                    doc = await FitFileService.LoadAsync(stream, fileName);
                }
                else
                {
                    doc = await GpxFileService.LoadAsync(stream, fileName);
                }

                // Assign distinct color
                int colorIdx = OpenDocuments.Count % DocumentPalette.Length;
                doc.Color = DocumentPalette[colorIdx];

                OpenDocuments.Add(doc);
                ActiveDocument = doc;

                StatusMessage = $"Loaded {doc.Name} ({doc.Tracks.Count} tracks, {doc.Waypoints.Count} waypoints)";
                CloseAllCommand.RaiseCanExecuteChanged();
                ZoomToAllCommand.RaiseCanExecuteChanged();

                if (zoomToTrack)
                {
                    ZoomToActiveTrack();
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to parse {fileName}: {ex.Message}";
            }
        }

        public async Task LoadSampleTrackAsync(bool zoomToTrack = true)
        {
            try
            {
                StatusMessage = "Loading Grand Canyon sample track and waypoints...";
                var assembly = Assembly.GetExecutingAssembly();
                var resourceName = assembly.GetManifestResourceNames()
                    .FirstOrDefault(r => r.EndsWith("SampleGrandCanyon.gpx", StringComparison.OrdinalIgnoreCase));

                if (resourceName != null)
                {
                    using var stream = assembly.GetManifestResourceStream(resourceName);
                    if (stream != null)
                    {
                        await LoadFromStreamAsync(stream, "SampleGrandCanyon.gpx", zoomToTrack);
                        return;
                    }
                }

                // Fallback to direct file read if running in Photino desktop
                var localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "SampleGrandCanyon.gpx");
                if (File.Exists(localPath))
                {
                    using var stream = File.OpenRead(localPath);
                    await LoadFromStreamAsync(stream, "SampleGrandCanyon.gpx", zoomToTrack);
                    return;
                }

                StatusMessage = "Sample track resource not found.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to load sample: {ex.Message}";
            }
        }

        public async Task SaveActiveFileAsync()
        {
            if (ActiveDocument == null) return;
            await SaveAsGpxAsync();
        }

        public async Task SaveAsGpxAsync()
        {
            if (ActiveDocument == null) return;

            try
            {
                StatusMessage = $"Exporting {ActiveDocument.Name} to GPX...";
                using var ms = new MemoryStream();
                await GpxFileService.SaveAsync(ActiveDocument, ms);
                byte[] bytes = ms.ToArray();

                var fileName = ActiveDocument.Name.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase)
                    ? ActiveDocument.Name
                    : $"{ActiveDocument.Name}.gpx";

                // Save or download based on platform
                FileDownloadHelper.TriggerBrowserDownload(fileName, bytes, "application/gpx+xml");

                ActiveDocument.IsDirty = false;
                StatusMessage = $"Successfully exported {fileName} ({bytes.Length:N0} bytes)";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Export failed: {ex.Message}";
            }
        }

        public void CloseDocument(TrackDocument doc)
        {
            if (doc == null) return;
            OpenDocuments.Remove(doc);
            if (ActiveDocument == doc)
            {
                ActiveDocument = OpenDocuments.LastOrDefault();
            }
            CloseAllCommand.RaiseCanExecuteChanged();
            ZoomToAllCommand.RaiseCanExecuteChanged();
            RequestMapRefresh();
        }

        public void CloseAllDocuments()
        {
            OpenDocuments.Clear();
            ActiveDocument = null;
            ActiveTrack = null;
            ActiveWaypoint = null;
            SelectedTrackPoints.Clear();
            ProjectedWaypointMarkers.Clear();
            UndoRedo.Clear();
            CloseAllCommand.RaiseCanExecuteChanged();
            ZoomToAllCommand.RaiseCanExecuteChanged();
            RequestMapRefresh();
        }

        // Track Editing Actions

        public void ToggleTrackEditMode()
        {
            IsTrackEditingMode = !IsTrackEditingMode;
            StatusMessage = IsTrackEditingMode
                ? "Track Edit Mode: Click/drag vertices · Drag midpoint handle to insert · Shift/Ctrl to select · Del to delete"
                : "Exited Track Edit Mode.";
        }

        public void ToggleBoxSelectMode()
        {
            IsBoxSelectMode = !IsBoxSelectMode;
            if (IsBoxSelectMode && !IsTrackEditingMode && ActiveTrack != null)
            {
                IsTrackEditingMode = true;
            }
            StatusMessage = IsBoxSelectMode ? "Box Select Active: Click and drag a rectangle to select points" : "Box Select Inactive.";
        }

        public void ToggleAddWaypointMode()
        {
            IsAddWaypointMode = !IsAddWaypointMode;
            StatusMessage = IsAddWaypointMode ? "Add Waypoint: Click anywhere on the map to place a new waypoint" : "Add Waypoint Inactive.";
        }

        public void AddNewWaypointDefault()
        {
            if (ActiveDocument == null) return;
            double lat = 36.0535;
            double lon = -112.1432;

            if (ActiveTrack != null && ActiveTrack.Points.Count > 0)
            {
                lat = ActiveTrack.Points[0].Latitude + 0.001;
                lon = ActiveTrack.Points[0].Longitude + 0.001;
            }

            AddWaypointAtCoordinate(lat, lon);
        }

        public void AddWaypointAtCoordinate(double lat, double lon)
        {
            if (ActiveDocument == null) return;
            var doc = ActiveDocument;

            int count = doc.Waypoints.Count + 1;
            var wpt = new WaypointModel
            {
                Name = $"WP{count:D2}",
                Latitude = lat,
                Longitude = lon,
                Symbol = "Flag",
                TimestampUtc = DateTime.UtcNow
            };

            var cmd = new AddWaypointCommand(doc, wpt,
                onExecute: () =>
                {
                    doc.MarkDirty();
                    ActiveWaypoint = wpt;
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                },
                onUndo: () =>
                {
                    doc.MarkDirty();
                    if (ActiveWaypoint == wpt)
                    {
                        ActiveWaypoint = doc.Waypoints.LastOrDefault();
                    }
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Added waypoint '{wpt.Name}' at {lat:F5}, {lon:F5}";
        }

        public void DeleteActiveWaypoint()
        {
            if (ActiveWaypoint == null || ActiveDocument == null) return;
            var doc = ActiveDocument;
            var wptToDelete = ActiveWaypoint;

            var cmd = new DeleteWaypointCommand(doc, wptToDelete,
                onExecute: () =>
                {
                    doc.MarkDirty();
                    if (ActiveWaypoint == wptToDelete)
                    {
                        ActiveWaypoint = doc.Waypoints.LastOrDefault();
                    }
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                },
                onUndo: () =>
                {
                    doc.MarkDirty();
                    ActiveWaypoint = wptToDelete;
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Deleted waypoint '{wptToDelete.Name}'.";
        }

        public void DeleteSelectedTrackPoints()
        {
            if (ActiveTrack == null || SelectedTrackPoints.Count == 0 || ActiveDocument == null) return;

            var toDelete = SelectedTrackPoints.Select(p => (p.Index, p.Clone())).ToList();
            var cmd = new DeleteTrackPointsCommand(ActiveTrack, toDelete, () =>
            {
                ActiveDocument.MarkDirty();
                SelectedTrackPoints.Clear();
                SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
                SplitTrackCommand.RaiseCanExecuteChanged();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Deleted {toDelete.Count} track point(s).";
        }

        public void SplitActiveTrackAtSelectedPoint()
        {
            if (ActiveTrack == null || SelectedTrackPoints.Count != 1 || ActiveDocument == null) return;

            int splitIndex = SelectedTrackPoints[0].Index;
            if (splitIndex <= 0 || splitIndex >= ActiveTrack.Points.Count - 1)
            {
                StatusMessage = "Cannot split at the first or last point.";
                return;
            }

            var cmd = new SplitTrackCommand(ActiveDocument, ActiveTrack, splitIndex, () =>
            {
                ActiveDocument.MarkDirty();
                SelectedTrackPoints.Clear();
                SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
                SplitTrackCommand.RaiseCanExecuteChanged();
                UpdateProjectedWaypoints();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Split track into two parts at point #{splitIndex + 1}.";
        }

        public void SplitActiveTrackAtPoint(TrackPointModel point)
        {
            if (ActiveTrack == null || ActiveDocument == null || point == null) return;

            int splitIndex = point.Index;
            if (splitIndex <= 0 || splitIndex >= ActiveTrack.Points.Count - 1)
            {
                StatusMessage = "Cannot split at the first or last point.";
                return;
            }

            var cmd = new SplitTrackCommand(ActiveDocument, ActiveTrack, splitIndex, () =>
            {
                ActiveDocument.MarkDirty();
                SelectedTrackPoints.Clear();
                SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
                SplitTrackCommand.RaiseCanExecuteChanged();
                UpdateProjectedWaypoints();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Split track into two parts at point #{splitIndex + 1}.";
        }

        public void ReverseActiveTrack()
        {
            if (ActiveTrack == null || ActiveDocument == null || ActiveTrack.Points.Count < 2) return;

            var points = ActiveTrack.Points;
            int n = points.Count;
            var originalPoints = points.Select(p => p.Clone()).ToList();
            var reversedPoints = points.Select(p => p.Clone()).Reverse().ToList();

            DateTime baseTime = originalPoints.FirstOrDefault(p => p.Time.HasValue)?.Time ?? DateTime.Today.AddHours(8);
            reversedPoints[0].Time = baseTime;

            for (int k = 1; k < n; k++)
            {
                var origPrev = originalPoints[n - k];
                var origCurr = originalPoints[n - 1 - k];

                TimeSpan delta = TimeSpan.FromSeconds(1);
                if (origPrev.Time.HasValue && origCurr.Time.HasValue && origPrev.Time.Value > origCurr.Time.Value)
                {
                    delta = origPrev.Time.Value - origCurr.Time.Value;
                    if (delta <= TimeSpan.Zero) delta = TimeSpan.FromSeconds(1);
                }
                else
                {
                    double distMeters = TrackModel.HaversineMeters(origPrev.Latitude, origPrev.Longitude, origCurr.Latitude, origCurr.Longitude);
                    double seconds = distMeters / 0.89408; // ~2.0 mph
                    delta = TimeSpan.FromSeconds(Math.Max(1.0, seconds));
                }

                reversedPoints[k].Time = reversedPoints[k - 1].Time.Value.Add(delta);
            }

            var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, reversedPoints, "Reverse Track", () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Reversed direction of '{ActiveTrack.Name}' ({reversedPoints.Count} points) with forward timestamps.";
            IsToolsMenuOpen = false;
        }

        public void AddEndToBeginningActiveTrack()
        {
            if (ActiveTrack == null || ActiveDocument == null || ActiveTrack.Points.Count < 2) return;

            var points = ActiveTrack.Points;
            int n = points.Count;
            var originalPoints = points.Select(p => p.Clone()).ToList();
            var reversedPoints = points.Select(p => p.Clone()).Reverse().ToList();

            DateTime lastTime = originalPoints[n - 1].Time ?? (originalPoints.FirstOrDefault(p => p.Time.HasValue)?.Time ?? DateTime.Today.AddHours(8));
            reversedPoints[0].Time = lastTime.AddSeconds(1);

            for (int k = 1; k < n; k++)
            {
                var origPrev = originalPoints[n - k];
                var origCurr = originalPoints[n - 1 - k];

                TimeSpan delta = TimeSpan.FromSeconds(1);
                if (origPrev.Time.HasValue && origCurr.Time.HasValue && origPrev.Time.Value > origCurr.Time.Value)
                {
                    delta = origPrev.Time.Value - origCurr.Time.Value;
                    if (delta <= TimeSpan.Zero) delta = TimeSpan.FromSeconds(1);
                }
                else
                {
                    double distMeters = TrackModel.HaversineMeters(origPrev.Latitude, origPrev.Longitude, origCurr.Latitude, origCurr.Longitude);
                    double seconds = distMeters / 0.89408; // ~2.0 mph
                    delta = TimeSpan.FromSeconds(Math.Max(1.0, seconds));
                }

                reversedPoints[k].Time = reversedPoints[k - 1].Time.Value.Add(delta);
            }

            foreach (var rp in reversedPoints)
            {
                rp.RawData = null;
            }

            var combinedPoints = originalPoints.Select(p => p.Clone()).Concat(reversedPoints).ToList();

            var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, combinedPoints, "Add End to Beginning", () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Added End to Beginning: out-and-back trail created ({combinedPoints.Count} points).";
            IsToolsMenuOpen = false;
        }

        public void SimplifyPaceActiveTrack()
        {
            if (ActiveTrack == null || ActiveDocument == null || ActiveTrack.Points.Count == 0) return;

            double mph = SimplifyPaceMph;
            if (mph <= 0.05) mph = 2.5;

            var points = ActiveTrack.Points;
            int n = points.Count;
            var originalPoints = points.Select(p => p.Clone()).ToList();
            var newPoints = points.Select(p => p.Clone()).ToList();

            double speedMps = mph * 0.44704; // 1 mph = 0.44704 m/s
            DateTime current = originalPoints[0].Time ?? DateTime.Today.AddHours(8);
            newPoints[0].Time = current;

            for (int i = 1; i < n; i++)
            {
                double distMeters = TrackModel.HaversineMeters(
                    newPoints[i - 1].Latitude, newPoints[i - 1].Longitude,
                    newPoints[i].Latitude, newPoints[i].Longitude);

                double seconds = distMeters / speedMps;
                if (seconds < 1.0) seconds = 1.0;

                current = current.Add(TimeSpan.FromSeconds(seconds));
                newPoints[i].Time = current;
            }

            var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, newPoints, $"Simplify Pace ({mph:F1} mph)", () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Standardized pace across {newPoints.Count} points to {mph:F1} mph.";
            IsToolsMenuOpen = false;
        }

        public async Task ReplaceElevationsActiveTrackAsync()
        {
            if (ActiveTrack == null || ActiveDocument == null || ActiveTrack.Points.Count == 0) return;

            StatusMessage = "Querying DEM elevation tiles...";
            IsToolsMenuOpen = false;

            try
            {
                var points = ActiveTrack.Points;
                var requiredTileKeys = points
                    .Select(p => HgtTile.GetTileKey(p.Latitude, p.Longitude))
                    .Distinct()
                    .OrderBy(k => k)
                    .ToList();

                var loadedTiles = new Dictionary<string, HgtTile>(StringComparer.OrdinalIgnoreCase);
                var missingTiles = new List<string>();

                for (int i = 0; i < requiredTileKeys.Count; i++)
                {
                    string key = requiredTileKeys[i];
                    StatusMessage = $"Loading DEM tile {key} ({i + 1}/{requiredTileKeys.Count})...";
                    var tile = await DemService.GetOrLoadTileAsync(key);
                    if (tile == null)
                    {
                        missingTiles.Add(key);
                    }
                    else
                    {
                        loadedTiles[key] = tile;
                    }
                }

                if (missingTiles.Count > 0)
                {
                    StatusMessage = $"DEM elevation replacement failed: Missing tile(s) {string.Join(", ", missingTiles)}.";
                    return;
                }

                var originalPoints = points.Select(p => p.Clone()).ToList();
                var newPoints = points.Select(p => p.Clone()).ToList();
                int updatedCount = 0;

                foreach (var pt in newPoints)
                {
                    string key = HgtTile.GetTileKey(pt.Latitude, pt.Longitude);
                    if (loadedTiles.TryGetValue(key, out var tile))
                    {
                        var newElev = tile.GetElevation(pt.Latitude, pt.Longitude);
                        if (newElev.HasValue)
                        {
                            pt.Elevation = Math.Round(newElev.Value, 1);
                            updatedCount++;
                        }
                    }
                }

                var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, newPoints, $"Replace Elevations ({updatedCount} pts)", () =>
                {
                    ActiveDocument.MarkDirty();
                    UpdateProjectedWaypoints();
                    SyncTrackEditingMap();
                    RequestMapRefresh();
                });

                UndoRedo.ExecuteCommand(cmd);
                StatusMessage = $"Replaced elevations for {updatedCount} points from {loadedTiles.Count} DEM tile(s).";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to replace elevations: {ex.Message}";
            }
        }

        public void ClearPointsWithoutLocationActiveTrack()
        {
            if (ActiveTrack == null || ActiveDocument == null || ActiveTrack.Points.Count == 0) return;

            var points = ActiveTrack.Points;
            int originalCount = points.Count;

            static bool IsValid(TrackPointModel p) =>
                !double.IsNaN(p.Latitude) && !double.IsNaN(p.Longitude) &&
                !double.IsInfinity(p.Latitude) && !double.IsInfinity(p.Longitude) &&
                (Math.Abs(p.Latitude) > 1e-6 || Math.Abs(p.Longitude) > 1e-6) &&
                p.Latitude >= -90.0 && p.Latitude <= 90.0 &&
                p.Longitude >= -180.0 && p.Longitude <= 180.0;

            var validPoints = points.Where(IsValid).Select(p => p.Clone()).ToList();
            int removed = originalCount - validPoints.Count;

            if (removed == 0)
            {
                StatusMessage = "All track points have valid geographic coordinates.";
                IsToolsMenuOpen = false;
                return;
            }

            var originalPoints = points.Select(p => p.Clone()).ToList();
            var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, validPoints, $"Clear {removed} pts w/o location", () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Cleared {removed} point(s) without valid location ({validPoints.Count} points remaining).";
            IsToolsMenuOpen = false;
        }

        public void SimplifyWithTolerance()
        {
            if (ActiveTrack == null || ActiveTrack.Points.Count < 3 || ActiveDocument == null) return;
            double tolFeet = SimplifyToleranceFeet;
            if (tolFeet <= 0.1) tolFeet = 1.0;

            int originalCount = ActiveTrack.Points.Count;
            var points = ActiveTrack.Points;

            double lat0 = points[0].Latitude;
            double lon0 = points[0].Longitude;
            double degToRad = Math.PI / 180.0;
            double R = 6378137.0; // Earth radius in meters
            double cosLat = Math.Cos(lat0 * degToRad);

            var coords = new NetTopologySuite.Geometries.Coordinate[originalCount];
            for (int i = 0; i < originalCount; i++)
            {
                double x = R * (points[i].Longitude - lon0) * degToRad * cosLat;
                double y = R * (points[i].Latitude - lat0) * degToRad;
                coords[i] = new NetTopologySuite.Geometries.Coordinate(x, y);
            }

            var lineString = NetTopologySuite.Geometries.GeometryFactory.Default.CreateLineString(coords);
            double toleranceMeters = tolFeet * 0.3048;
            var simplifiedGeom = NetTopologySuite.Simplify.DouglasPeuckerSimplifier.Simplify(lineString, toleranceMeters);
            var resultCoords = simplifiedGeom.Coordinates;

            int originalIdx = 0;
            var keptPoints = new List<TrackPointModel>();
            for (int i = 0; i < resultCoords.Length; i++)
            {
                var sc = resultCoords[i];
                while (originalIdx < originalCount)
                {
                    double px = R * (points[originalIdx].Longitude - lon0) * degToRad * cosLat;
                    double py = R * (points[originalIdx].Latitude - lat0) * degToRad;
                    if (Math.Abs(px - sc.X) < 1e-4 && Math.Abs(py - sc.Y) < 1e-4)
                    {
                        keptPoints.Add(points[originalIdx].Clone());
                        originalIdx++;
                        break;
                    }
                    originalIdx++;
                }
            }

            if (keptPoints.Count >= originalCount)
            {
                StatusMessage = $"Simplification at {tolFeet:F1} ft did not eliminate any points.";
                IsToolsMenuOpen = false;
                return;
            }

            var originalPoints = points.Select(p => p.Clone()).ToList();
            var cmd = new ReplaceTrackPointsCommand(ActiveTrack, originalPoints, keptPoints, $"Simplify ({tolFeet:F1} ft)", () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            int removed = originalCount - keptPoints.Count;
            StatusMessage = $"Simplified track from {originalCount} to {keptPoints.Count} points ({removed} removed, tol: {tolFeet:F1} ft).";
            IsToolsMenuOpen = false;
        }

        public void SimplifyActiveTrack() => SimplifyWithTolerance();

        private static List<TrackPointModel> DouglasPeucker(List<TrackPointModel> points, double epsilon)
        {
            if (points.Count < 3) return points;

            int dmaxIdx = 0;
            double dmax = 0;
            int last = points.Count - 1;

            for (int i = 1; i < last; i++)
            {
                double d = PerpendicularDistance(points[i], points[0], points[last]);
                if (d > dmax)
                {
                    dmax = d;
                    dmaxIdx = i;
                }
            }

            if (dmax > epsilon)
            {
                var rec1 = DouglasPeucker(points.Take(dmaxIdx + 1).ToList(), epsilon);
                var rec2 = DouglasPeucker(points.Skip(dmaxIdx).ToList(), epsilon);
                return rec1.Take(rec1.Count - 1).Concat(rec2).ToList();
            }
            else
            {
                return [points[0], points[last]];
            }
        }

        private static double PerpendicularDistance(TrackPointModel pt, TrackPointModel lineStart, TrackPointModel lineEnd)
        {
            double dx = lineEnd.Longitude - lineStart.Longitude;
            double dy = lineEnd.Latitude - lineStart.Latitude;
            double mag = Math.Sqrt(dx * dx + dy * dy);
            if (mag < 1e-12) return 0;

            double u = ((pt.Longitude - lineStart.Longitude) * dx + (pt.Latitude - lineStart.Latitude) * dy) / (mag * mag);
            double clamped = Math.Clamp(u, 0.0, 1.0);
            double projX = lineStart.Longitude + clamped * dx;
            double projY = lineStart.Latitude + clamped * dy;

            double diffX = pt.Longitude - projX;
            double diffY = pt.Latitude - projY;
            return Math.Sqrt(diffX * diffX + diffY * diffY);
        }

        // Map Callback Handlers

        public void OnMapPointerMoved(double lat, double lon)
        {
            PointerLatLonText = $"{lat:F5}°, {lon:F5}°";
        }

        public void OnTrackClicked(string fileId, string trackId)
        {
            if (IsTrackEditingMode && ActiveTrack != null)
            {
                // If a track is being edited, it is always the selected item.
                return;
            }

            var doc = OpenDocuments.FirstOrDefault(d => d.Id == fileId);
            if (doc != null)
            {
                if (ActiveDocument != doc)
                {
                    ActiveDocument = doc;
                }
                var trk = doc.Tracks.FirstOrDefault(t => t.Id == trackId);
                if (trk != null)
                {
                    ActiveWaypoint = null;
                    ActiveTrack = trk;
                    IsBottomPanelOpen = true;
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                }
            }
        }


        public void OnWaypointClicked(string fileId, string waypointId)
        {
            if (IsTrackEditingMode && ActiveTrack != null)
            {
                // If a track is being edited, it is always the selected item.
                return;
            }

            var doc = OpenDocuments.FirstOrDefault(d => d.Id == fileId);
            if (doc != null)
            {
                if (ActiveDocument != doc)
                {
                    ActiveDocument = doc;
                }
                var wpt = doc.Waypoints.FirstOrDefault(w => w.Id == waypointId);
                if (wpt != null)
                {
                    ActiveWaypoint = wpt;
                }
            }
        }

        public void OnWaypointMoved(string fileId, string waypointId, double newLat, double newLon)
        {
            var doc = OpenDocuments.FirstOrDefault(d => d.Id == fileId);
            var wpt = doc?.Waypoints.FirstOrDefault(w => w.Id == waypointId);
            if (wpt != null && doc != null)
            {
                double oldLat = wpt.Latitude;
                double oldLon = wpt.Longitude;

                var cmd = new MoveWaypointCommand(wpt, oldLat, oldLon, newLat, newLon, () =>
                {
                    doc.MarkDirty();
                    UpdateProjectedWaypoints();
                    RequestMapRefresh();
                });
                UndoRedo.ExecuteCommand(cmd);
                StatusMessage = $"Moved waypoint '{wpt.Name}' to {newLat:F5}, {newLon:F5}";
            }
        }

        public void OnTrackPointsSelected(string fileId, string trackId, string indicesJson)
        {
            if (ActiveTrack == null) return;

            try
            {
                var indices = JsonSerializer.Deserialize<int[]>(indicesJson);
                SelectedTrackPoints.Clear();
                foreach (var pt in ActiveTrack.Points) pt.IsSelected = false;

                if (indices != null)
                {
                    foreach (var idx in indices)
                    {
                        if (idx >= 0 && idx < ActiveTrack.Points.Count)
                        {
                            var pt = ActiveTrack.Points[idx];
                            pt.IsSelected = true;
                            SelectedTrackPoints.Add(pt);
                        }
                    }
                }

                DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
                SplitTrackCommand.RaiseCanExecuteChanged();
                TrackPointsSelectionFromMap?.Invoke(this, indices ?? Array.Empty<int>());
            }
            catch { }
        }

        public void SetSelectedTrackPointsFromList(IEnumerable<TrackPointModel> points, bool notifyMap = true)
        {
            if (ActiveTrack == null) return;

            SelectedTrackPoints.Clear();
            foreach (var pt in ActiveTrack.Points) pt.IsSelected = false;

            var indices = new List<int>();
            foreach (var pt in points)
            {
                pt.IsSelected = true;
                SelectedTrackPoints.Add(pt);
                indices.Add(pt.Index);
            }

            DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
            SplitTrackCommand.RaiseCanExecuteChanged();

            if (notifyMap)
            {
                SelectedTrackPointsChanged?.Invoke(this, indices.ToArray());
            }
        }

        public void OnTrackPointsMoved(string fileId, string trackId, string movesJson)
        {
            if (ActiveTrack == null || ActiveDocument == null) return;

            try
            {
                var movesData = JsonSerializer.Deserialize<List<MoveData>>(movesJson);
                if (movesData != null && movesData.Count > 0)
                {
                    var moves = movesData.Select(m => (m.index, m.oldLat, m.oldLon, m.newLat, m.newLon)).ToList();
                    var cmd = new MoveTrackPointsCommand(ActiveTrack, moves, () =>
                    {
                        ActiveDocument.MarkDirty();
                        UpdateProjectedWaypoints();
                        RequestMapRefresh();
                    });
                    UndoRedo.ExecuteCommand(cmd);
                    StatusMessage = $"Moved {moves.Count} track point(s).";
                }
            }
            catch { }
        }

        public void OnTrackPointInserted(string fileId, string trackId, int insertIndex, double lat, double lon, double? ele)
        {
            if (ActiveTrack == null || ActiveDocument == null) return;

            var newPt = new TrackPointModel
            {
                Index = insertIndex,
                Latitude = lat,
                Longitude = lon,
                Elevation = ele,
                IsSelected = true
            };

            var cmd = new InsertTrackPointCommand(ActiveTrack, insertIndex, newPt, () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Inserted new track point #{insertIndex + 1} at {lat:F5}, {lon:F5}";
        }

        public void OnTrackPointsDeletedFromMap(string fileId, string trackId, string indicesJson)
        {
            if (ActiveTrack == null || ActiveDocument == null) return;

            try
            {
                var indices = JsonSerializer.Deserialize<int[]>(indicesJson);
                if (indices != null && indices.Length > 0)
                {
                    var toDelete = indices
                        .Where(i => i >= 0 && i < ActiveTrack.Points.Count)
                        .Select(i => (i, ActiveTrack.Points[i].Clone()))
                        .ToList();

                    var cmd = new DeleteTrackPointsCommand(ActiveTrack, toDelete, () =>
                    {
                        ActiveDocument.MarkDirty();
                        SelectedTrackPoints.Clear();
                        SelectedTrackPointsChanged?.Invoke(this, Array.Empty<int>());
                        DeleteSelectedPointsCommand.RaiseCanExecuteChanged();
                        SplitTrackCommand.RaiseCanExecuteChanged();
                        UpdateProjectedWaypoints();
                        RequestMapRefresh();
                    });

                    UndoRedo.ExecuteCommand(cmd);
                    StatusMessage = $"Deleted {toDelete.Count} track point(s).";
                }
            }
            catch { }
        }

        public void CenterMapOnPoint(double lat, double lon)
        {
            CenterOnPointRequested?.Invoke(this, (lat, lon));
        }

        public void TriggerHoverScrub(double lat, double lon)
        {
            HoverScrubRequested?.Invoke(this, (lat, lon));
        }

        public void TriggerClearHoverScrub()
        {
            ClearHoverScrubRequested?.Invoke(this, EventArgs.Empty);
        }

        public void SelectProfilePoint(TrackPointModel point, bool zoomIfNeeded = false)
        {
            SelectedProfilePoint = point;
            ProfilePointSelected?.Invoke(this, (point, zoomIfNeeded));
            TriggerHoverScrub(point.Latitude, point.Longitude);
        }

        public void SelectProfilePointByCoordinates(double lat, double lon, bool zoomIfNeeded = false)
        {
            if (ActiveTrack == null || ActiveTrack.Points.Count == 0) return;

            TrackPointModel? bestPt = null;
            double minD2 = double.MaxValue;
            foreach (var p in ActiveTrack.Points)
            {
                double dLat = p.Latitude - lat;
                double dLon = p.Longitude - lon;
                double d2 = dLat * dLat + dLon * dLon;
                if (d2 < minD2)
                {
                    minD2 = d2;
                    bestPt = p;
                }
            }

            if (bestPt != null)
            {
                SelectedProfilePoint = bestPt;
                ProfilePointSelected?.Invoke(this, (bestPt, zoomIfNeeded));
            }
        }

        public void OnTrackHovered(double lat, double lon)
        {
            if (ActiveTrack == null || ActiveTrack.Points.Count == 0) return;
            SelectProfilePointByCoordinates(lat, lon, zoomIfNeeded: false);
        }

        public void ZoomToActiveTrack()
        {
            if (ActiveTrack == null || ActiveTrack.Points.Count == 0) return;

            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;

            foreach (var p in ActiveTrack.Points)
            {
                if (p.Latitude < minLat) minLat = p.Latitude;
                if (p.Latitude > maxLat) maxLat = p.Latitude;
                if (p.Longitude < minLon) minLon = p.Longitude;
                if (p.Longitude > maxLon) maxLon = p.Longitude;
            }

            ZoomToRequested?.Invoke(this, (minLon, minLat, maxLon, maxLat));
        }

        public void ZoomToAll()
        {
            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;

            foreach (var doc in OpenDocuments.Where(d => d.IsVisible))
            {
                foreach (var trk in doc.Tracks)
                {
                    foreach (var p in trk.Points)
                    {
                        if (p.Latitude < minLat) minLat = p.Latitude;
                        if (p.Latitude > maxLat) maxLat = p.Latitude;
                        if (p.Longitude < minLon) minLon = p.Longitude;
                        if (p.Longitude > maxLon) maxLon = p.Longitude;
                    }
                }
                foreach (var w in doc.Waypoints)
                {
                    if (w.Latitude < minLat) minLat = w.Latitude;
                    if (w.Latitude > maxLat) maxLat = w.Latitude;
                    if (w.Longitude < minLon) minLon = w.Longitude;
                    if (w.Longitude > maxLon) maxLon = w.Longitude;
                }
            }

            if (minLat < double.MaxValue)
            {
                ZoomToRequested?.Invoke(this, (minLon, minLat, maxLon, maxLat));
            }
        }

        public void UpdateProjectedWaypoints()
        {
            ProjectedWaypointMarkers.Clear();

            if (ActiveTrack == null || ActiveDocument == null) return;

            var markers = ElevationBufferService.FindNearbyWaypointsForElevationProfile(
                ActiveTrack,
                ActiveDocument.Waypoints,
                BufferDistanceMeters);

            foreach (var m in markers)
            {
                ProjectedWaypointMarkers.Add(m);
            }
        }

        public void RequestMapRefresh()
        {
            MapRefreshRequested?.Invoke(this, EventArgs.Empty);
        }

        private void SyncTrackEditingMap()
        {
            if (IsTrackEditingMode && ActiveTrack != null && ActiveDocument != null)
            {
                var ptsJson = JsonSerializer.Serialize(ActiveTrack.Points.Select(p => new { lat = p.Latitude, lon = p.Longitude, ele = p.Elevation }));
                TrackEditingStateChanged?.Invoke(this, (true, ActiveDocument.Id, ActiveTrack.Id, ptsJson));
            }
        }

        public (string TracksJson, string WaypointsJson) GenerateMapGeoJson()
        {
            var unselectedTrackFeatures = new List<object>();
            var selectedTrackFeatures = new List<object>();
            var waypointFeatures = new List<object>();

            foreach (var doc in OpenDocuments.Where(d => d.IsVisible))
            {
                foreach (var trk in doc.Tracks)
                {
                    var coords = trk.Points.Select(p => new double[] { p.Longitude, p.Latitude }).ToList();
                    bool isTrackSelected = (trk == ActiveTrack) || (IsTrackEditingMode && trk.IsEditing);

                    var feat = new
                    {
                        type = "Feature",
                        geometry = new
                        {
                            type = "LineString",
                            coordinates = coords
                        },
                        properties = new
                        {
                            fileId = doc.Id,
                            trackId = trk.Id,
                            name = trk.Name,
                            color = trk.Color,
                            isSelected = isTrackSelected
                        }
                    };

                    if (isTrackSelected)
                    {
                        selectedTrackFeatures.Add(feat);
                    }
                    else
                    {
                        unselectedTrackFeatures.Add(feat);
                    }
                }

                foreach (var w in doc.Waypoints)
                {
                    bool isWptSelected = !IsTrackEditingMode && (w == ActiveWaypoint);

                    waypointFeatures.Add(new
                    {
                        type = "Feature",
                        geometry = new
                        {
                            type = "Point",
                            coordinates = new double[] { w.Longitude, w.Latitude }
                        },
                        properties = new
                        {
                            fileId = doc.Id,
                            waypointId = w.Id,
                            name = w.Name,
                            symbol = w.Symbol,
                            color = doc.Color,
                            ele = w.ElevationInMeters ?? 0,
                            isSelected = isWptSelected
                        }
                    });
                }
            }

            var trackFeatures = new List<object>();
            trackFeatures.AddRange(unselectedTrackFeatures);
            trackFeatures.AddRange(selectedTrackFeatures); // Selected track rendered on top!

            var trkCollection = new { type = "FeatureCollection", features = trackFeatures };
            var wptCollection = new { type = "FeatureCollection", features = waypointFeatures };

            return (JsonSerializer.Serialize(trkCollection), JsonSerializer.Serialize(wptCollection));
        }

        private class MoveData
        {
            public int index { get; set; }
            public double oldLat { get; set; }
            public double oldLon { get; set; }
            public double newLat { get; set; }
            public double newLon { get; set; }
        }

        public Visibility SearchButtonVisibility => GeoNamesService.IsConfigured ? Visibility.Visible : Visibility.Collapsed;
        public void RefreshSearchButtonVisibility() => OnPropertyChanged(nameof(SearchButtonVisibility));

        public void CenterOnLocation(double lat, double lon)
        {
            CenterOnPointRequested?.Invoke(this, (lat, lon));
        }

        #region Application Updates

        private bool _isUpdateWindowOpen;
        public bool IsUpdateWindowOpen
        {
            get => _isUpdateWindowOpen;
            set
            {
                if (SetProperty(ref _isUpdateWindowOpen, value))
                {
                    OnPropertyChanged(nameof(UpdateWindowVisibility));
                }
            }
        }

        public Visibility UpdateWindowVisibility =>
            IsUpdateWindowOpen ? Visibility.Visible : Visibility.Collapsed;

        private SoftwareReleaseEntry? _availableRelease;
        public SoftwareReleaseEntry? AvailableRelease
        {
            get => _availableRelease;
            set
            {
                if (SetProperty(ref _availableRelease, value))
                {
                    StartUpdateCommand.RaiseCanExecuteChanged();
                }
            }
        }

        private string _updateCurrentVersion = "Unknown";
        public string UpdateCurrentVersion
        {
            get => _updateCurrentVersion;
            set
            {
                if (SetProperty(ref _updateCurrentVersion, value))
                {
                    OnPropertyChanged(nameof(ShowNewVersionComparison));
                    OnPropertyChanged(nameof(VersionComparisonVisibility));
                    OnPropertyChanged(nameof(CurrentVersionColumnSpan));
                }
            }
        }

        private string _updateNewVersion = string.Empty;
        public string UpdateNewVersion
        {
            get => _updateNewVersion;
            set
            {
                if (SetProperty(ref _updateNewVersion, value))
                {
                    OnPropertyChanged(nameof(ShowNewVersionComparison));
                    OnPropertyChanged(nameof(VersionComparisonVisibility));
                    OnPropertyChanged(nameof(CurrentVersionColumnSpan));
                }
            }
        }

        public bool ShowNewVersionComparison
        {
            get
            {
                if (string.IsNullOrWhiteSpace(UpdateNewVersion)) return false;
                if (string.Equals(UpdateNewVersion, "Unavailable", StringComparison.OrdinalIgnoreCase)) return false;
                if (string.Equals(UpdateNewVersion, "...", StringComparison.OrdinalIgnoreCase)) return false;
                if (string.Equals(UpdateNewVersion, "Latest", StringComparison.OrdinalIgnoreCase)) return false;
                if (string.IsNullOrWhiteSpace(UpdateCurrentVersion)) return false;

                var cur = UpdateCurrentVersion.Trim();
                var nw = UpdateNewVersion.Trim();

                if (string.Equals(cur, nw, StringComparison.OrdinalIgnoreCase)) return false;

                if (DateTime.TryParse(cur, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dtCur) &&
                    DateTime.TryParse(nw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dtNw) &&
                    dtCur == dtNw)
                {
                    return false;
                }

                return true;
            }
        }

        public Visibility VersionComparisonVisibility =>
            ShowNewVersionComparison ? Visibility.Visible : Visibility.Collapsed;

        public int CurrentVersionColumnSpan => ShowNewVersionComparison ? 1 : 3;

        private string _updateInstallerFileName = string.Empty;
        public string UpdateInstallerFileName
        {
            get => _updateInstallerFileName;
            set => SetProperty(ref _updateInstallerFileName, value);
        }

        private string _updateWindowTitle = "Pointed Waymarks Updates";
        public string UpdateWindowTitle
        {
            get => _updateWindowTitle;
            set => SetProperty(ref _updateWindowTitle, value);
        }

        private string _updateDismissButtonText = "Close";
        public string UpdateDismissButtonText
        {
            get => _updateDismissButtonText;
            set => SetProperty(ref _updateDismissButtonText, value);
        }

        private Visibility _updateButtonVisibility = Visibility.Visible;
        public Visibility UpdateButtonVisibility
        {
            get => _updateButtonVisibility;
            set => SetProperty(ref _updateButtonVisibility, value);
        }

        private Visibility _updateInstallerInfoVisibility = Visibility.Visible;
        public Visibility UpdateInstallerInfoVisibility
        {
            get => _updateInstallerInfoVisibility;
            set => SetProperty(ref _updateInstallerInfoVisibility, value);
        }

        private string _updateStatusMessage = "A newer version of Pointed Waymarks is available.";
        public string UpdateStatusMessage
        {
            get => _updateStatusMessage;
            set => SetProperty(ref _updateStatusMessage, value);
        }

        private string _updatePackageInstructionText = "Click 'Update Now' to download and run the installer.";
        public string UpdatePackageInstructionText
        {
            get => _updatePackageInstructionText;
            set => SetProperty(ref _updatePackageInstructionText, value);
        }

        private Visibility _updateSavedLocationVisibility = Visibility.Collapsed;
        public Visibility UpdateSavedLocationVisibility
        {
            get => _updateSavedLocationVisibility;
            set => SetProperty(ref _updateSavedLocationVisibility, value);
        }

        private string _updateDownloadedPath = string.Empty;
        public string UpdateDownloadedPath
        {
            get => _updateDownloadedPath;
            set => SetProperty(ref _updateDownloadedPath, value);
        }

        private bool _isDownloadingUpdate;
        public bool IsDownloadingUpdate
        {
            get => _isDownloadingUpdate;
            set
            {
                if (SetProperty(ref _isDownloadingUpdate, value))
                {
                    OnPropertyChanged(nameof(IsNotDownloadingUpdate));
                    OnPropertyChanged(nameof(DownloadSectionVisibility));
                    OnPropertyChanged(nameof(UpdateActionButtonText));
                    StartUpdateCommand.RaiseCanExecuteChanged();
                    CloseUpdateWindowCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool IsNotDownloadingUpdate => !IsDownloadingUpdate;

        public Visibility DownloadSectionVisibility => IsDownloadingUpdate ? Visibility.Visible : Visibility.Collapsed;

        private string _updateActionButtonText = "Download & Install Now";
        public string UpdateActionButtonText
        {
            get => IsDownloadingUpdate ? "Downloading..." : _updateActionButtonText;
            set => SetProperty(ref _updateActionButtonText, value);
        }

        private double _updateDownloadPercent;
        public double UpdateDownloadPercent
        {
            get => _updateDownloadPercent;
            set => SetProperty(ref _updateDownloadPercent, value);
        }

        private string _updateDownloadProgressText = "0%";
        public string UpdateDownloadProgressText
        {
            get => _updateDownloadProgressText;
            set => SetProperty(ref _updateDownloadProgressText, value);
        }

        private string _downloadOperationStatus = "Connecting...";
        public string DownloadOperationStatus
        {
            get => _downloadOperationStatus;
            set => SetProperty(ref _downloadOperationStatus, value);
        }

        private bool _isUpdateFailed;
        public bool IsUpdateFailed
        {
            get => _isUpdateFailed;
            set
            {
                if (SetProperty(ref _isUpdateFailed, value))
                {
                    OnPropertyChanged(nameof(UpdateErrorVisibility));
                }
            }
        }

        public Visibility UpdateErrorVisibility => _isUpdateFailed ? Visibility.Visible : Visibility.Collapsed;

        private string _updateErrorMessage = string.Empty;
        public string UpdateErrorMessage
        {
            get => _updateErrorMessage;
            set => SetProperty(ref _updateErrorMessage, value);
        }

        public async Task CheckForUpdatesAsync(bool silent = true)
        {
            try
            {
                if (!silent)
                {
                    UpdateWindowTitle = "Checking for Updates...";
                    UpdateStatusMessage = "Connecting to update server and checking installed version...";
                    UpdateCurrentVersion = "Checking...";
                    UpdateNewVersion = "...";
                    UpdateInstallerFileName = string.Empty;
                    UpdateInstallerInfoVisibility = Visibility.Collapsed;
                    UpdateButtonVisibility = Visibility.Collapsed;
                    UpdateSavedLocationVisibility = Visibility.Collapsed;
                    UpdateDismissButtonText = "Close";
                    IsUpdateFailed = false;
                    UpdateErrorMessage = string.Empty;
                    IsDownloadingUpdate = false;
                    IsUpdateWindowOpen = true;
                }

                var result = await AppUpdateService.CheckForUpdatesAsync();

                var probeSummary = result.ProbedDirectories.Count > 0
                    ? string.Join("; ", result.ProbedDirectories)
                    : "(none)";

                AvailableRelease = result.AvailableRelease;
                UpdateCurrentVersion = !string.IsNullOrEmpty(result.InstalledVersionString)
                    ? result.InstalledVersionString
                    : "Unversioned / Dev";
                UpdateNewVersion = result.AvailableRelease?.ApplicationVersion ?? "Unavailable";
                UpdateInstallerFileName = result.AvailableRelease?.InstallerFileName ?? string.Empty;
                IsUpdateFailed = false;
                UpdateErrorMessage = string.Empty;
                IsDownloadingUpdate = false;
                UpdateDownloadPercent = 0;
                UpdateDownloadProgressText = "0%";
                UpdateSavedLocationVisibility = Visibility.Collapsed;
                UpdateDownloadedPath = string.Empty;

                UpdatePackageInstructionText =
                    "When you click 'Update Now', the application will automatically download the installer, launch the setup wizard, and close this app so files update cleanly.";

                if (result is { HasUpdate: true, AvailableRelease: not null })
                {
                    UpdateWindowTitle = "Pointed Waymarks Update Available";
                    UpdateStatusMessage =
                        $"A newer version of Pointed Waymarks is available ({result.AvailableRelease.ApplicationVersion}).";
                    UpdateInstallerInfoVisibility = Visibility.Visible;
                    UpdateButtonVisibility = Visibility.Visible;
                    UpdateActionButtonText = "Download & Install Now";
                    UpdateDismissButtonText = "Later / Dismiss";

                    StartUpdateCommand.RaiseCanExecuteChanged();
                    CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                    IsUpdateWindowOpen = true;
                }
                else if (result.IsDevelopmentOrPortableMode)
                {
                    UpdateWindowTitle = "Pointed Waymarks Version Status";
                    UpdateStatusMessage =
                        $"No installed version marker ({result.SearchPattern}) was found in probed directories:\n{probeSummary}\n\n" +
                        (result.AvailableRelease != null
                            ? $"The latest online release is {result.AvailableRelease.ApplicationVersion}."
                            : "Could not find compatible releases in the online catalog.");

                    UpdateInstallerInfoVisibility = result.AvailableRelease != null ? Visibility.Visible : Visibility.Collapsed;
                    UpdateButtonVisibility = result.AvailableRelease != null ? Visibility.Visible : Visibility.Collapsed;
                    UpdateActionButtonText = "Download & Install Latest";
                    UpdateDismissButtonText = "Close";

                    StartUpdateCommand.RaiseCanExecuteChanged();
                    CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                    if (!silent)
                    {
                        IsUpdateWindowOpen = true;
                    }
                }
                else
                {
                    UpdateWindowTitle = "Pointed Waymarks is Up to Date";
                    UpdateStatusMessage = result.IsBrowser
                        ? result.Message ?? "Pointed Waymarks is running live in the browser."
                        : $"You are running the latest version of Pointed Waymarks ({result.InstalledVersionString}). No update is required.";
                    UpdateInstallerInfoVisibility = Visibility.Collapsed;
                    UpdateButtonVisibility = Visibility.Collapsed;
                    UpdateDismissButtonText = "Close";

                    CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                    if (!silent)
                    {
                        IsUpdateWindowOpen = true;
                    }
                }
            }
            catch (Exception ex)
            {
                var errMsg = $"Update check failed: {ex.Message}";
                UpdateWindowTitle = "Update Check Failed";
                UpdateStatusMessage = errMsg;
                UpdateCurrentVersion = UpdateCurrentVersion ?? "Unknown";
                UpdateNewVersion = "Unavailable";
                UpdateInstallerInfoVisibility = Visibility.Collapsed;
                UpdateButtonVisibility = Visibility.Collapsed;
                UpdateDismissButtonText = "Close";
                IsUpdateFailed = true;
                UpdateErrorMessage = ex.Message;

                if (!silent)
                {
                    IsUpdateWindowOpen = true;
                }
            }
        }

        public async Task StartUpdateAsync()
        {
            if (AvailableRelease == null || IsDownloadingUpdate) return;

            IsDownloadingUpdate = true;
            IsUpdateFailed = false;
            UpdateErrorMessage = string.Empty;
            UpdateDownloadPercent = 0;
            UpdateDownloadProgressText = "0%";
            UpdateSavedLocationVisibility = Visibility.Collapsed;
            DownloadOperationStatus = "Connecting to update server...";

            var progress = new Progress<(long bytesDownloaded, long totalBytes, double percent)>(p =>
            {
                UpdateDownloadPercent = Math.Round(p.percent, 1);
                if (p.totalBytes > 0)
                {
                    UpdateDownloadProgressText =
                        $"{p.bytesDownloaded / (1024.0 * 1024.0):F1} MB / {p.totalBytes / (1024.0 * 1024.0):F1} MB ({p.percent:F0}%)";
                }
                else
                {
                    UpdateDownloadProgressText = $"{p.bytesDownloaded / (1024.0 * 1024.0):F1} MB downloaded";
                }
            });

            try
            {
                await AppUpdateService.DownloadAndExecuteInstallerAsync(
                    AvailableRelease,
                    progress,
                    status => DownloadOperationStatus = status
                );
            }
            catch (Exception ex)
            {
                IsDownloadingUpdate = false;
                IsUpdateFailed = true;
                UpdateErrorMessage = ex.Message;
                UpdateActionButtonText = "Retry Download";
            }
        }

        #endregion

        protected bool SetProperty<T>(ref T storage, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(storage, value))
                return false;

            storage = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (propertyName != null)
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
