namespace PwMapLayers.Models;

public record BoundingBox(double MinLon, double MinLat, double MaxLon, double MaxLat)
{
    public double Width => Math.Abs(MaxLon - MinLon);
    public double Height => Math.Abs(MaxLat - MinLat);
    public double AreaSqDeg => Width * Height;

    public string ToBBoxString() => $"{MinLon:F4},{MinLat:F4},{MaxLon:F4},{MaxLat:F4}";

    public bool IsWithinContiguousUsa()
    {
        return MinLat >= 24.0 && MaxLat <= 50.0 && MinLon >= -125.0 && MaxLon <= -66.0;
    }

    public static BoundingBox FromState(UsState state) =>
        new(state.MinLon, state.MinLat, state.MaxLon, state.MaxLat);
}
