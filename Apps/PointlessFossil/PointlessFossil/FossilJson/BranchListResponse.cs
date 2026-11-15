using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class BranchListResponse
{
    public string Command { get; set; } = string.Empty;
    public string Fossil { get; set; } = string.Empty;
    public BranchListPayload? Payload { get; set; }
    public int ProcTimeMs { get; set; }
    public int ProcTimeUs { get; set; }

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }
}
