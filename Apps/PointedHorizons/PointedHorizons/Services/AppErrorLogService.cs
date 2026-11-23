using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenSilver;

namespace PointedHorizons.Services;

public class AppErrorLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Category { get; set; } = "General";
    public string Message { get; set; } = string.Empty;
    public string? Details { get; set; }

    [JsonIgnore]
    public string FormattedTime => TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    [JsonIgnore]
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
}

/// <summary>
/// Service managing persistent logging of application errors and sync events from the past 24 hours.
/// Enables in-app inspection of background service failures such as Dropbox sync errors.
/// </summary>
public static class AppErrorLogService
{
    private const string LogFilename = "error_log.json";
    private const string LogStorageKey = "pointedhorizons_error_log";
    private const int MaxEntries = 200;
    private static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(24);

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

    public static void Clear()
    {
        lock (_lock)
        {
            Initialize();
            _entries.Clear();
            SaveEntriesToDisk();
        }

        NotifyChanged();
    }

    public static string ExportLogAsText(TimeSpan? maxAge = null)
    {
        var errors = GetRecentErrors(maxAge);
        if (errors.Count == 0)
        {
            return $"Pointed Horizons Activity & Error Log\nGenerated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\nNo errors logged in the last 24 hours.";
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Pointed Horizons Activity & Error Log");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total entries: {errors.Count}");
        sb.AppendLine(new string('-', 50));

        foreach (var e in errors)
        {
            sb.AppendLine($"[{e.FormattedTime}] [{e.Category}] {e.Message}");
            if (e.HasDetails)
            {
                sb.AppendLine($"Details: {e.Details}");
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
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
                    var list = JsonSerializer.Deserialize<List<AppErrorLogEntry>>(json);
                    if (list != null)
                    {
                        _entries.Clear();
                        _entries.AddRange(list);
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppErrorLogService] LoadEntriesFromDisk error: {ex.Message}");
        }

        try
        {
            object? val = Interop.ExecuteJavaScript("localStorage.getItem($0)", LogStorageKey);
            if (val is string s && !string.IsNullOrWhiteSpace(s))
            {
                var list = JsonSerializer.Deserialize<List<AppErrorLogEntry>>(s);
                if (list != null)
                {
                    _entries.Clear();
                    _entries.AddRange(list);
                }
            }
        }
        catch { }
    }

    private static void SaveEntriesToDisk()
    {
        try
        {
            var json = JsonSerializer.Serialize(_entries);
            var dir = OfflineDataService.GetSettingsDirectory();
            if (!string.IsNullOrEmpty(dir))
            {
                var file = Path.Combine(dir, LogFilename);
                File.WriteAllText(file, json);
            }

            try
            {
                if (System.Windows.Application.Current?.RootVisual?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
                {
                    dispatcher.BeginInvoke(() =>
                    {
                        try { Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", LogStorageKey, json); } catch { }
                    });
                }
                else
                {
                    Interop.ExecuteJavaScriptVoid("localStorage.setItem($0, $1)", LogStorageKey, json);
                }
            }
            catch { }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppErrorLogService] SaveEntriesToDisk error: {ex.Message}");
        }
    }

    private static void NotifyChanged()
    {
        try
        {
            if (System.Windows.Application.Current?.RootVisual?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(() => ErrorsChanged?.Invoke(null, EventArgs.Empty));
            }
            else
            {
                ErrorsChanged?.Invoke(null, EventArgs.Empty);
            }
        }
        catch { }
    }
}
