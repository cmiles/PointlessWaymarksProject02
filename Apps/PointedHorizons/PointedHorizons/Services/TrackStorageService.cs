using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using OpenSilver;
using PointedHorizons.Models;

namespace PointedHorizons.Services;

public class RecordedTrackPoint
{
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double? Ele { get; set; }
    public double? Acc { get; set; }
    public DateTime Time { get; set; }
}

public class RecordedTrack
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public bool IsActive { get; set; }
    public double TotalDistanceKm { get; set; }
    public List<RecordedTrackPoint> Points { get; set; } = [];

    public TimeSpan Duration => (EndTime ?? DateTime.UtcNow) - StartTime;
}

public class TrackMetadata
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public bool IsActive { get; set; }
    public double TotalDistanceKm { get; set; }
    public int PointCount { get; set; }

    public TimeSpan Duration => (EndTime ?? DateTime.UtcNow) - StartTime;
}

/// <summary>
/// Provides persistent storage, recovery, and retrieval for recorded GPS tracks.
/// Automatically handles crash recovery by detecting unfinalized active tracks on startup.
/// Uses reliable disk storage on desktop/Android with localStorage mirror/fallback for web.
/// </summary>
public static class TrackStorageService
{
    private const string IndexKey = "pointedhorizons_tracks_index";
    private const string ActiveIdKey = "pointedhorizons_active_track_id";
    private const string TrackKeyPrefix = "pointedhorizons_track_";

    public static event EventHandler? TracksUpdated;

    /// <summary>
    /// Checks for and recovers any active track from a previous crashed/unexpectedly closed session.
    /// Safe against startup deadlocks and returns null if no recovery is needed or if an error occurs.
    /// </summary>
    public static async Task<RecordedTrack?> CheckAndRecoverCrashedTrackAsync()
    {
        try
        {
            // 1. Check disk file first (primary on Android/Photino, immune to JS bridge readiness)
            var activeId = GetDiskActiveTrackId();
            if (string.IsNullOrEmpty(activeId))
            {
                activeId = GetLocalStorageItem(ActiveIdKey);
            }

            if (!string.IsNullOrEmpty(activeId))
            {
                var track = await GetTrackByIdAsync(activeId);
                if (track is { IsActive: true })
                {
                    Debug.WriteLine(
                        $"[TrackStorageService] Recovering crashed track: {track.Id} ({track.Points.Count} pts)");
                    track.IsActive = false;
                    track.EndTime = track.Points.LastOrDefault()?.Time ?? track.StartTime;
                    if (!track.Name.Contains("(Recovered)", StringComparison.OrdinalIgnoreCase))
                    {
                        track.Name += " (Recovered)";
                    }

                    await SaveTrackAsync(track);
                    ClearDiskActiveTrackId();
                    RemoveLocalStorageItem(ActiveIdKey);
                    TracksUpdated?.Invoke(null, EventArgs.Empty);
                    return track;
                }
                else
                {
                    // Clean up stale or already finalized active pointer
                    ClearDiskActiveTrackId();
                    RemoveLocalStorageItem(ActiveIdKey);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] Crash recovery error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Gets the list of all recorded tracks metadata, sorted newest first.
    /// </summary>
    public static async Task<List<TrackMetadata>> GetTracksIndexAsync()
    {
        try
        {
            var list = await LoadIndexListAsync();
            return [.. list.OrderByDescending(t => t.StartTime)];
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] GetTracksIndex error: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// Loads a full track with all points by ID.
    /// </summary>
    public static async Task<RecordedTrack?> GetTrackByIdAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        try
        {
            // 1. Check disk first (fast, reliable, thread-safe)
            try
            {
                var diskPath = GetDiskFilePath(id);
                if (File.Exists(diskPath))
                {
                    var diskJson = File.ReadAllText(diskPath);
                    if (!string.IsNullOrEmpty(diskJson))
                    {
                        var track = JsonSerializer.Deserialize<RecordedTrack>(diskJson);
                        if (track != null) return track;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TrackStorageService] Disk read error for {id}: {ex.Message}");
            }

            // 2. Fallback to localStorage (browser or migration)
            var json = GetLocalStorageItem(TrackKeyPrefix + id);
            if (!string.IsNullOrEmpty(json))
            {
                return JsonSerializer.Deserialize<RecordedTrack>(json);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] GetTrackById error: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Starts a new active track session and records it to storage.
    /// </summary>
    public static async Task<RecordedTrack> StartNewTrackAsync(string? customName = null)
    {
        var id = $"track_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
        var name = string.IsNullOrWhiteSpace(customName)
            ? $"Track {DateTime.Now:yyyy-MM-dd HH-mm}"
            : customName;

        var track = new RecordedTrack
        {
            Id = id,
            Name = name,
            StartTime = DateTime.UtcNow,
            IsActive = true,
            TotalDistanceKm = 0,
            Points = []
        };

        SetDiskActiveTrackId(id);
        SetLocalStorageItem(ActiveIdKey, id);
        await SaveTrackAsync(track);
        return track;
    }

    /// <summary>
    /// Appends a new point to an active track, saves to storage, and updates the index.
    /// </summary>
    public static async Task AppendPointAsync(RecordedTrack track, double lat, double lon, double? ele, double? acc)
    {
        var point = new RecordedTrackPoint
        {
            Lat = lat,
            Lon = lon,
            Ele = ele,
            Acc = acc,
            Time = DateTime.UtcNow
        };

        if (track.Points.Count > 0)
        {
            var prev = track.Points.Last();
            var dist = DistanceKm(prev.Lat, prev.Lon, lat, lon);
            track.TotalDistanceKm += dist;
        }

        track.Points.Add(point);

        // Save immediately for crash resilience
        await SaveTrackAsync(track);
    }

    /// <summary>
    /// Finishes an active track session, exports the final GPX file to the default GPX folder,
    /// and immediately updates the track index so the track is available on the map without delay.
    /// </summary>
    public static async Task<TrackFileInfo?> FinishTrackAsync(RecordedTrack track)
    {
        track.IsActive = false;
        track.EndTime = DateTime.UtcNow;
        await SaveTrackAsync(track);

        ClearDiskActiveTrackId();
        RemoveLocalStorageItem(ActiveIdKey);

        TrackFileInfo? savedTrackInfo = null;

        // Save into the designated GPX directory as requested
        try
        {
            if (track.Points.Count > 0 && OfflineDataService.IsPmTilesSupported)
            {
                var gpxDir = OfflineDataService.GpxDirectory;
                var fullPath = await TrackParserService.ExportRecordedTrackToGpxAsync(track, gpxDir);
                savedTrackInfo = await TrackIndexService.AddOrUpdateTrackFileAsync(fullPath);

                // Auto-sync newly recorded track to Dropbox
                _ = DropboxSyncService.EnqueueOrUploadTrackAsync(fullPath);
            }
            else if (track.Points.Count > 0)
            {
                savedTrackInfo = TrackParserService.CreateTrackFileInfoFromRecordedTrack(track);
                TrackIndexService.AddOrUpdateTrack(savedTrackInfo);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] Export GPX on finish error: {ex.Message}");
        }

        TracksUpdated?.Invoke(null, EventArgs.Empty);
        return savedTrackInfo;
    }

    /// <summary>
    /// Checks all locally stored recorded tracks and exports any missing ones to the GPX directory on disk.
    /// This recovers any tracks previously recorded before GPX export or when file export was interrupted.
    /// Safe to call from background threads.
    /// </summary>
    public static async Task EnsureAllSavedTracksExportedToGpxAsync()
    {
        try
        {
            if (!OfflineDataService.IsPmTilesSupported) return;

            var gpxDir = OfflineDataService.GpxDirectory;
            if (!Directory.Exists(gpxDir))
            {
                Directory.CreateDirectory(gpxDir);
            }

            var index = await GetTracksIndexAsync();
            if (index.Count == 0) return;

            // Collect existing filenames across candidate directories to avoid duplicates
            var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dirs = OfflineDataService.GetGpxCandidateDirectories();
            foreach (var d in dirs)
            {
                try
                {
                    if (Directory.Exists(d))
                    {
                        foreach (var f in Directory.GetFiles(d, "*.gpx"))
                        {
                            existingFiles.Add(Path.GetFileNameWithoutExtension(f));
                        }
                    }
                }
                catch
                {
                }
            }

            foreach (var meta in index)
            {
                if (meta.PointCount == 0) continue;

                // Check if already exported by matching date stamp or track ID
                var dateKey = meta.StartTime.ToString("yyyyMMdd");
                var alreadyExists = existingFiles.Any(f =>
                    f.Contains(dateKey, StringComparison.OrdinalIgnoreCase) ||
                    f.Contains(meta.Id, StringComparison.OrdinalIgnoreCase));
                if (alreadyExists) continue;

                var fullTrack = await GetTrackByIdAsync(meta.Id);
                if (fullTrack is { Points.Count: > 0 })
                {
                    Debug.WriteLine($"[TrackStorageService] Backfilling GPX export for saved track: {fullTrack.Name}");
                    await TrackParserService.ExportRecordedTrackToGpxAsync(fullTrack, gpxDir);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] EnsureAllSavedTracksExportedToGpxAsync error: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes a track from disk and localStorage.
    /// </summary>
    public static async Task DeleteTrackAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;

        try
        {
            // Remove from disk
            try
            {
                var localPath = GetDiskFilePath(id);
                if (File.Exists(localPath))
                {
                    File.Delete(localPath);
                }
            }
            catch { }

            // Remove from localStorage
            RemoveLocalStorageItem(TrackKeyPrefix + id);

            // Update index
            var list = await LoadIndexListAsync();
            list.RemoveAll(t => t.Id == id);
            await SaveIndexListAsync(list);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] DeleteTrack error: {ex.Message}");
        }

        TracksUpdated?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Persists the track to disk backup and localStorage.
    /// </summary>
    public static async Task SaveTrackAsync(RecordedTrack track)
    {
        if (string.IsNullOrWhiteSpace(track.Id)) return;

        try
        {
            var json = JsonSerializer.Serialize(track);

            // 1. Save to local disk backup (primary on Desktop / Android)
            try
            {
                var diskPath = GetDiskFilePath(track.Id);
                var dir = Path.GetDirectoryName(diskPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(diskPath, json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TrackStorageService] Disk save error: {ex.Message}");
            }

            // 2. Mirror to localStorage
            SetLocalStorageItem(TrackKeyPrefix + track.Id, json);

            // 3. Update index
            var list = await LoadIndexListAsync();
            var meta = list.FirstOrDefault(t => t.Id == track.Id);
            if (meta == null)
            {
                meta = new TrackMetadata { Id = track.Id };
                list.Add(meta);
            }

            meta.Name = track.Name;
            meta.StartTime = track.StartTime;
            meta.EndTime = track.EndTime;
            meta.IsActive = track.IsActive;
            meta.TotalDistanceKm = track.TotalDistanceKm;
            meta.PointCount = track.Points.Count;

            await SaveIndexListAsync(list);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] SaveTrack error: {ex.Message}");
        }
    }

    private static string GetTracksDirectory()
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                var dir = Path.Combine(appData, "PointedHorizons", "Tracks");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    private static string GetDiskFilePath(string trackId)
    {
        var dir = GetTracksDirectory();
        if (!string.IsNullOrEmpty(dir))
        {
            return Path.Combine(dir, $"{trackId}.json");
        }
        return $"Tracks_{trackId}.json";
    }

    private static string GetDiskIndexFilePath()
    {
        var dir = GetTracksDirectory();
        if (!string.IsNullOrEmpty(dir))
        {
            return Path.Combine(dir, "index.json");
        }
        return "Tracks_index.json";
    }

    private static string GetDiskActiveTrackIdFilePath()
    {
        var dir = GetTracksDirectory();
        if (!string.IsNullOrEmpty(dir))
        {
            return Path.Combine(dir, "active_track_id.txt");
        }
        return "Tracks_active_track_id.txt";
    }

    private static string? GetDiskActiveTrackId()
    {
        try
        {
            var path = GetDiskActiveTrackIdFilePath();
            if (File.Exists(path))
            {
                var id = File.ReadAllText(path).Trim();
                if (!string.IsNullOrEmpty(id)) return id;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] GetDiskActiveTrackId error: {ex.Message}");
        }
        return null;
    }

    private static void SetDiskActiveTrackId(string id)
    {
        try
        {
            var path = GetDiskActiveTrackIdFilePath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, id);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] SetDiskActiveTrackId error: {ex.Message}");
        }
    }

    private static void ClearDiskActiveTrackId()
    {
        try
        {
            var path = GetDiskActiveTrackIdFilePath();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] ClearDiskActiveTrackId error: {ex.Message}");
        }
    }

    private static Task<List<TrackMetadata>> LoadIndexListAsync()
    {
        // 1. Try disk index first
        try
        {
            var indexPath = GetDiskIndexFilePath();
            if (File.Exists(indexPath))
            {
                var diskJson = File.ReadAllText(indexPath);
                if (!string.IsNullOrEmpty(diskJson))
                {
                    var list = JsonSerializer.Deserialize<List<TrackMetadata>>(diskJson);
                    if (list != null && list.Count > 0)
                    {
                        return Task.FromResult(list);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] LoadIndexList disk error: {ex.Message}");
        }

        // 2. Fallback to localStorage
        try
        {
            var json = GetLocalStorageItem(IndexKey);
            if (!string.IsNullOrEmpty(json))
            {
                var list = JsonSerializer.Deserialize<List<TrackMetadata>>(json);
                if (list != null && list.Count > 0)
                {
                    SaveDiskIndex(list);
                    return Task.FromResult(list);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] LoadIndexList localStorage error: {ex.Message}");
        }

        return Task.FromResult(new List<TrackMetadata>());
    }

    private static void SaveDiskIndex(List<TrackMetadata> list)
    {
        try
        {
            var indexPath = GetDiskIndexFilePath();
            var dir = Path.GetDirectoryName(indexPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(list);
            File.WriteAllText(indexPath, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] SaveDiskIndex error: {ex.Message}");
        }
    }

    private static Task SaveIndexListAsync(List<TrackMetadata> list)
    {
        try
        {
            var json = JsonSerializer.Serialize(list);
            SaveDiskIndex(list);
            SetLocalStorageItem(IndexKey, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrackStorageService] SaveIndexListAsync error: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private static string? GetLocalStorageItem(string key)
    {
        try
        {
            // In hybrid/desktop, calling Interop.ExecuteJavaScript off the UI thread can deadlock.
            // On background threads, return null and rely on disk storage.
            if (System.Windows.Application.Current?.RootVisual?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            {
                return null;
            }

            object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", key);
            return val?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static void SetLocalStorageItem(string key, string value)
    {
        try
        {
            if (System.Windows.Application.Current?.RootVisual?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(() =>
                {
                    try { Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", key, value); } catch { }
                });
                return;
            }

            Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", key, value);
        }
        catch
        {
        }
    }

    private static void RemoveLocalStorageItem(string key)
    {
        try
        {
            if (System.Windows.Application.Current?.RootVisual?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(() =>
                {
                    try { Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", key); } catch { }
                });
                return;
            }

            Interop.ExecuteJavaScriptVoid("localStorage.removeItem($0)", key);
        }
        catch
        {
        }
    }

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return R * c;
    }
}
