#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using PointedWaymarks.Models;

namespace PointedWaymarks.Services
{
    public static class ElevationBufferService
    {
        public const double DefaultBufferMeters = 500.0;

        private readonly struct ProjectedPoint
        {
            public readonly double DistanceAlongTrackMeters;
            public readonly double DistanceToWaypointMeters;
            public readonly double ElevationMeters;

            public ProjectedPoint(double distAlongTrack, double distToWpt, double elevation)
            {
                DistanceAlongTrackMeters = distAlongTrack;
                DistanceToWaypointMeters = distToWpt;
                ElevationMeters = elevation;
            }
        }

        /// <summary>
        /// Finds all waypoints located within a specified buffer distance from the track polyline.
        /// When a track passes near a waypoint multiple times (e.g. an out-and-back hike or multiple loops),
        /// creates a marker for EACH pass encounter so that waypoints show each time the track goes past them.
        /// </summary>
        public static List<WaypointElevationMarker> FindNearbyWaypointsForElevationProfile(
            TrackModel track,
            IEnumerable<WaypointModel> waypoints,
            double bufferMeters = DefaultBufferMeters)
        {
            var markers = new List<WaypointElevationMarker>();
            if (track == null || track.Points.Count < 2 || waypoints == null)
            {
                return markers;
            }

            var points = track.Points;
            int pointCount = points.Count;

            // Adaptive prominence and separation thresholds based on track scale and buffer size
            double minProminence = Math.Min(
                Math.Max(40.0, track.TotalDistanceMeters * 0.15),
                Math.Max(250.0, bufferMeters * 0.55));

            double minTrackSeparation = Math.Min(
                Math.Max(100.0, track.TotalDistanceMeters * 0.05),
                Math.Max(300.0, bufferMeters * 0.6));

            foreach (var wpt in waypoints)
            {
                // 1. Calculate projections across all track segments
                var samples = new List<ProjectedPoint>(pointCount);
                double globalMinDistance = double.MaxValue;

                for (int i = 0; i < pointCount - 1; i++)
                {
                    var pA = points[i];
                    var pB = points[i + 1];

                    double dx = pB.Longitude - pA.Longitude;
                    double dy = pB.Latitude - pA.Latitude;
                    double lenSq = dx * dx + dy * dy;

                    double t = 0;
                    if (lenSq > 1e-14)
                    {
                        t = ((wpt.Longitude - pA.Longitude) * dx + (wpt.Latitude - pA.Latitude) * dy) / lenSq;
                        t = Math.Clamp(t, 0.0, 1.0);
                    }

                    double projLon = pA.Longitude + t * dx;
                    double projLat = pA.Latitude + t * dy;

                    double d = TrackModel.HaversineMeters(wpt.Latitude, wpt.Longitude, projLat, projLon);
                    if (d < globalMinDistance)
                    {
                        globalMinDistance = d;
                    }

                    double segLen = pB.DistanceFromStart - pA.DistanceFromStart;
                    double distAlongTrack = pA.DistanceFromStart + t * segLen;

                    double projectedEle;
                    if (!wpt.ElevationInMeters.HasValue)
                    {
                        double eleA = pA.Elevation ?? 0;
                        double eleB = pB.Elevation ?? eleA;
                        projectedEle = eleA + t * (eleB - eleA);
                    }
                    else
                    {
                        projectedEle = wpt.ElevationInMeters.Value;
                    }

                    samples.Add(new ProjectedPoint(distAlongTrack, d, projectedEle));
                }

                // Also check last track point as end sample
                var lastPt = points[pointCount - 1];
                double lastD = TrackModel.HaversineMeters(wpt.Latitude, wpt.Longitude, lastPt.Latitude, lastPt.Longitude);
                if (lastD < globalMinDistance) globalMinDistance = lastD;
                samples.Add(new ProjectedPoint(lastPt.DistanceFromStart, lastD, wpt.ElevationInMeters ?? (lastPt.Elevation ?? 0)));

                wpt.DistanceToSelectedTrackMeters = globalMinDistance < double.MaxValue ? globalMinDistance : null;

                if (globalMinDistance > bufferMeters || samples.Count == 0)
                {
                    continue;
                }

                // 2. Identify candidate passes using topological valley prominence
                var candidates = new List<ProjectedPoint>();
                int sampleCount = samples.Count;

                // Check start of track (sample 0)
                if (samples[0].DistanceToWaypointMeters <= bufferMeters)
                {
                    double rightPeak = samples[0].DistanceToWaypointMeters;
                    for (int j = 1; j < sampleCount; j++)
                    {
                        if (samples[j].DistanceToWaypointMeters < samples[0].DistanceToWaypointMeters)
                            break;
                        if (samples[j].DistanceToWaypointMeters > rightPeak)
                            rightPeak = samples[j].DistanceToWaypointMeters;
                    }
                    if ((rightPeak - samples[0].DistanceToWaypointMeters) >= minProminence)
                    {
                        candidates.Add(samples[0]);
                    }
                }

                // Check interior local minima
                for (int i = 1; i < sampleCount - 1; i++)
                {
                    var cur = samples[i];
                    if (cur.DistanceToWaypointMeters > bufferMeters) continue;

                    if (cur.DistanceToWaypointMeters <= samples[i - 1].DistanceToWaypointMeters &&
                        cur.DistanceToWaypointMeters <= samples[i + 1].DistanceToWaypointMeters)
                    {
                        double leftPeak = cur.DistanceToWaypointMeters;
                        for (int j = i - 1; j >= 0; j--)
                        {
                            if (samples[j].DistanceToWaypointMeters < cur.DistanceToWaypointMeters)
                                break;
                            if (samples[j].DistanceToWaypointMeters > leftPeak)
                                leftPeak = samples[j].DistanceToWaypointMeters;
                        }

                        double rightPeak = cur.DistanceToWaypointMeters;
                        for (int j = i + 1; j < sampleCount; j++)
                        {
                            if (samples[j].DistanceToWaypointMeters < cur.DistanceToWaypointMeters)
                                break;
                            if (samples[j].DistanceToWaypointMeters > rightPeak)
                                rightPeak = samples[j].DistanceToWaypointMeters;
                        }

                        double prom = Math.Min(leftPeak - cur.DistanceToWaypointMeters, rightPeak - cur.DistanceToWaypointMeters);
                        if (prom >= minProminence)
                        {
                            candidates.Add(cur);
                        }
                    }
                }

                // Check end of track (last sample)
                var lastSample = samples[sampleCount - 1];
                if (lastSample.DistanceToWaypointMeters <= bufferMeters)
                {
                    double leftPeak = lastSample.DistanceToWaypointMeters;
                    for (int j = sampleCount - 2; j >= 0; j--)
                    {
                        if (samples[j].DistanceToWaypointMeters < lastSample.DistanceToWaypointMeters)
                            break;
                        if (samples[j].DistanceToWaypointMeters > leftPeak)
                            leftPeak = samples[j].DistanceToWaypointMeters;
                    }
                    if ((leftPeak - lastSample.DistanceToWaypointMeters) >= minProminence)
                    {
                        candidates.Add(lastSample);
                    }
                }

                // Fallback guarantee: if within buffer but no prominent valley was detected (e.g. track stayed within buffer the whole time)
                if (candidates.Count == 0 && globalMinDistance <= bufferMeters)
                {
                    var best = samples.OrderBy(s => s.DistanceToWaypointMeters).FirstOrDefault();
                    candidates.Add(best);
                }

                // 3. Sort candidates by distance along track and merge nearby switchbacks
                candidates.Sort((a, b) => a.DistanceAlongTrackMeters.CompareTo(b.DistanceAlongTrackMeters));

                var merged = new List<ProjectedPoint>();
                foreach (var c in candidates)
                {
                    if (merged.Count == 0)
                    {
                        merged.Add(c);
                    }
                    else
                    {
                        var prev = merged[merged.Count - 1];
                        if ((c.DistanceAlongTrackMeters - prev.DistanceAlongTrackMeters) < minTrackSeparation)
                        {
                            // Keep the one closer to the waypoint
                            if (c.DistanceToWaypointMeters < prev.DistanceToWaypointMeters)
                            {
                                merged[merged.Count - 1] = c;
                            }
                        }
                        else
                        {
                            merged.Add(c);
                        }
                    }
                }

                // 4. Create markers for all detected passes
                foreach (var pass in merged)
                {
                    markers.Add(new WaypointElevationMarker
                    {
                        Waypoint = wpt,
                        DistanceAlongTrackMeters = pass.DistanceAlongTrackMeters,
                        ElevationMeters = pass.ElevationMeters,
                        OffsetFromTrackMeters = pass.DistanceToWaypointMeters
                    });
                }
            }

            return markers.OrderBy(m => m.DistanceAlongTrackMeters).ToList();
        }
    }
}
