namespace PointlessFossil.FossilJson;

public class FileInfoPayload
{
    public string Name { get; set; } = string.Empty;
    public FileInfoCheckin[] Checkins { get; set; } = [];
}
