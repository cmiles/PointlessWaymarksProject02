using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class MainContext : ObservableObject
{
    private string _infoTitle = "Pointless Fossil";
    private RepositoriesContext? _repositories;

    public MainContext()
    {
        StatusContext = new StatusControlContext();
        Repositories = new RepositoriesContext(StatusContext);
    }

    public string InfoTitle
    {
        get => _infoTitle;
        set => SetProperty(ref _infoTitle, value);
    }

    public RepositoriesContext? Repositories
    {
        get => _repositories;
        set => SetProperty(ref _repositories, value);
    }

    public StatusControlContext StatusContext { get; set; }
}
