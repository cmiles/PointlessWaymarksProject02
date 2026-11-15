using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class DirectoryEntry
{
    public bool IsDir { get; set; }
    public required string Name { get; set; }

    [JsonIgnore]
    public string FullName { get; set; } = string.Empty;
}
