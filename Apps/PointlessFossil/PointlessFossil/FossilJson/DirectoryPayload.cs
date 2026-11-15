namespace PointlessFossil.FossilJson;

public class DirectoryPayload
{
    public List<DirectoryEntry> Entries { get; set; } = [];
    public required string Name { get; set; }
}
