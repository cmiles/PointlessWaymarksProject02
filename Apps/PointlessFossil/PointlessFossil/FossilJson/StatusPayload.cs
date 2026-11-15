namespace PointlessFossil.FossilJson;

public class StatusPayload
{
    public StatusCheckout? Checkout { get; set; }
    public int ErrorCount { get; set; }
    public StatusFile[] Files { get; set; } = [];
    public string LocalRoot { get; set; } = string.Empty;
    public string Repository { get; set; } = string.Empty;
}
