using System.Text.Json;
using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class SingleOrArrayConverter<T> : JsonConverter<List<T>>
{
    public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var list = JsonSerializer.Deserialize<List<T>>(ref reader, options);
            return list ?? [];
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var singleValue = JsonSerializer.Deserialize<T>(ref reader, options);


            return singleValue is null ? [] : [singleValue];
        }

        if (reader.TokenType == JsonTokenType.Null) return [];

        throw new JsonException("Unexpected token type");
    }

    public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, options);
    }
}
