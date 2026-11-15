using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class FileInfoCheckin
{
    public string Checkin { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public int Size { get; set; }
    public string State { get; set; } = string.Empty;

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }

    public string User { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
}
