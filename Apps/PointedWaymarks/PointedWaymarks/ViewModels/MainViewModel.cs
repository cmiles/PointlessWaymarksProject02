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
        public RelayCommand AddWaypointCommand { get; }
        public RelayCommand DeleteActiveWaypointCommand { get; }
        public RelayCommand ZoomToActiveTrackCommand { get; }
        public RelayCommand ZoomToAllCommand { get; }
        public RelayCommand ToggleThemeCommand { get; }
        public RelayCommand ToggleLeftPanelCommand { get; }
        public RelayCommand ToggleRightPanelCommand { get; }
        public RelayCommand ToggleBottomPanelCommand { get; }
        public RelayCommand TogglePmTilesConfigCommand { get; }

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
                    }
                }
                OnPropertyChanged(nameof(HasNoOpenDocuments));
                RequestMapRefresh();
            };
        }

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TrackDocument.IsVisible) ||
                e.PropertyName == nameof(TrackDocument.Color))
            {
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
                    if (_activeDocument?.Tracks.Count > 0)
                    {
                        ActiveWaypoint = null;
                        ActiveTrack = _activeDocument.Tracks[0];
                    }
                    else if (_activeDocument?.Waypoints.Count > 0)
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

        public async Task LoadFromStreamAsync(Stream stream, string fileName)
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

                ZoomToActiveTrack();
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to parse {fileName}: {ex.Message}";
            }
        }

        public async Task LoadSampleTrackAsync()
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
                        await LoadFromStreamAsync(stream, "SampleGrandCanyon.gpx");
                        return;
                    }
                }

                // Fallback to direct file read if running in Photino desktop
                var localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "SampleGrandCanyon.gpx");
                if (File.Exists(localPath))
                {
                    using var stream = File.OpenRead(localPath);
                    await LoadFromStreamAsync(stream, "SampleGrandCanyon.gpx");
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
            if (ActiveTrack == null || ActiveDocument == null) return;

            var cmd = new ReverseTrackCommand(ActiveTrack, () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Reversed direction of '{ActiveTrack.Name}'.";
        }

        public void SimplifyActiveTrack()
        {
            if (ActiveTrack == null || ActiveTrack.Points.Count < 3 || ActiveDocument == null) return;

            int origCount = ActiveTrack.Points.Count;
            // Douglas-Peucker reduction with ~5m tolerance
            var simplified = DouglasPeucker(ActiveTrack.Points.ToList(), 0.00005);
            if (simplified.Count >= origCount)
            {
                StatusMessage = "Track is already maximally simplified.";
                return;
            }

            var removed = ActiveTrack.Points
                .Where(p => !simplified.Contains(p))
                .Select(p => (p.Index, p.Clone()))
                .ToList();

            var cmd = new DeleteTrackPointsCommand(ActiveTrack, removed, () =>
            {
                ActiveDocument.MarkDirty();
                UpdateProjectedWaypoints();
                SyncTrackEditingMap();
                RequestMapRefresh();
            });

            UndoRedo.ExecuteCommand(cmd);
            StatusMessage = $"Simplified track from {origCount} to {ActiveTrack.Points.Count} points.";
        }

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

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
