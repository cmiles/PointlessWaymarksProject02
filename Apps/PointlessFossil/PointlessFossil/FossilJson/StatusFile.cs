using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class StatusFile
{
    public string Name { get; set; } = string.Empty;

    [JsonConverter(typeof(SingleOrArrayConverter<string>))]
    public List<string> Status { get; set; } = [];
}
