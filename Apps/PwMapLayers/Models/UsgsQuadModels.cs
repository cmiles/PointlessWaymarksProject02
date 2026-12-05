namespace PwMapLayers.Models;

public record UsgsQuadEdition(
    string SourceId,
    string QuadName,
    string CellKey,
    int ScaleDenominator,
    string Extent,
    double MinLon,
    double MinLat,
    double MaxLon,
    double MaxLat,
    DateTime MapDate,
    int Year,
    string DownloadUrl,
    bool IsGeoTiff,
    string Dataset,
    long SizeInBytes)
{
    public string FormatLabel => IsGeoTiff ? "GeoTIFF" : "GeoPDF";
}

public class UsgsQuadCell
{
    public required string CellKey { get; init; }
    public required string DisplayName { get; set; }
    public required int ScaleDenominator { get; init; }
    public required string Extent { get; init; }
    public required double MinLon { get; init; }
    public required double MinLat { get; init; }
    public required double MaxLon { get; init; }
    public required double MaxLat { get; init; }
    public List<UsgsQuadEdition> Editions { get; init; } = [];

    public UsgsQuadEdition? FindClosestEdition(int targetYear)
    {
        if (Editions.Count == 0) return null;

        var targetDate = new DateTime(targetYear, 7, 1);
        return Editions
            .OrderBy(e => Math.Abs(e.Year - targetYear))
            .ThenBy(e => Math.Abs((e.MapDate - targetDate).TotalDays))
            .ThenByDescending(e => e.IsGeoTiff)
            .ThenByDescending(e => e.Year)
            .ThenByDescending(e => e.SizeInBytes)
            .First();
    }
}

public record UsgsYearFrequency(
    int Year,
    int ExactQuadCount,
    int TotalQuadsInArea,
    int GeoTiffCount,
    double AverageYearGap);

public record UsgsScaleGroup(
    int ScaleDenominator,
    string ScaleLabel,
    string ExtentLabel,
    List<UsgsQuadCell> Quads,
    List<UsgsYearFrequency> TopYears);
