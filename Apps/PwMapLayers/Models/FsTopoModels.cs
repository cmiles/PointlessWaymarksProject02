namespace PwMapLayers.Models;

public record FsTopoBlock(string BlockId, int QuadCount, string Label, double ApproxLat, double ApproxLon)
{
    public string DisplayText => $"{BlockId,-7} ({ApproxLat:00}°N, {ApproxLon:000}°W) - {QuadCount,2} quads - {Label}";
}

public record FsTopoQuad(
    string BlockId,
    string QuadName,
    string FullIdentifier,
    string GeoTiffUrl,
    string GeoPdfUrl,
    double South,
    double West,
    double North,
    double East)
{
    public string CleanName => QuadName.Replace("_", " ");
    public string DisplayText => $"{CleanName,-28} [Block {BlockId}]";
    public double CenterLat => (South + North) / 2.0;
    public double CenterLon => (West + East) / 2.0;

    public bool Intersects(BoundingBox bbox)
    {
        // Intersects if either boundary or center is even partially picked
        return !(North <= bbox.MinLat || South >= bbox.MaxLat || East <= bbox.MinLon || West >= bbox.MaxLon);
    }
}
