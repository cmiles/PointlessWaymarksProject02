using System.Windows.Controls;
using PointlessFossil.Controls;

namespace PointlessFossil;

public partial class MainPage : Page
{
    public MainContext ViewModel { get; }

    public MainPage()
    {
        InitializeComponent();
        ViewModel = new MainContext();
        DataContext = ViewModel;
    }
}
