using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PointedHorizons.Models;

/// <summary>
/// A named mountain peak or highpoint loaded from an .hgt companion .peaks.json or .points.json file.
/// </summary>
public class DemPeakRecord
{
    private string _name = string.Empty;
    private double _lat;
    private double _lon;
    private double _ele;

    [JsonPropertyName("name")]
    public string Name
    {
        get => _name;
        set => _name = value ?? string.Empty;
    }

    [JsonPropertyName("lat")]
    public double Lat
    {
        get => _lat;
        set => _lat = value;
    }

    [JsonPropertyName("latitude")]
    public double Latitude
    {
        get => _lat;
        set { if (_lat == 0) _lat = value; }
    }

    [JsonPropertyName("lon")]
    public double Lon
    {
        get => _lon;
        set => _lon = value;
    }

    [JsonPropertyName("longitude")]
    public double Longitude
    {
        get => _lon;
        set { if (_lon == 0) _lon = value; }
    }

    [JsonPropertyName("lng")]
    public double Lng
    {
        get => _lon;
        set { if (_lon == 0) _lon = value; }
    }

    [JsonPropertyName("ele")]
    public double Ele
    {
        get => _ele;
        set => _ele = value;
    }

    [JsonPropertyName("elevation")]
    public double Elevation
    {
        get => _ele;
        set { if (_ele == 0) _ele = value; }
    }

    [JsonPropertyName("alt")]
    public double Alt
    {
        get => _ele;
        set { if (_ele == 0) _ele = value; }
    }
}

/// <summary>
/// Root structure of a 1°x1° .peaks.json or .points.json companion file.
/// </summary>
public class DemTilePeaks
{
    [JsonPropertyName("tile")]
    public string Tile { get; set; } = string.Empty;

    [JsonPropertyName("peakCount")]
    public int PeakCount { get; set; }

    [JsonPropertyName("peaks")]
    public List<DemPeakRecord> Peaks { get; set; } = [];

    [JsonPropertyName("points")]
    public List<DemPeakRecord>? Points { get; set; }
}

public class HorizonProfilePoint
{
    public double Azimuth { get; set; }
    public double AltitudeAngle { get; set; }
    public double DistanceKm { get; set; }
    public double ElevationM { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public int DistanceBand { get; set; } // 0: <10km, 1: 10-25km, 2: 25-50km, 3: >50km
}

public class HorizonPeak
{
    public string Name { get; set; } = string.Empty;
    public double ElevationM { get; set; }
    public double ElevationFt => ElevationM * 3.28084;
    public double DistanceKm { get; set; }
    public double DistanceMi => DistanceKm * 0.621371;
    public double Azimuth { get; set; }
    public double AltitudeAngle { get; set; }
    public double ProminenceM { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public bool IsSkyline { get; set; } = true;
}

public class HorizonRidgeLayer
{
    public int LayerIndex { get; set; }
    public string Label { get; set; } = string.Empty;
    public List<HorizonProfilePoint> Points { get; set; } = [];
}

public class HorizonSceneData
{
    public double ObserverLat { get; set; }
    public double ObserverLon { get; set; }
    public double ObserverElevationM { get; set; }
    public double ObserverElevationFt => ObserverElevationM * 3.28084;
    public string ObserverName { get; set; } = string.Empty;

    public double AzimuthCenter { get; set; }
    public double FieldOfView { get; set; } // e.g. 60, 90, 120, 360
    public double MinAltitude { get; set; } = -5.0;
    public double MaxAltitude { get; set; } = 15.0;

    public List<HorizonProfilePoint> ProfilePoints { get; set; } = [];
    public List<HorizonPeak> Peaks { get; set; } = [];
    public List<HorizonRidgeLayer> RidgeLayers { get; set; } = [];
    public List<string> TileKeysUsed { get; set; } = [];
    public double CalculationTimeMs { get; set; }
    public CelestialDayData? Celestial { get; set; }
}
