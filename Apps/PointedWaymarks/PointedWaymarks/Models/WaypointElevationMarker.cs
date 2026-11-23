#nullable enable

namespace PointedWaymarks.Models
{
    public class WaypointElevationMarker
    {
        public WaypointModel Waypoint { get; set; } = null!;
        public string Name => Waypoint?.Name ?? string.Empty;
        public string Symbol => Waypoint?.Symbol ?? "Flag";
        public double DistanceAlongTrackMeters { get; set; }
        public double ElevationMeters { get; set; }
        public double OffsetFromTrackMeters { get; set; }
    }
}
