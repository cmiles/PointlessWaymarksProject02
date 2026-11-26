using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using PointedHorizons.Models;

namespace PointedHorizons.Services;

/// <summary>
/// Ray tracing engine that computes the visible mountain horizon skyline,
/// layered depth ridges, and prominent high points from an observer's perspective
/// using SRTM DEM elevation data with Earth curvature and atmospheric refraction.
/// </summary>
public static class HorizonRayTracer
{
    private const double EarthRadiusM = 6_371_000.0;
    private const double RefractionK = 0.14; // Standard atmospheric refraction
    private static readonly double EffectiveEarthRadiusM = EarthRadiusM / (1.0 - RefractionK);


    /// <summary>
    /// Renders a horizon scene from observer coordinates and viewing direction.
    /// </summary>
    public static HorizonSceneData TraceScene(
        double observerLat,
        double observerLon,
        double observerElevationM,
        double azimuthCenter,
        double fieldOfView,
        double maxDistanceKm = 70.0,
        int rayCount = 1800,
        IReadOnlyList<DemPeakRecord>? candidatePeaks = null)
    {
        var sw = Stopwatch.StartNew();

        var eyeElevationM = observerElevationM + 2.0; // 2m above ground

        var profilePoints = new List<HorizonProfilePoint>(rayCount);

        // 14 depth layers for multi-ridge perspective shading (rich topography aesthetic)
        const int numLayers = 14;
        var layers = new List<HorizonProfilePoint>[numLayers];
        for (var l = 0; l < numLayers; l++)
        {
            layers[l] = new List<HorizonProfilePoint>(rayCount);
        }

        var minAlt = double.MaxValue;
        var maxAlt = double.MinValue;
        var usedTiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var cosLat = Math.Max(0.01, Math.Cos(observerLat * Math.PI / 180.0));
        const double metersPerDegreeLat = 111_320.0;
        var metersPerDegreeLon = metersPerDegreeLat * cosLat;

        // Trace the complete 360° cylindrical panorama around the observer location
        for (var i = 0; i < rayCount; i++)
        {
            var rayAzimuth = (i / (double)rayCount) * 360.0;

            var azRad = rayAzimuth * Math.PI / 180.0;
            var sinAz = Math.Sin(azRad);
            var cosAz = Math.Cos(azRad);

            var maxAngleAll = -90.0;
            double bestDistAll = 0;
            double bestElevAll = 0;
            var bestLatAll = observerLat;
            var bestLonAll = observerLon;

            var maxAngleBands = new double[numLayers];
            var distBands = new double[numLayers];
            var elevBands = new double[numLayers];
            for (var l = 0; l < numLayers; l++)
            {
                maxAngleBands[l] = -90.0;
            }

            // Step through distances: close (high detail), medium, and far
            var d = 40.0; // Start at 40 meters
            var maxDistM = maxDistanceKm * 1000.0;

            while (d <= maxDistM)
            {
                double step;
                if (d < 3000) step = 40.0;
                else if (d < 10000) step = 80.0;
                else if (d < 25000) step = 140.0;
                else if (d < 50000) step = 220.0;
                else step = 320.0;

                var dy = d * cosAz;
                var dx = d * sinAz;

                var lat = observerLat + (dy / metersPerDegreeLat);
                var lon = observerLon + (dx / metersPerDegreeLon);

                var tileKey = HgtTile.GetTileKey(lat, lon);
                usedTiles.Add(tileKey);

                var elev = DemService.GetElevation(lat, lon);
                if (elev.HasValue)
                {
                    var curDrop = (d * d) / (2.0 * EffectiveEarthRadiusM);
                    var altAngle = Math.Atan2(elev.Value - eyeElevationM - curDrop, d) * (180.0 / Math.PI);

                    if (altAngle > maxAngleAll)
                    {
                        maxAngleAll = altAngle;
                        bestDistAll = d;
                        bestElevAll = elev.Value;
                        bestLatAll = lat;
                        bestLonAll = lon;
                    }

                    var band = d switch
                    {
                        <= 1500 => 0, // Immediate Foreground (<1.5 km)
                        <= 3000 => 1, // Near Foreground (1.5-3 km)
                        <= 5000 => 2, // Close Ridges (3-5 km)
                        <= 8000 => 3, // Near Midground (5-8 km)
                        <= 12000 => 4, // Inner Midground (8-12 km)
                        <= 17000 => 5, // Midground (12-17 km)
                        <= 23000 => 6, // Outer Midground (17-23 km)
                        <= 30000 => 7, // Near Far Range (23-30 km)
                        <= 39000 => 8, // Far Range (30-39 km)
                        <= 50000 => 9, // Distant Range (39-50 km)
                        <= 64000 => 10, // Distant Mountains (50-64 km)
                        <= 80000 => 11, // Far Skyline (64-80 km)
                        <= 100000 => 12, // Outer Skyline (80-100 km)
                        _ => 13 // Deep Skyline (>100 km)
                    };

                    if (altAngle > maxAngleBands[band])
                    {
                        maxAngleBands[band] = altAngle;
                        distBands[band] = d;
                        elevBands[band] = elev.Value;
                    }
                }

                d += step;
            }

            if (maxAngleAll <= -89.0)
            {
                // Fallback to geometric horizon if no terrain found
                maxAngleAll = -Math.Sqrt(2.0 * eyeElevationM / EffectiveEarthRadiusM) * (180.0 / Math.PI);
                bestDistAll = Math.Sqrt(2.0 * eyeElevationM * EffectiveEarthRadiusM);
                bestElevAll = 0;
            }

            minAlt = Math.Min(minAlt, maxAngleAll);
            maxAlt = Math.Max(maxAlt, maxAngleAll);

            var distBand = bestDistAll <= 6000 ? 0 : (bestDistAll <= 18000 ? 1 : (bestDistAll <= 42000 ? 2 : 3));

            var point = new HorizonProfilePoint
            {
                Azimuth = Math.Round(rayAzimuth, 2),
                AltitudeAngle = Math.Round(maxAngleAll, 2),
                DistanceKm = Math.Round(bestDistAll / 1000.0, 1),
                ElevationM = Math.Round(bestElevAll, 0),
                Lat = Math.Round(bestLatAll, 5),
                Lon = Math.Round(bestLonAll, 5),
                DistanceBand = distBand
            };

            profilePoints.Add(point);

            for (var l = 0; l < numLayers; l++)
            {
                layers[l].Add(new HorizonProfilePoint
                {
                    Azimuth = Math.Round(rayAzimuth, 2),
                    AltitudeAngle = Math.Round(maxAngleBands[l] > -89.0 ? maxAngleBands[l] : -15.0, 2),
                    DistanceKm = Math.Round(distBands[l] / 1000.0, 1),
                    ElevationM = Math.Round(elevBands[l], 0)
                });
            }
        }

        string[] bandLabels =
        [
            "Immediate Foreground (<1.5 km)",
            "Near Foreground (1.5-3 km)",
            "Close Ridges (3-5 km)",
            "Near Midground (5-8 km)",
            "Inner Midground (8-12 km)",
            "Midground (12-17 km)",
            "Outer Midground (17-23 km)",
            "Near Far Range (23-30 km)",
            "Far Range (30-39 km)",
            "Distant Range (39-50 km)",
            "Distant Mountains (50-64 km)",
            "Far Skyline (64-80 km)",
            "Outer Skyline (80-100 km)",
            "Deep Skyline (>100 km)"
        ];

        var ridgeLayersList = new List<HorizonRidgeLayer>(numLayers);
        for (var l = 0; l < numLayers; l++)
        {
            ridgeLayersList.Add(new HorizonRidgeLayer
            {
                LayerIndex = l,
                Label = bandLabels[l],
                Points = layers[l]
            });
        }

        // Peak and High Point Detection using DEM companion .peaks.gpx files & intermediate ridge maxima
        // Ensure any tiles used along the rays have their companion peaks loaded (either from cache, disk, or remote download)
        foreach (var tileKey in usedTiles)
        {
            if (!DemService.IsPeaksLoaded(tileKey))
            {
                try
                {
                    DemService.GetOrLoadPeaksAsync(tileKey).GetAwaiter().GetResult();
                }
                catch { }
            }
        }

        var candidateList = new List<DemPeakRecord>();
        if (candidatePeaks is { Count: > 0 })
        {
            candidateList.AddRange(candidatePeaks);
        }
        else
        {
            candidateList.AddRange(DemService.GetAllLoadedPeaks());
            if (candidateList.Count == 0)
            {
                candidateList.AddRange(DemService.GetLoadedPeaksForTiles(usedTiles));
            }
        }

        // Include waypoints from GPX files marked 'In Horizon View'
        try
        {
            var horizonTracks = TrackIndexService.GetTracksInHorizonView();
            foreach (var track in horizonTracks)
            {
                if (track.Waypoints is not { Count: > 0 }) continue;

                foreach (var wpt in track.Waypoints)
                {
                    // Handle elevation:
                    // 1. If waypoint has valid elevation > 0, use it.
                    // 2. If missing, null, or <= 0, sample the local DEM elevation raster at the waypoint coordinates.
                    double eleM = 0;
                    if (wpt.ElevationM.HasValue && wpt.ElevationM.Value > 0)
                    {
                        eleM = wpt.ElevationM.Value;
                    }
                    else
                    {
                        var sampled = DemService.GetElevation(wpt.Latitude, wpt.Longitude);
                        if (sampled.HasValue && sampled.Value > 0)
                        {
                            eleM = sampled.Value;
                        }
                    }

                    if (eleM > 0)
                    {
                        var wptName = !string.IsNullOrWhiteSpace(wpt.Name) ? wpt.Name.Trim() : "Waypoint";
                        candidateList.Add(new DemPeakRecord
                        {
                            Name = wptName,
                            Lat = wpt.Latitude,
                            Lon = wpt.Longitude,
                            Ele = eleM
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[HorizonRayTracer] Error adding GPX horizon waypoints: {ex.Message}");
        }

        var peaks = DetectPeaks(profilePoints, observerLat, observerLon, eyeElevationM, maxDistanceKm,
            candidateList, ridgeLayersList);

        sw.Stop();

        return new HorizonSceneData
        {
            ObserverLat = observerLat,
            ObserverLon = observerLon,
            ObserverElevationM = observerElevationM,
            AzimuthCenter = azimuthCenter,
            FieldOfView = fieldOfView,
            MinAltitude = Math.Floor(minAlt - 1.5),
            MaxAltitude = Math.Ceiling(maxAlt + 3.0),
            ProfilePoints = profilePoints,
            Peaks = peaks,
            RidgeLayers = ridgeLayersList,
            TileKeysUsed = [.. usedTiles.OrderBy(t => t)],
            CalculationTimeMs = sw.Elapsed.TotalMilliseconds
        };
    }

    /// <summary>
    /// Identifies all visible points from companion peak files (.peaks.gpx) and included GPX waypoints.
    /// Draws labels for all visible points regardless of whether they are a local maxima or intermediate point or not.
    /// </summary>
    private static List<HorizonPeak> DetectPeaks(
        List<HorizonProfilePoint> points,
        double observerLat,
        double observerLon,
        double eyeElevationM,
        double maxDistanceKm,
        IReadOnlyList<DemPeakRecord>? candidatePeaks,
        IReadOnlyList<HorizonRidgeLayer>? ridgeLayers = null)
    {
        var visiblePeaks = new List<HorizonPeak>();
        if (points.Count < 5) return visiblePeaks;

        // Collect all distinct named candidate points from the companion peak/point files
        var allCandidates = new List<DemPeakRecord>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (candidatePeaks is { Count: > 0 })
        {
            for (var i = 0; i < candidatePeaks.Count; i++)
            {
                var p = candidatePeaks[i];
                if (string.IsNullOrWhiteSpace(p.Name)) continue;
                var trimmed = p.Name.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^(Ridge|Summit)\s+\d+$",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;

                var key = $"{trimmed}_{Math.Round(p.Lat, 4)}_{Math.Round(p.Lon, 4)}";
                if (seenKeys.Add(key))
                {
                    allCandidates.Add(p);
                }
            }

            // If filtering out "Ridge " / "Summit " left 0 candidates, but candidatePeaks had items,
            // don't discard them - keep them since they are the only points available.
            if (allCandidates.Count == 0)
            {
                for (var i = 0; i < candidatePeaks.Count; i++)
                {
                    var p = candidatePeaks[i];
                    if (string.IsNullOrWhiteSpace(p.Name)) continue;
                    var key = $"{p.Name.Trim()}_{Math.Round(p.Lat, 4)}_{Math.Round(p.Lon, 4)}";
                    if (seenKeys.Add(key))
                    {
                        allCandidates.Add(p);
                    }
                }
            }
        }

        // If no companion peak/point files are present on the device, fall back to prominent
        // skyline summits detected from ray-traced profile points so the view is never empty with 0 peaks.
        if (allCandidates.Count == 0)
        {
            var n = points.Count;
            var window = Math.Max(3, n / 72); // ~5° azimuth window on either side

            for (var i = 0; i < n; i++)
            {
                var pt = points[i];
                if (pt.ElevationM <= 0 || pt.DistanceKm < 0.2) continue;

                var isLocalMax = true;
                var minNeighborAlt = double.MaxValue;

                for (var offset = -window; offset <= window; offset++)
                {
                    if (offset == 0) continue;
                    var neighborIdx = (i + offset + n) % n;
                    var neighborAlt = points[neighborIdx].AltitudeAngle;
                    if (neighborAlt > pt.AltitudeAngle)
                    {
                        isLocalMax = false;
                        break;
                    }
                    if (neighborAlt < minNeighborAlt)
                    {
                        minNeighborAlt = neighborAlt;
                    }
                }

                if (isLocalMax && (pt.AltitudeAngle - minNeighborAlt) >= 0.12)
                {
                    var elevFt = Math.Round(pt.ElevationM * 3.28084);
                    visiblePeaks.Add(new HorizonPeak
                    {
                        Name = $"Peak {elevFt:N0}'",
                        ElevationM = Math.Round(pt.ElevationM, 0),
                        DistanceKm = Math.Round(pt.DistanceKm, 1),
                        Azimuth = Math.Round(pt.Azimuth, 1),
                        AltitudeAngle = Math.Round(pt.AltitudeAngle, 2),
                        ProminenceM = Math.Round((pt.AltitudeAngle - minNeighborAlt) * 100, 0),
                        Lat = pt.Lat,
                        Lon = pt.Lon,
                        IsSkyline = true
                    });
                }
            }

            var filteredFallback = new List<HorizonPeak>();
            foreach (var p in visiblePeaks.OrderByDescending(p => p.ElevationM))
            {
                if (!filteredFallback.Any(f => AngularDistance(f.Azimuth, p.Azimuth) < 3.0))
                {
                    filteredFallback.Add(p);
                }
            }

            return [.. filteredFallback.OrderBy(p => p.Azimuth)];
        }

        var cosObsLat = Math.Cos(observerLat * Math.PI / 180.0);

        // Evaluate visibility for every point in the peak/point file
        for (var c = 0; c < allCandidates.Count; c++)
        {
            var cand = allCandidates[c];

            var dLat = (cand.Lat - observerLat) * 111.32;
            var dLon = (cand.Lon - observerLon) * 111.32 * cosObsLat;
            var distKm = Math.Sqrt(dLat * dLat + dLon * dLon);

            // Skip if observer is right on the feature (< 100m) or beyond horizon max distance
            if (distKm < 0.1 || distKm > maxDistanceKm) continue;

            var az = CalculateBearing(observerLat, observerLon, cand.Lat, cand.Lon);
            var skylineAlt = InterpolateSkylineAltitude(points, az);

            // Determine elevation of the feature
            var targetElev = cand.Ele > 0 ? cand.Ele : (DemService.GetElevation(cand.Lat, cand.Lon) ?? 0);
            if (targetElev <= 0) continue;

            // Calculate visual altitude angle accounting for Earth curvature and refraction
            var dM = distKm * 1000.0;
            var curDrop = (dM * dM) / (2.0 * EffectiveEarthRadiusM);
            var candAltAngle = Math.Atan2(targetElev - eyeElevationM - curDrop, dM) * (180.0 / Math.PI);

            // 1. Skyline visibility: point sits at or above the skyline silhouette
            var isSkyline = candAltAngle >= skylineAlt - 0.25;

            // 2. Line of sight visibility: if below the skyline, verify no closer terrain blocks the view
            var isVisible = isSkyline || IsPeakLineOfSightClear(observerLat, observerLon, eyeElevationM, cand.Lat,
                cand.Lon, targetElev, candAltAngle, dM);

            if (isVisible)
            {
                // Prevent duplicate markers if a summit is cataloged multiple times within close proximity
                var existing = visiblePeaks.FirstOrDefault(v =>
                    v.Name.Equals(cand.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    (Math.Abs(v.DistanceKm - distKm) < 5.0 || AngularDistance(v.Azimuth, az) < 3.0));

                if (existing != null)
                {
                    if (targetElev > existing.ElevationM)
                    {
                        visiblePeaks.Remove(existing);
                        visiblePeaks.Add(new HorizonPeak
                        {
                            Name = cand.Name.Trim(),
                            ElevationM = Math.Round(targetElev, 0),
                            DistanceKm = Math.Round(distKm, 1),
                            Azimuth = Math.Round(az, 1),
                            AltitudeAngle =
                                Math.Round(isSkyline ? Math.Max(candAltAngle, skylineAlt) : candAltAngle, 2),
                            ProminenceM = 0,
                            Lat = cand.Lat,
                            Lon = cand.Lon,
                            IsSkyline = isSkyline
                        });
                    }
                }
                else
                {
                    visiblePeaks.Add(new HorizonPeak
                    {
                        Name = cand.Name.Trim(),
                        ElevationM = Math.Round(targetElev, 0),
                        DistanceKm = Math.Round(distKm, 1),
                        Azimuth = Math.Round(az, 1),
                        AltitudeAngle = Math.Round(isSkyline ? Math.Max(candAltAngle, skylineAlt) : candAltAngle, 2),
                        ProminenceM = 0,
                        Lat = cand.Lat,
                        Lon = cand.Lon,
                        IsSkyline = isSkyline
                    });
                }
            }
        }

        // Return all visible points from the peak/point files sorted around the 360° horizon
        return [.. visiblePeaks.OrderBy(p => p.Azimuth)];
    }

    /// <summary>
    /// Performs a fast targeted line-of-sight test from observer to candidate summit,
    /// verifying that no intermediate terrain obstructs the view.
    /// </summary>
    private static bool IsPeakLineOfSightClear(
        double observerLat,
        double observerLon,
        double eyeElevationM,
        double peakLat,
        double peakLon,
        double peakElevM,
        double targetAltAngle,
        double targetDistM)
    {
        // Step along line from observer to peak at ~140m intervals
        var steps = (int)Math.Max(5, targetDistM / 140.0);
        var dLat = (peakLat - observerLat);
        var dLon = (peakLon - observerLon);

        for (var s = 1; s < steps - 1; s++) // Stop before reaching the peak summit itself
        {
            var frac = (double)s / steps;
            var curDistM = frac * targetDistM;
            var curLat = observerLat + frac * dLat;
            var curLon = observerLon + frac * dLon;

            var elev = DemService.GetElevation(curLat, curLon);
            if (elev.HasValue)
            {
                var drop = (curDistM * curDistM) / (2.0 * EffectiveEarthRadiusM);
                var terrainAlt = Math.Atan2(elev.Value - eyeElevationM - drop, curDistM) * (180.0 / Math.PI);

                if (terrainAlt > targetAltAngle + 0.05)
                {
                    return false; // Obstructed by closer terrain
                }
            }
        }

        return true; // Direct line of sight is clear
    }

    private static double CalculateBearing(double lat1, double lon1, double lat2, double lon2)
    {
        var lat1Rad = lat1 * Math.PI / 180.0;
        var lat2Rad = lat2 * Math.PI / 180.0;
        var dLonRad = (lon2 - lon1) * Math.PI / 180.0;

        var y = Math.Sin(dLonRad) * Math.Cos(lat2Rad);
        var x = Math.Cos(lat1Rad) * Math.Sin(lat2Rad) -
                Math.Sin(lat1Rad) * Math.Cos(lat2Rad) * Math.Cos(dLonRad);

        var brg = Math.Atan2(y, x) * (180.0 / Math.PI);
        return NormalizeAngle(brg);
    }

    private static double InterpolateSkylineAltitude(List<HorizonProfilePoint> points, double az)
    {
        if (points.Count == 0) return -90.0;

        var step = 360.0 / points.Count;
        var idx = (int)Math.Floor(NormalizeAngle(az) / step);
        if (idx < 0) idx = 0;
        if (idx >= points.Count) idx = points.Count - 1;

        var nextIdx = (idx + 1) % points.Count;
        var fraction = (NormalizeAngle(az) - (idx * step)) / step;

        return points[idx].AltitudeAngle + fraction * (points[nextIdx].AltitudeAngle - points[idx].AltitudeAngle);
    }

    private static double AngularDistance(double a, double b)
    {
        var diff = Math.Abs(a - b) % 360.0;
        return diff > 180.0 ? 360.0 - diff : diff;
    }

    private static double NormalizeAngle(double angle)
    {
        angle %= 360.0;
        if (angle < 0) angle += 360.0;
        return angle;
    }

    public record struct FarthestVisiblePoint(double Lat, double Lon, double DistanceKm, double ElevationM);

    /// <summary>
    /// Traces a single ray along a given bearing out to maxDistanceKm and identifies
    /// the farthest visible land feature (unobstructed terrain point with line-of-sight from the observer).
    /// Returns null if no terrain point beyond the minimum threshold (1.5 km) is visible.
    /// </summary>
    public static FarthestVisiblePoint? FindFarthestVisibleLandFeature(
        double observerLat,
        double observerLon,
        double eyeElevationM,
        double bearingDeg,
        double maxDistanceKm = 300.0)
    {
        const double R = 6371.0;
        var bRad = bearingDeg * Math.PI / 180.0;
        var latRad = observerLat * Math.PI / 180.0;
        var lonRad = observerLon * Math.PI / 180.0;
        var sinLat = Math.Sin(latRad);
        var cosLat = Math.Cos(latRad);
        var sinB = Math.Sin(bRad);
        var cosB = Math.Cos(bRad);

        var maxDistM = maxDistanceKm * 1000.0;
        var maxAngle = -90.0;

        double bestDistM = 0;
        double bestLat = 0;
        double bestLon = 0;
        double bestElev = 0;

        // Minimum distance to count as a distinct land feature (1.5 km)
        const double minFeatureDistM = 1500.0;

        var d = 60.0; // Start at 60 meters
        while (d <= maxDistM)
        {
            double step;
            if (d < 3000) step = 40.0;
            else if (d < 10000) step = 80.0;
            else if (d < 30000) step = 140.0;
            else if (d < 70000) step = 200.0;
            else if (d < 150000) step = 300.0;
            else step = 450.0;

            var dByR = (d / 1000.0) / R;
            var sinD = Math.Sin(dByR);
            var cosD = Math.Cos(dByR);

            var ptLatRad = Math.Asin(sinLat * cosD + cosLat * sinD * cosB);
            var ptLonRad = lonRad + Math.Atan2(sinB * sinD * cosLat, cosD - sinLat * Math.Sin(ptLatRad));

            var ptLat = ptLatRad * 180.0 / Math.PI;
            var ptLon = ptLonRad * 180.0 / Math.PI;

            var elev = DemService.GetElevation(ptLat, ptLon);
            if (elev.HasValue)
            {
                var curDrop = (d * d) / (2.0 * EffectiveEarthRadiusM);
                var altAngle = Math.Atan2(elev.Value - eyeElevationM - curDrop, d) * (180.0 / Math.PI);

                if (altAngle > maxAngle)
                {
                    maxAngle = altAngle;

                    if (d >= minFeatureDistM)
                    {
                        bestDistM = d;
                        bestLat = ptLat;
                        bestLon = ptLon;
                        bestElev = elev.Value;
                    }
                }
            }

            d += step;
        }

        if (bestDistM >= minFeatureDistM)
        {
            return new FarthestVisiblePoint(bestLat, bestLon, Math.Round(bestDistM / 1000.0, 2),
                Math.Round(bestElev, 1));
        }

        return null;
    }
}