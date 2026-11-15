using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class StatusCheckout
{
    public string Datetime { get; set; } = string.Empty;
    public string[] Tags { get; set; } = [];

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }

    public string Uuid { get; set; } = string.Empty;
}
