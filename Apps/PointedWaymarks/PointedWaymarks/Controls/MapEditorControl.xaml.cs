#nullable enable
using System;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using OpenSilver;
using PointedWaymarks.Models;
using PointedWaymarks.Services;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class MapEditorControl : UserControl
    {
        private object? _containerDiv;
        private bool _isMapReady;
        private MainViewModel? _viewModel;

        public MapEditorControl()
        {
            InitializeComponent();
            Loaded += MapEditorControl_Loaded;
            SizeChanged += MapEditorControl_SizeChanged;
            DataContextChanged += MapEditorControl_DataContextChanged;
        }

        private void MapEditorControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewModel != null)
            {
                UnsubscribeViewModel(_viewModel);
            }

            _viewModel = DataContext as MainViewModel;
            if (_viewModel != null)
            {
                SubscribeViewModel(_viewModel);
            }
        }

        private void SubscribeViewModel(MainViewModel vm)
        {
            vm.PropertyChanged += Vm_PropertyChanged;
            vm.MapRefreshRequested += Vm_MapRefreshRequested;
            vm.ZoomToRequested += Vm_ZoomToRequested;
            vm.CenterOnPointRequested += Vm_CenterOnPointRequested;
            vm.TrackEditingStateChanged += Vm_TrackEditingStateChanged;
            vm.SelectedTrackPointsChanged += Vm_SelectedTrackPointsChanged;
            vm.HoverScrubRequested += Vm_HoverScrubRequested;
            vm.ClearHoverScrubRequested += Vm_ClearHoverScrubRequested;
            vm.ProfilePointSelected += Vm_ProfilePointSelected;
            vm.LayerOptions.LayerSettingsChanged += LayerOptions_LayerSettingsChanged;
        }

        private void UnsubscribeViewModel(MainViewModel vm)
        {
            vm.PropertyChanged -= Vm_PropertyChanged;
            vm.MapRefreshRequested -= Vm_MapRefreshRequested;
            vm.ZoomToRequested -= Vm_ZoomToRequested;
            vm.CenterOnPointRequested -= Vm_CenterOnPointRequested;
            vm.TrackEditingStateChanged -= Vm_TrackEditingStateChanged;
            vm.SelectedTrackPointsChanged -= Vm_SelectedTrackPointsChanged;
            vm.HoverScrubRequested -= Vm_HoverScrubRequested;
            vm.ClearHoverScrubRequested -= Vm_ClearHoverScrubRequested;
            vm.ProfilePointSelected -= Vm_ProfilePointSelected;
            vm.LayerOptions.LayerSettingsChanged -= LayerOptions_LayerSettingsChanged;
        }

        private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (!_isMapReady || _viewModel == null) return;

            if (e.PropertyName == nameof(MainViewModel.IsBoxSelectMode))
            {
                try
                {
                    Interop.ExecuteJavaScriptVoid(@"
                        if (window.PointedWaymarksMap && window.PointedWaymarksMap.setBoxSelectMode) {
                            window.PointedWaymarksMap.setBoxSelectMode($0);
                        }
                    ", _viewModel.IsBoxSelectMode);
                }
                catch { }
            }
            else if (e.PropertyName == nameof(MainViewModel.IsAddWaypointMode))
            {
                try
                {
                    Interop.ExecuteJavaScriptVoid(@"
                        if (window.PointedWaymarksMap && window.PointedWaymarksMap.setAddWaypointMode) {
                            window.PointedWaymarksMap.setAddWaypointMode($0);
                        }
                    ", _viewModel.IsAddWaypointMode);
                }
                catch { }
            }
        }

        private void MapEditorControl_Loaded(object sender, RoutedEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine("[MapEditorControl] Loaded started");
            if (_containerDiv == null)
            {
                InitializeMapContainer();
            }
        }

        private void MapEditorControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isMapReady)
            {
                try
                {
                    Interop.ExecuteJavaScriptVoid("if (window.PointedWaymarksMap && window.PointedWaymarksMap.resize) window.PointedWaymarksMap.resize();");
                }
                catch { }
            }
        }

        private void InitializeMapContainer()
        {
            if (_isMapReady) return;

            try
            {
                var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] InitializeMapContainer started\n");
            }
            catch { }
            System.Diagnostics.Debug.WriteLine("[MapEditorControl] InitializeMapContainer started");

            object borderDom = Interop.GetDiv(MapHost);
            if (borderDom == null)
            {
                System.Diagnostics.Debug.WriteLine("[MapEditorControl] borderDom is null, deferring via Dispatcher");
                Dispatcher.BeginInvoke(InitializeMapContainer);
                return;
            }

            try
            {
                var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] borderDom obtained successfully\n");
            }
            catch { }
            System.Diagnostics.Debug.WriteLine("[MapEditorControl] borderDom obtained successfully!");
            try
            {
                _containerDiv = Interop.ExecuteJavaScript(@"
                    (function() {
                        var d = document.createElement('div');
                        d.style.width = '100%';
                        d.style.height = '100%';
                        d.style.position = 'relative';
                        d.style.overflow = 'hidden';
                        return d;
                    })()
                ");
                System.Diagnostics.Debug.WriteLine($"[MapEditorControl] _containerDiv created: {(_containerDiv != null)}");

                if (_containerDiv != null)
                {
                    Interop.ExecuteJavaScriptVoid(@"
                        (function(parent, child) {
                            if (parent && child) {
                                parent.innerHTML = '';
                                parent.appendChild(child);
                            }
                        })($0, $1);
                    ", borderDom, _containerDiv);

                    // Callbacks for JS to C#
                    Action<double, double> onMoved = (lat, lon) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnMapPointerMoved(lat, lon));
                    };

                    Action<string, string> onTrackClicked = (fileId, trkId) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackClicked(fileId, trkId));
                    };

                    Action<string, string> onWptClicked = (fileId, wptId) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnWaypointClicked(fileId, wptId));
                    };

                    Action<string, string, double, double> onWptMoved = (fileId, wptId, newLat, newLon) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnWaypointMoved(fileId, wptId, newLat, newLon));
                    };

                    Action<double, double> onAddWpt = (lat, lon) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.AddWaypointAtCoordinate(lat, lon));
                    };

                    Action<string, string, string> onPtsSelected = (fileId, trkId, indicesJson) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackPointsSelected(fileId, trkId, indicesJson));
                    };

                    Action<string, string, string> onPtsMoved = (fileId, trkId, movesJson) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackPointsMoved(fileId, trkId, movesJson));
                    };

                    Action<string, string, int, double, double, double> onPtInserted = (fileId, trkId, idx, lat, lon, ele) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackPointInserted(fileId, trkId, idx, lat, lon, ele));
                    };

                    Action<string, string, string> onPtsDeleted = (fileId, trkId, indicesJson) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackPointsDeletedFromMap(fileId, trkId, indicesJson));
                    };

                    var savedView = AppSettingsService.LoadMapViewState();
                    bool hasSavedView = savedView != null;
                    double initLat = savedView?.Lat ?? 36.0535;
                    double initLon = savedView?.Lon ?? -112.1432;
                    double initZoom = savedView?.Zoom ?? 13.0;
                    string initBaseLayer = _viewModel?.LayerOptions.SelectedBaseLayer ?? AppSettingsService.LoadBaseLayer();

                    Action<double, double, double> onCameraChanged = (lat, lon, zoom) =>
                    {
                        AppSettingsService.SaveMapViewState(lat, lon, zoom);
                    };

                    Action onReady = () =>
                    {
                        try
                        {
                            var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] onReady callback fired!\n");
                        }
                        catch { }
                        System.Diagnostics.Debug.WriteLine("[MapEditorControl] onReady callback fired!");
                        _isMapReady = true;

                        var maptilerKey = AppSettingsService.LoadMapTilerApiKey();
                        if (!string.IsNullOrEmpty(maptilerKey))
                        {
                            try
                            {
                                Interop.ExecuteJavaScriptVoid(@"
                                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setMapTilerApiKey) {
                                        window.PointedWaymarksMap.setMapTilerApiKey($0);
                                    }
                                ", maptilerKey);
                            }
                            catch { }
                        }

                        Dispatcher.BeginInvoke(() =>
                        {
                            UpdateMapData();
                            if (!hasSavedView)
                            {
                                _viewModel?.ZoomToActiveTrack();
                            }
                        });
                    };

                    Action<string> onJsLog = msg =>
                    {
                        try
                        {
                            var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] [JS] {msg}\n");
                        }
                        catch { }
                        Console.WriteLine($"[MapEditorControl][JS] {msg}");
                        System.Diagnostics.Debug.WriteLine($"[MapEditorControl][JS] {msg}");
                    };

                    Action onUndoReq = () => Dispatcher.BeginInvoke(() =>
                    {
                        if (_viewModel?.UndoCommand.CanExecute(null) == true)
                            _viewModel.UndoCommand.Execute(null);
                    });

                    Action onRedoReq = () => Dispatcher.BeginInvoke(() =>
                    {
                        if (_viewModel?.RedoCommand.CanExecute(null) == true)
                            _viewModel.RedoCommand.Execute(null);
                    });

                    Action<double, double> onTrackHovered = (lat, lon) =>
                    {
                        Dispatcher.BeginInvoke(() => _viewModel?.OnTrackHovered(lat, lon));
                    };

                    string initScript = @"
                        (function(container, onReadyCb, onMovedCb, onTrackCb, onWptCb, onWptMoveCb, onAddWptCb, onPtsSelCb, onPtsMoveCb, onPtInsCb, onPtsDelCb, onUndoCb, onRedoCb, onTrackHoverCb, onLogCb, onCameraChangedCb, initLat, initLon, initZoom, initBaseLayer) {
                            function tryInit(attempts) {
                                attempts = attempts || 0;
                                if (attempts === 0 || attempts % 20 === 0) {
                                    try { onLogCb('tryInit attempt ' + attempts + ', maplibregl defined: ' + (typeof window.maplibregl !== 'undefined') + ', PointedWaymarksMap defined: ' + (typeof window.PointedWaymarksMap !== 'undefined')); } catch(e){}
                                }
                                if (typeof window.PointedWaymarksMap === 'undefined' || typeof window.maplibregl === 'undefined') {
                                    setTimeout(function() { tryInit(attempts + 1); }, 50);
                                    return;
                                }

                                try {
                                    window.PointedWaymarksMap.init(container, {
                                        lat: initLat,
                                        lon: initLon,
                                        zoom: initZoom,
                                        baseLayer: initBaseLayer
                                    }, {
                                        onLog: onLogCb,
                                        onMapReady: function() {
                                            onReadyCb();
                                        },
                                        onMapCameraChanged: onCameraChangedCb,
                                        onMapPointerMoved: onMovedCb,
                                        onTrackClicked: onTrackCb,
                                        onTrackHovered: onTrackHoverCb,
                                        onWaypointClicked: onWptCb,
                                        onWaypointMoved: onWptMoveCb,
                                        onAddWaypointRequested: onAddWptCb,
                                        onTrackPointsSelected: onPtsSelCb,
                                        onTrackPointsMoved: onPtsMoveCb,
                                        onTrackPointInserted: onPtInsCb,
                                        onTrackPointsDeleted: onPtsDelCb,
                                        onUndoRequested: onUndoCb,
                                        onRedoRequested: onRedoCb
                                    });
                                } catch (err) {
                                    onLogCb('PointedWaymarksMap.init THREW: ' + err + ' at ' + (err.stack || ''));
                                }
                            }
                            tryInit(0);
                        })($0, $1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19);
                    ";

                    Interop.ExecuteJavaScriptVoid(initScript,
                        _containerDiv, onReady, onMoved, onTrackClicked, onWptClicked, onWptMoved,
                        onAddWpt, onPtsSelected, onPtsMoved, onPtInserted, onPtsDeleted, onUndoReq, onRedoReq, onTrackHovered, onJsLog,
                        onCameraChanged, initLat, initLon, initZoom, initBaseLayer);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapEditorControl] Init error: {ex.Message}");
            }
        }

        private void UpdateMapData()
        {
            if (!_isMapReady || _viewModel == null) return;

            try
            {
                var (tracksJson, waypointsJson) = _viewModel.GenerateMapGeoJson();
                try
                {
                    var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
                    System.IO.File.AppendAllText(logPath, $"[{DateTime.Now}] UpdateMapData called: tracks len={tracksJson?.Length}, waypoints len={waypointsJson?.Length}\n");
                }
                catch { }

                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setMapData) {
                        window.PointedWaymarksMap.setMapData($0, $1);
                    }
                ", tracksJson, waypointsJson);

                SyncBaseLayerAndOverlays();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapEditorControl] Update error: {ex.Message}");
            }
        }

        private void SyncBaseLayerAndOverlays()
        {
            if (!_isMapReady || _viewModel == null) return;
            try
            {
                var baseLayer = _viewModel.LayerOptions.SelectedBaseLayer;
                var styleFile = OfflineDataService.SelectedStyleFile;
                var padus = _viewModel.LayerOptions.IsPadUsEnabled;
                var terrain = true; // Always true per requirement

                string? pmtilesJson = null;
                if (OfflineDataService.IsPmTilesSupported)
                {
                    try
                    {
                        var payload = OfflineDataService.GetPmTilesConfigPayload();
                        pmtilesJson = JsonSerializer.Serialize(payload);
                    }
                    catch { }
                }

                Interop.ExecuteJavaScriptVoid(@"
                    (function(baseLayer, styleFile, padus, terrain, pmtilesJson) {
                        if (!window.PointedWaymarksMap) return;
                        if (pmtilesJson && window.PointedWaymarksMap.setPmTilesLayers) {
                            try {
                                window.PointedWaymarksMap.setPmTilesLayers(JSON.parse(pmtilesJson));
                            } catch (e) { }
                        }
                        if (window.PointedWaymarksMap.setBaseLayer) {
                            window.PointedWaymarksMap.setBaseLayer(baseLayer, styleFile, null);
                        }
                        if (window.PointedWaymarksMap.setPadUsVisible) {
                            window.PointedWaymarksMap.setPadUsVisible(padus);
                        }
                        if (window.PointedWaymarksMap.set3dTerrain) {
                            window.PointedWaymarksMap.set3dTerrain(terrain);
                        }
                    })($0, $1, $2, $3, $4);
                ", baseLayer, styleFile, padus, terrain, pmtilesJson);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MapEditorControl] SyncBaseLayer error: {ex.Message}");
            }
        }

        private void LayerOptions_LayerSettingsChanged(object? sender, EventArgs e)
        {
            SyncBaseLayerAndOverlays();
        }

        private void Vm_MapRefreshRequested(object? sender, EventArgs e)
        {
            UpdateMapData();
        }

        private void Vm_ZoomToRequested(object? sender, (double MinLon, double MinLat, double MaxLon, double MaxLat) b)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.zoomTo) {
                        window.PointedWaymarksMap.zoomTo($0, $1, $2, $3, 60);
                    }
                ", b.MinLon, b.MinLat, b.MaxLon, b.MaxLat);
            }
            catch { }
        }

        private void Vm_CenterOnPointRequested(object? sender, (double Lat, double Lon) pt)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.centerOnPoint) {
                        window.PointedWaymarksMap.centerOnPoint($0, $1);
                    }
                ", pt.Lon, pt.Lat);
            }
            catch { }
        }

        private void Vm_TrackEditingStateChanged(object? sender, (bool Enabled, string FileId, string TrackId, string PointsJson) state)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setTrackEditingMode) {
                        window.PointedWaymarksMap.setTrackEditingMode($0, $1, $2, $3);
                    }
                ", state.Enabled, state.FileId, state.TrackId, state.PointsJson);
            }
            catch { }
        }

        private void Vm_SelectedTrackPointsChanged(object? sender, int[] indices)
        {
            if (!_isMapReady) return;
            try
            {
                string json = JsonSerializer.Serialize(indices);
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setSelectedTrackPoints) {
                        window.PointedWaymarksMap.setSelectedTrackPoints(JSON.parse($0));
                    }
                ", json);
            }
            catch { }
        }

        private void Vm_HoverScrubRequested(object? sender, (double Lat, double Lon) pt)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.setHoverScrubPoint) {
                        window.PointedWaymarksMap.setHoverScrubPoint($0, $1);
                    }
                ", pt.Lat, pt.Lon);
            }
            catch { }
        }

        private void Vm_ClearHoverScrubRequested(object? sender, EventArgs e)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.clearHoverScrubPoint) {
                        window.PointedWaymarksMap.clearHoverScrubPoint();
                    }
                ");
            }
            catch { }
        }

        private void Vm_ProfilePointSelected(object? sender, (TrackPointModel Point, bool ZoomIfNeeded) e)
        {
            if (!_isMapReady) return;
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (window.PointedWaymarksMap && window.PointedWaymarksMap.showProfilePosition) {
                        window.PointedWaymarksMap.showProfilePosition($0, $1, $2);
                    }
                ", e.Point.Latitude, e.Point.Longitude, e.ZoomIfNeeded);
            }
            catch { }
        }
    }
}
