using System;
using System.Diagnostics;
using OpenSilver;

namespace PointedHorizons.Services;

/// <summary>
/// Service for managing MapTiler Cloud API key configuration and weather overlay settings.
/// </summary>
public static class MapTilerService
{
    private static string? _apiKey;
    private static bool _loaded;

    public static event EventHandler? ApiKeyChanged;

    /// <summary>
    /// Gets or sets the MapTiler Cloud API key.
    /// </summary>
    public static string? ApiKey
    {
        get
        {
            EnsureLoaded();
            return _apiKey;
        }
        set
        {
            var trimmed = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (_apiKey != trimmed)
            {
                _apiKey = trimmed;
                AppSettingsService.SaveMapTilerApiKey(trimmed);
                TurnOffAllOverlays();
                ApiKeyChanged?.Invoke(null, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Returns true if a MapTiler API key has been configured.
    /// </summary>
    public static bool IsConfigured
    {
        get
        {
            EnsureLoaded();
            return !string.IsNullOrWhiteSpace(_apiKey);
        }
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;

        var loaded = AppSettingsService.LoadMapTilerApiKey();
        if (loaded != null)
        {
            _apiKey = loaded;
            _loaded = true;
        }
        else if (OperatingSystem.IsBrowser())
        {
            try
            {
                object? test = Interop.ExecuteJavaScript("typeof localStorage !== 'undefined' ? 'ok' : 'no'");
                if (test?.ToString() == "ok")
                {
                    _loaded = true;
                    // If API key is blank when the program starts, turn off all weather layers
                    TurnOffAllOverlays();
                }
            }
            catch { }
        }
        else
        {
            _loaded = true;
            // If API key is blank when the program starts, turn off all weather layers
            TurnOffAllOverlays();
        }
    }

    /// <summary>
    /// Turns off all MapTiler weather overlays and updates persistent storage.
    /// </summary>
    public static void TurnOffAllOverlays()
    {
        string[] overlays = ["temperature", "wind", "radar", "precipitation", "clouds", "pressure"];
        foreach (var o in overlays)
        {
            SetOverlayVisible(o, false);
        }
    }

    public static bool GetOverlayVisible(string overlayType)
    {
        return AppSettingsService.LoadWeatherOverlayVisible(overlayType);
    }

    public static void SetOverlayVisible(string overlayType, bool visible)
    {
        AppSettingsService.SaveWeatherOverlayVisible(overlayType, visible);
    }
}
