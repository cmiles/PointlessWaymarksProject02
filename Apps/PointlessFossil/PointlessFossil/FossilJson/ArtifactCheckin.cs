using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class ArtifactCheckin
{
    public string Branch { get; set; } = string.Empty;
    public string Checkin { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }

    public string User { get; set; } = string.Empty;
}
