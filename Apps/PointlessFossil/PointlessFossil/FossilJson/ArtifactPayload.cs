namespace PointlessFossil.FossilJson;

public class ArtifactPayload
{
    public ArtifactCheckin[] Checkins { get; set; } = [];
    public string Content { get; set; } = string.Empty;
    public string ContentFormat { get; set; } = string.Empty;
    public int ContentSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public string Parent { get; set; } = string.Empty;
    public int Size { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
}
