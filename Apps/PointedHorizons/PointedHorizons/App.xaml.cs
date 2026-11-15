using PointedHorizons.Services;

namespace PointedHorizons;

public sealed partial class App
{
    public App()
    {
        InitializeComponent();

        ThemeManager.Current.Initialize();
        OfflineDataService.Initialize();
        LocalTileServer.StartServer();

        var mainPage = new MainPage();
        RootVisual = mainPage;
    }
}
