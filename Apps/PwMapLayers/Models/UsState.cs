namespace PwMapLayers.Models;

public record UsState(string Code, string Name, double MinLon, double MinLat, double MaxLon, double MaxLat, bool IsContiguous, string GeofabrikSlug)
{
    public string BoundingBoxString => $"{MinLon:F4},{MinLat:F4},{MaxLon:F4},{MaxLat:F4}";
    public string SnakeCaseName => Name.ToLowerInvariant().Replace(" ", "_");
    public string GeofabrikUrl => $"https://download.geofabrik.de/north-america/us/{GeofabrikSlug}-latest.osm.pbf";

    public bool Intersects(double south, double west, double north, double east)
    {
        return !(MaxLat <= south || MinLat >= north || MaxLon <= west || MinLon >= east);
    }
}

public static class UsStates
{
    public static readonly IReadOnlyList<UsState> All = new List<UsState>
    {
        new("AL", "Alabama", -88.4732, 30.2233, -84.8891, 35.0080, true, "alabama"),
        new("AZ", "Arizona", -114.8166, 31.3322, -109.0452, 37.0043, true, "arizona"),
        new("AR", "Arkansas", -94.6179, 33.0041, -89.6448, 36.4996, true, "arkansas"),
        new("CA", "California", -124.4820, 32.5288, -114.1312, 42.0095, true, "california"),
        new("CO", "Colorado", -109.0603, 36.9924, -102.0415, 41.0034, true, "colorado"),
        new("CT", "Connecticut", -73.7278, 40.9801, -71.7870, 42.0506, true, "connecticut"),
        new("DE", "Delaware", -75.7887, 38.4510, -75.0489, 39.8390, true, "delaware"),
        new("DC", "District of Columbia", -77.1198, 38.7916, -76.9094, 38.9955, true, "district-of-columbia"),
        new("FL", "Florida", -87.6349, 24.5231, -80.0314, 31.0008, true, "florida"),
        new("GA", "Georgia", -85.6052, 30.3579, -80.8397, 35.0007, true, "georgia"),
        new("ID", "Idaho", -117.2430, 41.9881, -111.0436, 49.0011, true, "idaho"),
        new("IL", "Illinois", -91.5131, 36.9703, -87.4948, 42.5085, true, "illinois"),
        new("IN", "Indiana", -88.0978, 37.7717, -84.7846, 41.7606, true, "indiana"),
        new("IA", "Iowa", -96.6397, 40.3756, -90.1401, 43.5011, true, "iowa"),
        new("KS", "Kansas", -102.0517, 36.9930, -94.5884, 40.0032, true, "kansas"),
        new("KY", "Kentucky", -89.5715, 36.4971, -81.9648, 39.1475, true, "kentucky"),
        new("LA", "Louisiana", -94.0431, 28.9286, -88.8170, 33.0195, true, "louisiana"),
        new("ME", "Maine", -71.0839, 42.9778, -66.9499, 47.4597, true, "maine"),
        new("MD", "Maryland", -79.4877, 37.9117, -75.0489, 39.7230, true, "maryland"),
        new("MA", "Massachusetts", -73.5081, 41.2380, -69.9284, 42.8866, true, "massachusetts"),
        new("MI", "Michigan", -90.4181, 41.6961, -82.4135, 48.2617, true, "michigan"),
        new("MN", "Minnesota", -97.2392, 43.4994, -89.4918, 49.3844, true, "minnesota"),
        new("MS", "Mississippi", -91.6550, 30.1739, -88.0979, 34.9961, true, "mississippi"),
        new("MO", "Missouri", -95.7747, 35.9957, -89.0988, 40.6136, true, "missouri"),
        new("MT", "Montana", -116.0500, 44.3582, -104.0396, 49.0014, true, "montana"),
        new("NE", "Nebraska", -104.0535, 39.9999, -95.3083, 43.0017, true, "nebraska"),
        new("NV", "Nevada", -120.0057, 35.0019, -114.0396, 42.0022, true, "nevada"),
        new("NH", "New Hampshire", -72.5572, 42.6970, -70.7027, 45.3054, true, "new-hampshire"),
        new("NJ", "New Jersey", -75.5596, 38.9285, -73.9025, 41.3574, true, "new-jersey"),
        new("NM", "New Mexico", -109.0502, 31.3323, -103.0020, 37.0002, true, "new-mexico"),
        new("NY", "New York", -79.7622, 40.4961, -71.8562, 45.0159, true, "new-york"),
        new("NC", "North Carolina", -84.3219, 33.8423, -75.4606, 36.5881, true, "north-carolina"),
        new("ND", "North Dakota", -104.0489, 45.9351, -96.5545, 49.0005, true, "north-dakota"),
        new("OH", "Ohio", -84.8202, 38.4032, -80.5187, 41.9775, true, "ohio"),
        new("OK", "Oklahoma", -103.0026, 33.6158, -94.4307, 37.0022, true, "oklahoma"),
        new("OR", "Oregon", -124.5662, 41.9918, -116.4635, 46.2920, true, "oregon"),
        new("PA", "Pennsylvania", -80.5199, 39.7198, -74.6895, 42.2699, true, "pennsylvania"),
        new("RI", "Rhode Island", -71.8628, 41.1463, -71.1206, 42.0188, true, "rhode-island"),
        new("SC", "South Carolina", -83.3532, 32.0346, -78.5420, 35.2154, true, "south-carolina"),
        new("SD", "South Dakota", -104.0579, 42.4796, -96.4365, 45.9455, true, "south-dakota"),
        new("TN", "Tennessee", -90.3103, 34.9829, -81.6469, 36.6781, true, "tennessee"),
        new("TX", "Texas", -106.6456, 25.8373, -93.5083, 36.5007, true, "texas"),
        new("UT", "Utah", -114.0529, 36.9979, -109.0411, 42.0016, true, "utah"),
        new("VT", "Vermont", -73.4377, 42.7269, -71.4646, 45.0167, true, "vermont"),
        new("VA", "Virginia", -83.6754, 36.5407, -75.2423, 39.4660, true, "virginia"),
        new("WA", "Washington", -124.7626, 45.5435, -116.9160, 49.0025, true, "washington"),
        new("WV", "West Virginia", -82.6447, 37.2015, -77.7195, 40.6388, true, "west-virginia"),
        new("WI", "Wisconsin", -92.8881, 42.4919, -86.8054, 47.0806, true, "wisconsin"),
        new("WY", "Wyoming", -111.0569, 40.9947, -104.0522, 45.0059, true, "wyoming"),
        new("AK", "Alaska", -179.1489, 51.2142, -129.9742, 71.3652, false, "alaska"),
        new("HI", "Hawaii", -160.2471, 18.9104, -154.8068, 22.2355, false, "hawaii")
    };

    public static UsState? Find(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();
        return All.FirstOrDefault(s =>
            s.Code.Equals(q, StringComparison.OrdinalIgnoreCase) ||
            s.Name.Equals(q, StringComparison.OrdinalIgnoreCase) ||
            s.SnakeCaseName.Equals(q, StringComparison.OrdinalIgnoreCase));
    }
}
