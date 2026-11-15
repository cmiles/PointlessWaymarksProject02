using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class FileInfoResponse
{
    public string Command { get; set; } = string.Empty;
    public string Fossil { get; set; } = string.Empty;
    public FileInfoPayload? Payload { get; set; }
    public int ProcTimeMs { get; set; }
    public int ProcTimeUs { get; set; }

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }

    public FileInfoWarning[] Warnings { get; set; } = [];
}
