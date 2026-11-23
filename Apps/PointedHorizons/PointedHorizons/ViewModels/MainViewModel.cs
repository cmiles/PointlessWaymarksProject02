using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using PointedHorizons.Models;
using PointedHorizons.Services;

namespace PointedHorizons.ViewModels;

public record LocationPreset(string Name, double Lat, double Lon, double Bearing, double Fov, string Description);

public class MainViewModel : INotifyPropertyChanged
{
    private double _latitude = 32.10646; // Rincon Mountains / Tucson East (matches PeakFinder screenshot)
    private double _longitude = -110.60845;
    private double _observerElevationM = 1064.0;
    private double _azimuth = 83.5; // Looking East across the Rincon ridges
    private double _fieldOfView = 54.3924; // 35mm full-frame focal length (~54.4° FOV)
    private bool _isMetric = false; // Feet by default
    private bool _isDarkTheme = false;
    private bool _isBusy;
    private string _statusMessage = "Ready. Click on the map or drag the arrow to compute horizon.";
    private string _locationPresetName = "Tucson East (Rincon Ridges), AZ";
    private string _currentSceneJson = string.Empty;
    private HorizonSceneData? _currentSceneData;
    private CancellationTokenSource? _debounceCts;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? HorizonUpdated;
    public event Action<double?, double?>? ViewParametersChanged;
    public event Action<double, double, bool>? MapLocationRequested;
    public event Action<double>? MapDirectionRequested;
    public event Action<double>? MapFovRequested;
    public event Action<double, double, double, double, double>? FarthestVisibleLineCalculated;
    public event Action? FarthestVisibleLineCleared;

    private CancellationTokenSource? _farthestFeatureCts;

    public MainViewModel()
    {
        CloseUpdateWindowCommand = new RelayCommand(() =>
        {
            if (!IsDownloadingUpdate)
            {
                IsUpdateWindowOpen = false;
            }
        });
        StartUpdateCommand = new RelayCommand(() => _ = StartUpdateAsync());
        CheckForUpdatesManualCommand = new RelayCommand(() => _ = CheckForUpdatesAsync(silent: false));

        _isDarkTheme = ThemeManager.Current.IsDark;
        ThemeManager.Current.ThemeChanged += (_, _) =>
        {
            if (_isDarkTheme != ThemeManager.Current.IsDark)
            {
                _isDarkTheme = ThemeManager.Current.IsDark;
                OnPropertyChanged(nameof(IsDarkTheme));
                UpdateSceneJson();
            }
        };
    }

    public List<LocationPreset> Presets { get; } =
    [
        new("Tucson East (Rincon Ridges), AZ", 32.10646, -110.60845, 83.5, 54.3924,
            "East-facing panorama towards the Rincon Mountains and Mica Mountain as seen in PeakFinder"),
        new("Mount Lemmon, AZ", 32.4431, -110.7884, 270.0, 90.0,
            "Spectacular ridge view over Santa Catalina peaks and Tucson basin"),
        new("Mount Rainier (Paradise), WA", 46.7865, -121.7350, 350.0, 90.0,
            "Iconic alpine skyline gazing north towards Mount Rainier and glaciers"),
        new("Grand Canyon (Mather Point), AZ", 36.0617, -112.1077, 345.0, 90.0,
            "Expansive canyon rim panoramas across Bright Angel and North Rim"),
        new("Pikes Peak, CO", 38.8405, -105.0442, 280.0, 90.0,
            "Front Range high country looking west towards the Sawatch Range"),
        new("Yosemite (Glacier Point), CA", 37.7275, -119.5742, 70.0, 90.0,
            "Granite domes, Half Dome, and high Sierra peaks"),
        new("Mount Washington, NH", 44.2705, -71.3033, 260.0, 90.0,
            "Highest peak in the Northeast; panoramic vistas across the Presidential Range, New Hampshire")
    ];

    public double Latitude
    {
        get => _latitude;
        set
        {
            if (Math.Abs(_latitude - value) > 1e-6)
            {
                _latitude = Math.Clamp(value, 24.0, 50.5);
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoordinatesDisplay));
                ScheduleHorizonGeneration();
                ScheduleFarthestVisibleFeatureCalculation();
            }
        }
    }

    public double Longitude
    {
        get => _longitude;
        set
        {
            if (Math.Abs(_longitude - value) > 1e-6)
            {
                _longitude = Math.Clamp(value, -126.0, -66.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoordinatesDisplay));
                ScheduleHorizonGeneration();
                ScheduleFarthestVisibleFeatureCalculation();
            }
        }
    }

    public double ObserverElevationM
    {
        get => _observerElevationM;
        set
        {
            if (Math.Abs(_observerElevationM - value) > 0.1)
            {
                _observerElevationM = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ObserverElevationDisplay));
            }
        }
    }

    public string ObserverElevationDisplay => IsMetric
        ? $"{Math.Round(ObserverElevationM):N0} m"
        : $"{Math.Round(ObserverElevationM * 3.28084):N0} ft";

    public string CoordinatesDisplay =>
        $"{Math.Abs(Latitude):F4}° {(Latitude >= 0 ? "N" : "S")}, {Math.Abs(Longitude):F4}° {(Longitude >= 0 ? "E" : "W")}";

    public double Azimuth
    {
        get => _azimuth;
        set
        {
            var normalized = (value % 360 + 360) % 360;
            if (Math.Abs(_azimuth - normalized) > 0.1)
            {
                _azimuth = Math.Round(normalized, 1);
                OnPropertyChanged();
                OnPropertyChanged(nameof(AzimuthDisplay));
                MapDirectionRequested?.Invoke(_azimuth);
                ViewParametersChanged?.Invoke(_azimuth, null);
                ScheduleFarthestVisibleFeatureCalculation();
            }
        }
    }

    public string AzimuthDisplay => $"{Math.Round(Azimuth)}° {GetCardinal(Azimuth)}";

    public double FieldOfView
    {
        get => _fieldOfView;
        set
        {
            var clamped = Math.Clamp(value, 3.0, 160.0);
            if (Math.Abs(_fieldOfView - clamped) > 0.01)
            {
                _fieldOfView = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FieldOfViewDisplay));
                OnPropertyChanged(nameof(FocalLength));
                OnPropertyChanged(nameof(FocalLengthDisplay));
                MapFovRequested?.Invoke(_fieldOfView);
                ViewParametersChanged?.Invoke(null, _fieldOfView);
            }
        }
    }

    public string FieldOfViewDisplay => $"{Math.Round(FieldOfView)}°";

    public double FocalLength => FieldOfViewToFocalLength(_fieldOfView);

    public string FocalLengthDisplay => $"{Math.Round(FocalLength)} mm";

    public static double FocalLengthToFieldOfView(double focalLengthMm)
    {
        // 35mm full frame sensor width is 36mm.
        // HFOV = 2 * atan((36 / 2) / f) = 2 * atan(18 / f)
        var clampedFl = Math.Max(1.0, focalLengthMm);
        return 2.0 * Math.Atan(18.0 / clampedFl) * (180.0 / Math.PI);
    }

    public static double FieldOfViewToFocalLength(double fovDeg)
    {
        // f = 18 / tan(fov * pi / 360)
        var clampedFov = Math.Clamp(fovDeg, 1.0, 175.0);
        var halfAngleRad = (clampedFov * Math.PI) / 360.0;
        return 18.0 / Math.Tan(halfAngleRad);
    }

    public void SetFocalLength(double focalLengthMm)
    {
        FieldOfView = FocalLengthToFieldOfView(focalLengthMm);
    }

    public bool IsMetric
    {
        get => _isMetric;
        set
        {
            if (_isMetric != value)
            {
                _isMetric = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ObserverElevationDisplay));
                UpdateSceneJson();
            }
        }
    }

    public bool IsDarkTheme
    {
        get => ThemeManager.Current.IsDark;
        set
        {
            if (ThemeManager.Current.IsDark != value)
            {
                _isDarkTheme = value;
                ThemeManager.Current.Mode = value ? AppThemeMode.Dark : AppThemeMode.Light;
                OnPropertyChanged();
                UpdateSceneJson();
            }
        }
    }

    private static readonly System.Windows.Media.SolidColorBrush BrushSky =
        new(System.Windows.Media.Color.FromArgb(255, 56, 189, 248));

    private static readonly System.Windows.Media.SolidColorBrush BrushAmber =
        new(System.Windows.Media.Color.FromArgb(255, 245, 158, 11));

    public System.Windows.Media.SolidColorBrush StatusIndicatorBrush => IsBusy ? BrushAmber : BrushSky;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy != value)
            {
                _isBusy = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusIndicatorBrush));
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (_statusMessage != value)
            {
                _statusMessage = value;
                OnPropertyChanged();
            }
        }
    }

    public string LocationPresetName
    {
        get => _locationPresetName;
        set
        {
            if (_locationPresetName != value)
            {
                _locationPresetName = value;
                OnPropertyChanged();
            }
        }
    }

    public HorizonSceneData? CurrentSceneData
    {
        get => _currentSceneData;
        private set
        {
            _currentSceneData = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PeaksCountDisplay));
            OnPropertyChanged(nameof(TilesSummary));
        }
    }

    public string CurrentSceneJson
    {
        get => _currentSceneJson;
        private set
        {
            _currentSceneJson = value;
            OnPropertyChanged();
            HorizonUpdated?.Invoke();
        }
    }

    public string PeaksCountDisplay => CurrentSceneData != null
        ? $"{CurrentSceneData.Peaks.Count} peaks identified"
        : "No peaks";

    public string TilesSummary => CurrentSceneData is { TileKeysUsed.Count: > 0 }
        ? $"DEM Tiles: {string.Join(", ", CurrentSceneData.TileKeysUsed)} ({CurrentSceneData.CalculationTimeMs:F0} ms)"
        : string.Empty;

    // --- Celestial (Sun & Moon) Properties ---
    private string _topographicSunriseDisplay = "—";

    public string TopographicSunriseDisplay
    {
        get => _topographicSunriseDisplay;
        private set
        {
            _topographicSunriseDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _topographicSunsetDisplay = "—";

    public string TopographicSunsetDisplay
    {
        get => _topographicSunsetDisplay;
        private set
        {
            _topographicSunsetDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _topographicMoonriseDisplay = "—";

    public string TopographicMoonriseDisplay
    {
        get => _topographicMoonriseDisplay;
        private set
        {
            _topographicMoonriseDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _topographicMoonsetDisplay = "—";

    public string TopographicMoonsetDisplay
    {
        get => _topographicMoonsetDisplay;
        private set
        {
            _topographicMoonsetDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _astronomicalSunTimesDisplay = string.Empty;

    public string AstronomicalSunTimesDisplay
    {
        get => _astronomicalSunTimesDisplay;
        private set
        {
            _astronomicalSunTimesDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _topographicDaylightDurationDisplay = string.Empty;

    public string TopographicDaylightDurationDisplay
    {
        get => _topographicDaylightDurationDisplay;
        private set
        {
            _topographicDaylightDurationDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _moonPhaseDisplay = "—";

    public string MoonPhaseDisplay
    {
        get => _moonPhaseDisplay;
        private set
        {
            _moonPhaseDisplay = value;
            OnPropertyChanged();
        }
    }

    private string _celestialDateDisplay = string.Empty;

    public string CelestialDateDisplay
    {
        get => _celestialDateDisplay;
        private set
        {
            _celestialDateDisplay = value;
            OnPropertyChanged();
        }
    }

    public void UpdateLocationFromMap(double lat, double lon)
    {
        _locationPresetName = "Custom Location";
        OnPropertyChanged(nameof(LocationPresetName));
        _latitude = Math.Clamp(lat, -90.0, 90.0);
        _longitude = Math.Clamp(lon, -180.0, 180.0);
        OnPropertyChanged(nameof(Latitude));
        OnPropertyChanged(nameof(Longitude));
        OnPropertyChanged(nameof(CoordinatesDisplay));
        ScheduleHorizonGeneration();
        ScheduleFarthestVisibleFeatureCalculation();
    }

    public void SetLocation(double lat, double lon, string locationName = "Current Location", bool panMap = true)
    {
        _locationPresetName = locationName;
        OnPropertyChanged(nameof(LocationPresetName));

        _latitude = Math.Clamp(lat, -90.0, 90.0);
        _longitude = Math.Clamp(lon, -180.0, 180.0);
        OnPropertyChanged(nameof(Latitude));
        OnPropertyChanged(nameof(Longitude));
        OnPropertyChanged(nameof(CoordinatesDisplay));

        MapLocationRequested?.Invoke(_latitude, _longitude, panMap);

        ScheduleHorizonGeneration(immediate: true);
        ScheduleFarthestVisibleFeatureCalculation();
    }

    public void UpdateDirectionFromMap(double bearing)
    {
        var normalized = (bearing % 360 + 360) % 360;
        if (Math.Abs(_azimuth - normalized) > 0.1)
        {
            _azimuth = Math.Round(normalized, 1);
            OnPropertyChanged(nameof(Azimuth));
            OnPropertyChanged(nameof(AzimuthDisplay));
            ViewParametersChanged?.Invoke(_azimuth, null);
            ScheduleFarthestVisibleFeatureCalculation();
        }
    }

    public void SetAzimuthFromView(double bearing)
    {
        var normalized = (bearing % 360 + 360) % 360;
        if (Math.Abs(_azimuth - normalized) > 0.1)
        {
            _azimuth = Math.Round(normalized, 1);
            OnPropertyChanged(nameof(Azimuth));
            OnPropertyChanged(nameof(AzimuthDisplay));
            MapDirectionRequested?.Invoke(_azimuth);
            ScheduleFarthestVisibleFeatureCalculation();
        }
    }

    public void SetFovFromView(double fov)
    {
        var clamped = Math.Clamp(fov, 3.0, 160.0);
        if (Math.Abs(_fieldOfView - clamped) > 0.01)
        {
            _fieldOfView = clamped;
            OnPropertyChanged(nameof(FieldOfView));
            OnPropertyChanged(nameof(FieldOfViewDisplay));
            OnPropertyChanged(nameof(FocalLength));
            OnPropertyChanged(nameof(FocalLengthDisplay));
            MapFovRequested?.Invoke(_fieldOfView);
        }
    }

    public void SetQuickAzimuth(double bearing)
    {
        Azimuth = bearing;
    }

    public void ApplyPreset(LocationPreset preset)
    {
        _locationPresetName = preset.Name;
        OnPropertyChanged(nameof(LocationPresetName));

        _latitude = preset.Lat;
        _longitude = preset.Lon;
        _azimuth = preset.Bearing;
        _fieldOfView = preset.Fov;

        OnPropertyChanged(nameof(Latitude));
        OnPropertyChanged(nameof(Longitude));
        OnPropertyChanged(nameof(CoordinatesDisplay));
        OnPropertyChanged(nameof(Azimuth));
        OnPropertyChanged(nameof(AzimuthDisplay));
        OnPropertyChanged(nameof(FieldOfView));
        OnPropertyChanged(nameof(FieldOfViewDisplay));
        OnPropertyChanged(nameof(FocalLength));
        OnPropertyChanged(nameof(FocalLengthDisplay));

        MapLocationRequested?.Invoke(_latitude, _longitude, true);
        MapDirectionRequested?.Invoke(_azimuth);
        MapFovRequested?.Invoke(_fieldOfView);

        ScheduleHorizonGeneration(immediate: true);
        ScheduleFarthestVisibleFeatureCalculation();
    }

    public void ScheduleFarthestVisibleFeatureCalculation()
    {
        _farthestFeatureCts?.Cancel();
        _farthestFeatureCts = new CancellationTokenSource();
        var token = _farthestFeatureCts.Token;

        // Immediately notify UI and map to remove the solid line
        FarthestVisibleLineCleared?.Invoke();

        Task.Run(async () =>
        {
            try
            {
                // Wait for direction to settle
                await Task.Delay(350, token);
                if (token.IsCancellationRequested) return;

                var lat = Latitude;
                var lon = Longitude;
                var az = Azimuth;
                var eyeElev = ObserverElevationM > 0 ? ObserverElevationM + 2.0 : 1000.0;
                const double maxSightKm = 300.0;

                // 1. Get tile keys along the ray from 0 to 300 km
                var neededKeys = DemService.GetTileKeysAlongRay(lat, lon, az, maxSightKm);

                // 2. Preload needed DEM tiles
                foreach (var key in neededKeys)
                {
                    if (token.IsCancellationRequested) return;
                    if (!DemService.IsTileLoaded(key))
                    {
                        await DemService.GetOrLoadTileAsync(key);
                    }
                }

                if (token.IsCancellationRequested) return;

                // Ensure observer elevation is accurate if DEM tile is loaded
                var groundElev = DemService.GetElevation(lat, lon);
                if (groundElev is > 0)
                {
                    eyeElev = groundElev.Value + 2.0;
                }

                // 3. Find the farthest visible land feature along the direction of view line
                var result = HorizonRayTracer.FindFarthestVisibleLandFeature(lat, lon, eyeElev, az, maxSightKm);

                if (token.IsCancellationRequested) return;

                RunOnUIThread(() =>
                {
                    if (!token.IsCancellationRequested && result.HasValue)
                    {
                        FarthestVisibleLineCalculated?.Invoke(
                            result.Value.Lat,
                            result.Value.Lon,
                            result.Value.DistanceKm,
                            result.Value.ElevationM,
                            az);
                    }
                });
            }
            catch (TaskCanceledException)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ScheduleFarthestVisibleFeatureCalculation error: " + ex.Message);
            }
        }, token);
    }

    public void ScheduleHorizonGeneration(bool immediate = false)
    {
        _debounceCts?.Cancel();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;

        var delayMs = immediate ? 20 : 250;

        Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, token);
                }

                if (token.IsCancellationRequested) return;

                await GenerateHorizonAsync(token);
            }
            catch (TaskCanceledException)
            {
            }
        }, token);
    }

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static void RunOnUIThread(Action action)
    {
        var dispatcher = System.Windows.Deployment.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    public async Task GenerateHorizonAsync(CancellationToken token = default)
    {
        RunOnUIThread(() =>
        {
            IsBusy = true;
            StatusMessage = "Checking DEM coverage...";
        });

        try
        {
            var lat = Latitude;
            var lon = Longitude;
            var az = Azimuth;
            var fov = FieldOfView;
            const double rangeKm = 70.0;

            var progress = new Progress<string>(msg => { RunOnUIThread(() => StatusMessage = msg); });

            // Preload all DEM tiles required for the scene
            var loadedTiles = await DemService.PreloadTilesForRadiusAsync(lat, lon, rangeKm, progress);

            if (token.IsCancellationRequested) return;

            // Query observer elevation
            var groundElev = DemService.GetElevation(lat, lon);
            if (groundElev.HasValue)
            {
                RunOnUIThread(() => { ObserverElevationM = Math.Round(groundElev.Value, 1); });
                ScheduleFarthestVisibleFeatureCalculation();
            }

            RunOnUIThread(() => StatusMessage = "Ray tracing complete 360° horizon panorama and peaks...");

            // Ray trace the complete 360° horizon panorama (once per location)
            var scene = await Task.Run(() =>
                HorizonRayTracer.TraceScene(lat, lon, ObserverElevationM, az, fov, rangeKm, rayCount: 1800), token);

            if (token.IsCancellationRequested) return;

            scene.ObserverName = LocationPresetName;

            // Calculate celestial arcs and topography-compensated rise/set times
            scene.Celestial =
                CelestialService.CalculateDayCelestialData(lat, lon, ObserverElevationM, DateTime.Today,
                    scene.ProfilePoints);

            RunOnUIThread(() =>
            {
                CurrentSceneData = scene;
                UpdateCelestialDisplays(scene.Celestial);
                UpdateSceneJson();
                StatusMessage =
                    $"360° panorama calculated in {scene.CalculationTimeMs:F0} ms. {scene.Peaks.Count} peaks detected around horizon.";
            });
        }
        catch (Exception ex) when (ex is not TaskCanceledException)
        {
            RunOnUIThread(() => { StatusMessage = $"Error: {ex.Message}"; });
        }
        finally
        {
            RunOnUIThread(() => { IsBusy = false; });
        }
    }

    private void UpdateCelestialDisplays(CelestialDayData? c)
    {
        if (c == null)
        {
            TopographicSunriseDisplay = "—";
            TopographicSunsetDisplay = "—";
            TopographicMoonriseDisplay = "—";
            TopographicMoonsetDisplay = "—";
            AstronomicalSunTimesDisplay = string.Empty;
            TopographicDaylightDurationDisplay = string.Empty;
            MoonPhaseDisplay = "—";
            CelestialDateDisplay = string.Empty;
            return;
        }

        CelestialDateDisplay = c.LocalDateText;
        TopographicSunriseDisplay = c.TopographicSunrise != null
            ? $"{c.TopographicSunrise.TimeText} ({c.TopographicSunrise.AzimuthText})"
            : "No sunrise today";

        TopographicSunsetDisplay = c.TopographicSunset != null
            ? $"{c.TopographicSunset.TimeText} ({c.TopographicSunset.AzimuthText})"
            : "No sunset today";

        TopographicMoonriseDisplay = c.TopographicMoonrise != null
            ? $"{c.TopographicMoonrise.TimeText} ({c.TopographicMoonrise.AzimuthText})"
            : "No moonrise today";

        TopographicMoonsetDisplay = c.TopographicMoonset != null
            ? $"{c.TopographicMoonset.TimeText} ({c.TopographicMoonset.AzimuthText})"
            : "No moonset today";

        if (c is { AstronomicalSunrise: not null, AstronomicalSunset: not null })
        {
            AstronomicalSunTimesDisplay =
                $"Standard sea-level: {c.AstronomicalSunrise.TimeText} – {c.AstronomicalSunset.TimeText}";
        }
        else
        {
            AstronomicalSunTimesDisplay = string.Empty;
        }

        if (c is { TopographicSunrise: not null, TopographicSunset: not null })
        {
            var span = c.TopographicSunset.LocalTime - c.TopographicSunrise.LocalTime;
            if (span.TotalMinutes > 0)
            {
                var hrs = (int)span.TotalHours;
                var mins = span.Minutes;
                TopographicDaylightDurationDisplay = $"Daylight: {hrs}h {mins}m";
            }
            else
            {
                TopographicDaylightDurationDisplay = string.Empty;
            }
        }
        else
        {
            TopographicDaylightDurationDisplay = string.Empty;
        }

        MoonPhaseDisplay = !string.IsNullOrEmpty(c.MoonPhaseName)
            ? $"{c.MoonPhaseName} ({Math.Round(c.MoonIllumination * 100)}%)"
            : "—";
    }

    private void UpdateSceneJson()
    {
        if (CurrentSceneData == null) return;

        object? celestialPayload = null;
        if (CurrentSceneData.Celestial != null)
        {
            var c = CurrentSceneData.Celestial;
            celestialPayload = new
            {
                localDateText = c.LocalDateText,
                sunrise = c.TopographicSunrise != null
                    ? new
                    {
                        time = c.TopographicSunrise.TimeText,
                        az = c.TopographicSunrise.Azimuth,
                        alt = c.TopographicSunrise.Altitude,
                        azText = c.TopographicSunrise.AzimuthText
                    }
                    : null,
                sunset = c.TopographicSunset != null
                    ? new
                    {
                        time = c.TopographicSunset.TimeText,
                        az = c.TopographicSunset.Azimuth,
                        alt = c.TopographicSunset.Altitude,
                        azText = c.TopographicSunset.AzimuthText
                    }
                    : null,
                moonrise = c.TopographicMoonrise != null
                    ? new
                    {
                        time = c.TopographicMoonrise.TimeText,
                        az = c.TopographicMoonrise.Azimuth,
                        alt = c.TopographicMoonrise.Altitude,
                        azText = c.TopographicMoonrise.AzimuthText
                    }
                    : null,
                moonset = c.TopographicMoonset != null
                    ? new
                    {
                        time = c.TopographicMoonset.TimeText,
                        az = c.TopographicMoonset.Azimuth,
                        alt = c.TopographicMoonset.Altitude,
                        azText = c.TopographicMoonset.AzimuthText
                    }
                    : null,
                astroSunrise = c.AstronomicalSunrise?.TimeText,
                astroSunset = c.AstronomicalSunset?.TimeText,
                moonPhase = c.MoonPhaseName,
                moonIllumination = c.MoonIllumination,
                currentSun = c.CurrentSun.HasValue
                    ? new { az = c.CurrentSun.Value.Azimuth, alt = c.CurrentSun.Value.Altitude }
                    : null,
                currentMoon = c.CurrentMoon.HasValue
                    ? new { az = c.CurrentMoon.Value.Azimuth, alt = c.CurrentMoon.Value.Altitude }
                    : null,
                sunArc = c.SunArc.Select(p => new { az = p.Azimuth, alt = p.Altitude, hour = p.HourLocal }).ToList(),
                moonArc = c.MoonArc.Select(p => new { az = p.Azimuth, alt = p.Altitude, hour = p.HourLocal }).ToList()
            };
        }

        var payload = new
        {
            observerLat = CurrentSceneData.ObserverLat,
            observerLon = CurrentSceneData.ObserverLon,
            observerElevationM = CurrentSceneData.ObserverElevationM,
            observerElevationFt = CurrentSceneData.ObserverElevationFt,
            observerName = CurrentSceneData.ObserverName,
            azimuthCenter = Azimuth,
            fieldOfView = FieldOfView,
            minAltitude = CurrentSceneData.MinAltitude,
            maxAltitude = CurrentSceneData.MaxAltitude,
            isDark = IsDarkTheme,
            isMetric = IsMetric,
            calculationTimeMs = CurrentSceneData.CalculationTimeMs,
            profilePoints = CurrentSceneData.ProfilePoints,
            peaks = CurrentSceneData.Peaks,
            ridgeLayers = CurrentSceneData.RidgeLayers,
            celestial = celestialPayload
        };

        CurrentSceneJson = JsonSerializer.Serialize(payload, _jsonOptions);
    }

    private static string GetCardinal(double deg)
    {
        string[] cardinals =
            ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];
        var idx = (int)Math.Round(deg / 22.5) % 16;
        return cardinals[idx];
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

    public System.Windows.Visibility UpdateWindowVisibility =>
        IsUpdateWindowOpen ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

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

            // Direct string comparison
            if (string.Equals(cur, nw, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Check parsed dates if both are date-based version strings
            if (DateTime.TryParse(cur, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dtCur) &&
                DateTime.TryParse(nw, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dtNw) &&
                dtCur == dtNw)
            {
                return false;
            }

            return true;
        }
    }

    public System.Windows.Visibility VersionComparisonVisibility =>
        ShowNewVersionComparison ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public int CurrentVersionColumnSpan =>
        ShowNewVersionComparison ? 1 : 3;

    private string _updateInstallerFileName = string.Empty;

    public string UpdateInstallerFileName
    {
        get => _updateInstallerFileName;
        set => SetProperty(ref _updateInstallerFileName, value);
    }

    private string _updateWindowTitle = "Pointed Horizons Updates";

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

    private System.Windows.Visibility _updateButtonVisibility = System.Windows.Visibility.Visible;

    public System.Windows.Visibility UpdateButtonVisibility
    {
        get => _updateButtonVisibility;
        set => SetProperty(ref _updateButtonVisibility, value);
    }

    private System.Windows.Visibility _updateInstallerInfoVisibility = System.Windows.Visibility.Visible;

    public System.Windows.Visibility UpdateInstallerInfoVisibility
    {
        get => _updateInstallerInfoVisibility;
        set => SetProperty(ref _updateInstallerInfoVisibility, value);
    }

    private string _updateStatusMessage = "A newer version of Pointed Horizons is available.";

    public string UpdateStatusMessage
    {
        get => _updateStatusMessage;
        set => SetProperty(ref _updateStatusMessage, value);
    }

    private string _updatePackageInstructionText = "Click 'Update Now' to download and install the update.";

    public string UpdatePackageInstructionText
    {
        get => _updatePackageInstructionText;
        set => SetProperty(ref _updatePackageInstructionText, value);
    }

    private System.Windows.Visibility _updateSavedLocationVisibility = System.Windows.Visibility.Collapsed;

    public System.Windows.Visibility UpdateSavedLocationVisibility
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

    public System.Windows.Visibility DownloadSectionVisibility => IsDownloadingUpdate
        ? System.Windows.Visibility.Visible
        : System.Windows.Visibility.Collapsed;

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

    public System.Windows.Visibility UpdateErrorVisibility =>
        _isUpdateFailed ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    private string _updateErrorMessage = string.Empty;

    public string UpdateErrorMessage
    {
        get => _updateErrorMessage;
        set => SetProperty(ref _updateErrorMessage, value);
    }

    public RelayCommand CloseUpdateWindowCommand { get; }
    public RelayCommand StartUpdateCommand { get; }
    public RelayCommand CheckForUpdatesManualCommand { get; }

    public async Task CheckForUpdatesAsync(bool silent = true)
    {
        try
        {
            if (!silent)
            {
                System.Diagnostics.Debug.WriteLine("[Update] Checking online catalog for application updates...");
                UpdateWindowTitle = "Checking for Updates...";
                UpdateStatusMessage = "Connecting to update server and checking installed version...";
                UpdateCurrentVersion = "Checking...";
                UpdateNewVersion = "...";
                UpdateInstallerFileName = string.Empty;
                UpdateInstallerInfoVisibility = System.Windows.Visibility.Collapsed;
                UpdateButtonVisibility = System.Windows.Visibility.Collapsed;
                UpdateSavedLocationVisibility = System.Windows.Visibility.Collapsed;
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
            UpdateSavedLocationVisibility = System.Windows.Visibility.Collapsed;
            UpdateDownloadedPath = string.Empty;

            if (result.IsAndroid)
            {
                UpdatePackageInstructionText =
                    "When you click 'Download Update Now', the signed APK will be downloaded to your device Downloads folder.";
            }
            else
            {
                UpdatePackageInstructionText =
                    "When you click 'Update Now', the application will automatically download the installer, verify its checksum, launch the setup wizard, and close this app so files update cleanly.";
            }

            if (result is { HasUpdate: true, AvailableRelease: not null })
            {
                UpdateWindowTitle = "Pointed Horizons Update Available";
                UpdateStatusMessage =
                    $"A newer version of Pointed Horizons is available ({result.AvailableRelease.ApplicationVersion}).";
                UpdateInstallerInfoVisibility = System.Windows.Visibility.Visible;
                UpdateButtonVisibility = System.Windows.Visibility.Visible;
                UpdateActionButtonText = result.IsAndroid ? "Download Update Now" : "Download & Install Now";
                UpdateDismissButtonText = "Later / Dismiss";

                StartUpdateCommand.RaiseCanExecuteChanged();
                CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                IsUpdateWindowOpen = true;
                System.Diagnostics.Debug.WriteLine(
                    $"[Update] Update available: {UpdateNewVersion} (Installed: {UpdateCurrentVersion}).");
            }
            else if (result.IsDevelopmentOrPortableMode)
            {
                UpdateWindowTitle = "Pointed Horizons Version Status";
                UpdateStatusMessage =
                    $"No installed version marker ({result.SearchPattern}) was found in probed directories:\n{probeSummary}\n\n" +
                    (result.AvailableRelease != null
                        ? $"The latest online release is {result.AvailableRelease.ApplicationVersion}."
                        : "Could not find compatible releases in the online catalog.");

                UpdateInstallerInfoVisibility = result.AvailableRelease != null
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed;
                UpdateButtonVisibility = result.AvailableRelease != null
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed;
                UpdateActionButtonText = result.IsAndroid ? "Download Latest APK" : "Download & Install Latest";
                UpdateDismissButtonText = "Close";

                StartUpdateCommand.RaiseCanExecuteChanged();
                CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                if (!silent)
                {
                    IsUpdateWindowOpen = true;
                }

                System.Diagnostics.Debug.WriteLine(
                    $"[Update] {result.Message ?? "Running in unversioned development mode."}");
            }
            else
            {
                UpdateWindowTitle = "Pointed Horizons is Up to Date";
                UpdateStatusMessage = result.IsBrowser
                    ? result.Message ?? "Pointed Horizons is running live in the browser."
                    : $"You are running the latest version of Pointed Horizons ({result.InstalledVersionString}). No update is required.";
                UpdateInstallerInfoVisibility = System.Windows.Visibility.Collapsed;
                UpdateButtonVisibility = System.Windows.Visibility.Collapsed;
                UpdateDismissButtonText = "Close";

                CloseUpdateWindowCommand.RaiseCanExecuteChanged();

                if (!silent)
                {
                    IsUpdateWindowOpen = true;
                }

                System.Diagnostics.Debug.WriteLine($"[Update] {result.Message ?? "Pointed Horizons is up to date."}");
            }
        }
        catch (Exception ex)
        {
            var errMsg = $"Update check failed: {ex.Message}";
            UpdateWindowTitle = "Update Check Failed";
            UpdateStatusMessage = errMsg;
            UpdateCurrentVersion = UpdateCurrentVersion ?? "Unknown";
            UpdateNewVersion = "Unavailable";
            UpdateInstallerInfoVisibility = System.Windows.Visibility.Collapsed;
            UpdateButtonVisibility = System.Windows.Visibility.Collapsed;
            UpdateDismissButtonText = "Close";
            IsUpdateFailed = true;
            UpdateErrorMessage = ex.Message;

            if (!silent)
            {
                IsUpdateWindowOpen = true;
            }

            System.Diagnostics.Debug.WriteLine($"[Update] Error: {errMsg}");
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
        UpdateSavedLocationVisibility = System.Windows.Visibility.Collapsed;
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
            System.Diagnostics.Debug.WriteLine(
                $"[Update] Downloading installer/APK: {AvailableRelease.InstallerFileName}...");
            var downloadedPath = await AppUpdateService.DownloadAndExecuteInstallerAsync(
                AvailableRelease,
                progress,
                status => RunOnUIThread(() => DownloadOperationStatus = status)
            );

            if (AppUpdateService.IsAndroidPlatform)
            {
                IsDownloadingUpdate = false;
                UpdateDownloadedPath = downloadedPath;
                UpdateSavedLocationVisibility = System.Windows.Visibility.Visible;
                DownloadOperationStatus = "Download complete!";
                UpdateActionButtonText = "Downloaded";
                UpdateButtonVisibility = System.Windows.Visibility.Collapsed;
                UpdateDismissButtonText = "Close";
            }
        }
        catch (Exception ex)
        {
            IsDownloadingUpdate = false;
            IsUpdateFailed = true;
            UpdateErrorMessage = ex.Message;
            UpdateActionButtonText = "Retry Download";
            System.Diagnostics.Debug.WriteLine($"[Update] Error during update installation: {ex.Message}");
        }
    }

    #endregion

    protected bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
            return false;

        storage = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}