using System.Text.Json;
using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class UnixEpochDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var timestamp = reader.GetInt64();
        return DateTimeOffset.FromUnixTimeSeconds(timestamp);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        var timestamp = value.ToUnixTimeSeconds();
        writer.WriteNumberValue(timestamp);
    }
}
