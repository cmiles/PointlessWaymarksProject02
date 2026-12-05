using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenSilver;

namespace PointedWaymarks.Services;

public class AppErrorLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public DateTime Timestamp => TimestampUtc;

    public string Category { get; set; } = "General";
    public string Message { get; set; } = string.Empty;
    public string? Details { get; set; }

    [JsonIgnore]
    public string FormattedTime => TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    [JsonIgnore]
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
}

/// <summary>
/// Service managing persistent logging of application errors from the past 48 hours.
/// </summary>
public static class AppErrorLogService
{
    private const string LogFilename = "error_log.json";
    private const string LogStorageKey = "pointedwaymarks_error_log";
    private const int MaxEntries = 300;
    private static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(48);

    private static readonly object _lock = new();
    private static readonly List<AppErrorLogEntry> _entries = [];
    private static bool _initialized;

    public static event EventHandler? ErrorsChanged;

    public static void Initialize()
    {
        lock (_lock)
        {
            if (_initialized) return;
            _initialized = true;

            LoadEntriesFromDisk();
            PruneOldEntries(DefaultRetention);
        }
    }

    public static void LogError(string category, string message, string? details = null)
    {
        Debug.WriteLine($"[{category} ERROR] {message}{(string.IsNullOrEmpty(details) ? "" : $" -> {details}")}");

        var entry = new AppErrorLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
            Message = message,
            Details = details
        };

        lock (_lock)
        {
            Initialize();

            _entries.Insert(0, entry);
            PruneOldEntries(DefaultRetention);
            SaveEntriesToDisk();
        }

        NotifyChanged();
    }

    public static void LogError(string category, string message, Exception? ex)
    {
        var details = ex == null ? null : $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
        LogError(category, message, details);
    }

    public static IReadOnlyList<AppErrorLogEntry> GetRecentErrors(TimeSpan? maxAge = null)
    {
        lock (_lock)
        {
            Initialize();
            var cutoff = DateTime.UtcNow - (maxAge ?? DefaultRetention);
            return _entries.Where(e => e.TimestampUtc >= cutoff).ToList();
        }
    }

    public static int GetRecentErrorCount(TimeSpan? maxAge = null)
    {
        lock (_lock)
        {
            Initialize();
            var cutoff = DateTime.UtcNow - (maxAge ?? DefaultRetention);
            return _entries.Count(e => e.TimestampUtc >= cutoff);
        }
    }

    public static void ClearErrors()
    {
        lock (_lock)
        {
            _entries.Clear();
            SaveEntriesToDisk();
        }

        NotifyChanged();
    }

    public static string FormatLogForClipboard()
    {
        var errors = GetRecentErrors();
        if (errors.Count == 0)
        {
            return $"PointedWaymarks Error Log - {DateTime.Now:yyyy-MM-dd HH:mm:ss}\nNo errors recorded in the last 48 hours.";
        }

        var lines = new List<string>
        {
            $"PointedWaymarks Error Log - {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"Total events in last 48 hours: {errors.Count}",
            new('=', 60)
        };

        foreach (var err in errors)
        {
            lines.Add($"[{err.FormattedTime}] [{err.Category}] {err.Message}");
            if (!string.IsNullOrWhiteSpace(err.Details))
            {
                lines.Add($"Details:\n{err.Details}");
            }
            lines.Add(new string('-', 40));
        }

        return string.Join("\n", lines);
    }

    private static void PruneOldEntries(TimeSpan retention)
    {
        var cutoff = DateTime.UtcNow - retention;
        _entries.RemoveAll(e => e.TimestampUtc < cutoff);
        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }
    }

    private static void LoadEntriesFromDisk()
    {
        try
        {
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                var file = Path.Combine(dir, LogFilename);
                if (File.Exists(file))
                {
                    var json = File.ReadAllText(file);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var loaded = JsonSerializer.Deserialize<List<AppErrorLogEntry>>(json);
                        if (loaded != null)
                        {
                            _entries.Clear();
                            _entries.AddRange(loaded);
                            return;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppErrorLogService] Load disk error: {ex.Message}");
        }

        try
        {
            object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", LogStorageKey);
            if (val is string json && !string.IsNullOrWhiteSpace(json))
            {
                var loaded = JsonSerializer.Deserialize<List<AppErrorLogEntry>>(json);
                if (loaded != null)
                {
                    _entries.Clear();
                    _entries.AddRange(loaded);
                }
            }
        }
        catch { }
    }

    private static void SaveEntriesToDisk()
    {
        string? json = null;
        try
        {
            json = JsonSerializer.Serialize(_entries);
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, LogFilename);
                File.WriteAllText(file, json);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppErrorLogService] Save disk error: {ex.Message}");
        }

        try
        {
            json ??= JsonSerializer.Serialize(_entries);
            Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", LogStorageKey, json);
        }
        catch { }
    }

    private static void NotifyChanged()
    {
        try
        {
            ErrorsChanged?.Invoke(null, EventArgs.Empty);
        }
        catch { }
    }
}
