using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PointedHorizons.Services;

/// <summary>
/// Service that records a "ping" waypoint whenever GPS tracking starts and every hour it continues running,
/// saving up to 120 points (FIFO) into PointedHorizonsPing.gpx and uploading it to Dropbox.
/// </summary>
public static class GpsPingService
{
    public const string PingFileName = "PointedHorizonsPing.gpx";
    public const int MaxPingPoints = 120;

    private static readonly object _lock = new();
    private static Timer? _hourlyTimer;
    private static Timer? _delayedFixTimer;
    private static bool _gpsActive;
    private static bool _waitingForFirstFix;
    private static bool _pendingTrackStartPing;
    private static GeoPosition? _lastFix;
    private static bool _recordHourlyPingsEnabled = true;

    public static bool IsGpsActive => _gpsActive;
    public static GeoPosition? LastFix => _lastFix;
    public static event Action<GeoPosition, string>? PingRecorded;
    public static bool RecordHourlyPingsEnabled
    {
        get => _recordHourlyPingsEnabled;
        set => _recordHourlyPingsEnabled = value;
    }

    /// <summary>
    /// Checks if a position is a genuine, high-accuracy GPS satellite fix (accuracy &lt;= 65m).
    /// </summary>
    public static bool IsGoodFix(GeoPosition? pos)
    {
        if (pos == null) return false;
        if (double.IsNaN(pos.Latitude) || double.IsNaN(pos.Longitude)) return false;
        if (pos.Latitude == 0 && pos.Longitude == 0) return false;
        if (pos.AccuracyM.HasValue && pos.AccuracyM.Value > 65.0) return false;
        return true;
    }

    static GpsPingService()
    {
        try
        {
            _recordHourlyPingsEnabled = AppSettingsService.LoadRecordHourlyPingsEnabled();
        }
        catch { }
    }

    /// <summary>
    /// Enables or disables hourly GPS location pings and updates persistence.
    /// </summary>
    public static void SetRecordHourlyPingsEnabled(bool enabled)
    {
        lock (_lock)
        {
            _recordHourlyPingsEnabled = enabled;
            AppSettingsService.SaveRecordHourlyPingsEnabled(enabled);

            if (!enabled)
            {
                _waitingForFirstFix = false;
                _pendingTrackStartPing = false;
                CancelDelayedFixFallback();
                StopHourlyTimerInternal();
                Debug.WriteLine("[GpsPingService] Hourly pings disabled by user.");
            }
            else
            {
                Debug.WriteLine("[GpsPingService] Hourly pings enabled by user.");
                if (_gpsActive)
                {
                    if (_lastFix == null || !IsGoodFix(_lastFix))
                    {
                        _waitingForFirstFix = true;
                    }
                    else
                    {
                        StartHourlyTimer();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Notified when GPS tracking begins. Records a ping immediately if an initial good position is provided,
    /// or prepares to record on the first good position fix.
    /// </summary>
    public static void OnGpsStarted(GeoPosition? immediatePosition = null)
    {
        bool recordNow = false;
        GeoPosition? posToRecord = null;

        lock (_lock)
        {
            _gpsActive = true;
            StopHourlyTimerInternal();
            CancelDelayedFixFallback();

            if (_recordHourlyPingsEnabled)
            {
                if (immediatePosition != null && IsGoodFix(immediatePosition))
                {
                    _waitingForFirstFix = false;
                    _lastFix = immediatePosition;
                    recordNow = true;
                    posToRecord = immediatePosition;
                }
                else
                {
                    _waitingForFirstFix = true;
                    if (immediatePosition != null)
                    {
                        _lastFix = immediatePosition;
                        ScheduleDelayedFixFallback();
                    }
                }
            }
        }

        if (!_recordHourlyPingsEnabled)
        {
            Debug.WriteLine("[GpsPingService] GPS started. Hourly pings are currently disabled.");
            return;
        }

        if (recordNow && posToRecord != null)
        {
            Debug.WriteLine($"[GpsPingService] GPS started with known good fix at {posToRecord.Latitude:F5}, {posToRecord.Longitude:F5}. Recording ping.");
            _ = Task.Run(async () =>
            {
                await RecordPingWaypointAsync(posToRecord);
                StartHourlyTimer();
            });
        }
        else
        {
            Debug.WriteLine("[GpsPingService] GPS started. Waiting for first good fix to record initial ping.");
        }
    }

    /// <summary>
    /// Notified when a track recording session starts. Records a ping immediately if a good position fix exists,
    /// or prepares to record as soon as the first good position fix arrives.
    /// </summary>
    public static void OnTrackRecordingStarted(GeoPosition? immediatePosition = null)
    {
        bool recordNow = false;
        GeoPosition? posToRecord = null;

        lock (_lock)
        {
            if (immediatePosition != null && IsGoodFix(immediatePosition))
            {
                _pendingTrackStartPing = false;
                _lastFix = immediatePosition;
                recordNow = true;
                posToRecord = immediatePosition;
            }
            else
            {
                _pendingTrackStartPing = true;
                if (immediatePosition != null)
                {
                    _lastFix = immediatePosition;
                    ScheduleDelayedFixFallback();
                }
            }
        }

        if (recordNow && posToRecord != null && _recordHourlyPingsEnabled)
        {
            Debug.WriteLine($"[GpsPingService] Track started with good fix at {posToRecord.Latitude:F5}, {posToRecord.Longitude:F5}. Recording ping.");
            _ = Task.Run(async () =>
            {
                await RecordPingWaypointAsync(posToRecord);
            });
        }
        else
        {
            Debug.WriteLine("[GpsPingService] Track started. Waiting for first good GPS fix to record ping.");
        }
    }

    /// <summary>
    /// Notified when a track recording session stops. Clears pending track start pings.
    /// </summary>
    public static void OnTrackRecordingStopped(GeoPosition? finalPosition = null)
    {
        lock (_lock)
        {
            _pendingTrackStartPing = false;
            CancelDelayedFixFallback();
        }
    }

    /// <summary>
    /// Notified on each GPS position fix. Records the initial ping on the first good satellite fix (or fallback).
    /// </summary>
    public static void OnPositionReceived(GeoPosition pos)
    {
        bool recordPing = false;
        GeoPosition? fixToRecord = null;
        bool isGood = IsGoodFix(pos);

        lock (_lock)
        {
            _lastFix = pos;

            if (_gpsActive && (_waitingForFirstFix || _pendingTrackStartPing) && _recordHourlyPingsEnabled)
            {
                if (isGood)
                {
                    _waitingForFirstFix = false;
                    _pendingTrackStartPing = false;
                    CancelDelayedFixFallback();
                    recordPing = true;
                    fixToRecord = pos;
                }
                else
                {
                    // Position is coarse (e.g. > 65m); schedule a fallback in case satellite fix is delayed
                    ScheduleDelayedFixFallback();
                }
            }
        }

        if (recordPing && fixToRecord != null && _recordHourlyPingsEnabled)
        {
            Debug.WriteLine($"[GpsPingService] Good fix received at {fixToRecord.Latitude:F5}, {fixToRecord.Longitude:F5} (±{fixToRecord.AccuracyM:F1}m). Recording ping.");
            _ = Task.Run(async () =>
            {
                await RecordPingWaypointAsync(fixToRecord);
                StartHourlyTimer();
            });
        }
    }

    private static void ScheduleDelayedFixFallback()
    {
        // If within 25 seconds no fix with <= 65m accuracy arrives, record the best fix available
        // so delayed GPS start or heavy cover doesn't prevent a ping waypoint from being made.
        if (_delayedFixTimer == null)
        {
            _delayedFixTimer = new Timer(async _ =>
            {
                GeoPosition? fallbackFix = null;
                bool shouldRecord = false;
                lock (_lock)
                {
                    CancelDelayedFixFallback();
                    if (_gpsActive && (_waitingForFirstFix || _pendingTrackStartPing))
                    {
                        _waitingForFirstFix = false;
                        _pendingTrackStartPing = false;
                        fallbackFix = _lastFix;
                        shouldRecord = fallbackFix != null;
                    }
                }

                if (shouldRecord && fallbackFix != null && _recordHourlyPingsEnabled)
                {
                    Debug.WriteLine($"[GpsPingService] Delayed fix fallback timer elapsed. Recording ping with best available fix at {fallbackFix.Latitude:F5}, {fallbackFix.Longitude:F5}.");
                    await RecordPingWaypointAsync(fallbackFix);
                    StartHourlyTimer();
                }
            }, null, 25000, Timeout.Infinite);
        }
    }

    private static void CancelDelayedFixFallback()
    {
        if (_delayedFixTimer != null)
        {
            try
            {
                _delayedFixTimer.Dispose();
            }
            catch { }
            _delayedFixTimer = null;
        }
    }

    /// <summary>
    /// Notified when GPS tracking stops. Records a final ping if enabled and disables the hourly timer.
    /// </summary>
    public static void OnGpsStopped(GeoPosition? finalPosition = null)
    {
        GeoPosition? fixToRecord = null;
        lock (_lock)
        {
            _gpsActive = false;
            _waitingForFirstFix = false;
            _pendingTrackStartPing = false;
            CancelDelayedFixFallback();
            StopHourlyTimerInternal();
            if (_recordHourlyPingsEnabled)
            {
                fixToRecord = finalPosition ?? _lastFix;
            }
        }
        Debug.WriteLine("[GpsPingService] GPS stopped. Hourly ping timer disabled.");
        if (fixToRecord != null)
        {
            _ = Task.Run(async () =>
            {
                await RecordPingWaypointAsync(fixToRecord);
            });
        }
    }

    private static void StartHourlyTimer()
    {
        lock (_lock)
        {
            StopHourlyTimerInternal();

            if (!_gpsActive || !_recordHourlyPingsEnabled) return;

            // Timer fires every 1 hour (3600 seconds)
            _hourlyTimer = new Timer(async _ =>
            {
                await OnHourlyTickAsync();
            }, null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));

            Debug.WriteLine("[GpsPingService] Hourly ping timer scheduled.");
        }
    }

    private static void StopHourlyTimerInternal()
    {
        if (_hourlyTimer != null)
        {
            try
            {
                _hourlyTimer.Dispose();
            }
            catch { }
            _hourlyTimer = null;
        }
    }

    private static async Task OnHourlyTickAsync()
    {
        GeoPosition? fixToRecord = null;
        lock (_lock)
        {
            if (!_gpsActive || !_recordHourlyPingsEnabled) return;
            fixToRecord = _lastFix;
        }

        if (fixToRecord != null && _recordHourlyPingsEnabled)
        {
            Debug.WriteLine($"[GpsPingService] Hourly timer ticked. Recording ping at {fixToRecord.Latitude:F5}, {fixToRecord.Longitude:F5}.");
            await RecordPingWaypointAsync(fixToRecord);
        }
        else
        {
            Debug.WriteLine("[GpsPingService] Hourly timer ticked but no valid GPS fix is available.");
        }
    }

    /// <summary>
    /// Records a ping waypoint to PointedHorizonsPing.gpx and triggers Dropbox synchronization.
    /// Preserves a maximum of 120 points by removing the oldest points when adding a new point.
    /// </summary>
    public static async Task<string?> RecordPingWaypointAsync(GeoPosition pos)
    {
        if (!_recordHourlyPingsEnabled) return null;

        return await Task.Run(async () =>
        {
            try
            {
                var gpxDir = OfflineDataService.GpxDirectory;
                if (!Directory.Exists(gpxDir))
                {
                    Directory.CreateDirectory(gpxDir);
                }

                var fullPath = Path.Combine(gpxDir, PingFileName);
                var localNow = DateTime.Now;
                var waypointName = localNow.ToString("yyyy-MM-dd HH:mm");
                var utcIsoTime = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

                // Immediately fire PingRecorded event so maps and UI can display the waypoint instantly
                try
                {
                    PingRecorded?.Invoke(pos, waypointName);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[GpsPingService] PingRecorded notification error: {ex.Message}");
                }

                XNamespace ns = "http://www.topografix.com/GPX/1/1";
                XDocument doc;
                List<XElement> existingWaypoints = [];

                if (File.Exists(fullPath))
                {
                    try
                    {
                        doc = XDocument.Load(fullPath);
                        var root = doc.Root;
                        if (root != null)
                        {
                            var rootNs = root.Name.Namespace;
                            if (rootNs != ns && !string.IsNullOrEmpty(rootNs.NamespaceName))
                            {
                                ns = rootNs;
                            }
                            existingWaypoints = root.Elements(ns + "wpt").ToList();
                        }
                        else
                        {
                            doc = CreateNewPingGpxDocument(ns);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[GpsPingService] Error reading existing ping GPX: {ex.Message}. Creating fresh document.");
                        doc = CreateNewPingGpxDocument(ns);
                    }
                }
                else
                {
                    doc = CreateNewPingGpxDocument(ns);
                }

                // Capping logic: maximum 120 points (FIFO)
                // If there are already >= 120 points, remove oldest so that existingWaypoints.Count < 120
                if (existingWaypoints.Count >= MaxPingPoints)
                {
                    int toRemoveCount = (existingWaypoints.Count - MaxPingPoints) + 1;

                    // Sort by time or default to file order
                    var ordered = existingWaypoints.OrderBy(w =>
                    {
                        var tElem = w.Element(ns + "time");
                        if (tElem != null && DateTime.TryParse(tElem.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt))
                        {
                            return dt;
                        }
                        return DateTime.MinValue;
                    }).ToList();

                    for (int i = 0; i < toRemoveCount && i < ordered.Count; i++)
                    {
                        ordered[i].Remove();
                    }
                }

                // Create new waypoint element
                var newWpt = new XElement(ns + "wpt",
                    new XAttribute("lat", pos.Latitude.ToString("F6", CultureInfo.InvariantCulture)),
                    new XAttribute("lon", pos.Longitude.ToString("F6", CultureInfo.InvariantCulture))
                );

                if (pos.AltitudeM.HasValue)
                {
                    newWpt.Add(new XElement(ns + "ele", pos.AltitudeM.Value.ToString("F1", CultureInfo.InvariantCulture)));
                }

                newWpt.Add(new XElement(ns + "time", utcIsoTime));
                newWpt.Add(new XElement(ns + "name", waypointName));
                newWpt.Add(new XElement(ns + "desc", $"GPS ping waypoint recorded at {waypointName}"));
                newWpt.Add(new XElement(ns + "sym", "Pin, Blue"));
                newWpt.Add(new XElement(ns + "type", "GPS Ping"));

                doc.Root?.Add(newWpt);
                doc.Save(fullPath);

                Debug.WriteLine($"[GpsPingService] Saved ping '{waypointName}' to {fullPath}");

                // Update track index service so the ping file is available in the track list
                if (OfflineDataService.IsPmTilesSupported)
                {
                    try
                    {
                        await TrackIndexService.AddOrUpdateTrackFileAsync(fullPath);
                    }
                    catch { }
                }

                // Upload to Dropbox if Dropbox is configured & enabled for hourly pings
                // DropboxSyncService handles offline / error battery protection automatically
                _ = DropboxSyncService.EnqueueOrUploadPingAsync(fullPath);

                return fullPath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GpsPingService] RecordPingWaypointAsync error: {ex.Message}");
                AppErrorLogService.LogError("GPS Ping", $"Failed to record ping waypoint: {ex.Message}", ex);
                return null;
            }
        });
    }

    private static XDocument CreateNewPingGpxDocument(XNamespace ns)
    {
        return new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(ns + "gpx",
                new XAttribute("version", "1.1"),
                new XAttribute("creator", "PointedHorizons"),
                new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"),
                new XAttribute(XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance") + "schemaLocation",
                    "http://www.topografix.com/GPX/1/1 http://www.topografix.com/GPX/1/1/gpx.xsd"),
                new XElement(ns + "metadata",
                    new XElement(ns + "name", "PointedHorizons GPS Pings"),
                    new XElement(ns + "desc", "Hourly GPS location ping waypoints"),
                    new XElement(ns + "time", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"))
                )
            )
        );
    }
}
