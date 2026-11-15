using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class ArtifactResponse
{
    public ArtifactPayload? Payload { get; set; }
    public string Command { get; set; } = string.Empty;
    public string Fossil { get; set; } = string.Empty;
    public int ProcTimeMs { get; set; }
    public int ProcTimeUs { get; set; }
    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }
}
