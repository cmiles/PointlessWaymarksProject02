using System.Windows;
using System.Windows.Controls;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class LayerViewOptionsControl : UserControl
    {
        public LayerViewOptionsControl()
        {
            InitializeComponent();
        }

        private void CmbBaseLayer_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbBaseLayer == null || PnlStyleFile == null || PnlPmTilesFile == null) return;

            var vm = DataContext as MainViewModel;

            switch (CmbBaseLayer.SelectedIndex)
            {
                case 0: // Topo
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "topo";
                    break;
                case 1: // OSM
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "osm";
                    break;
                case 2: // Satellite
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "satellite";
                    break;
                case 3: // Hybrid
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "hybrid";
                    break;
                case 4: // Quads
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "quads";
                    break;
                case 5: // OpenTopo
                    PnlStyleFile.Visibility = Visibility.Collapsed;
                    PnlPmTilesFile.Visibility = Visibility.Collapsed;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "opentopo";
                    break;
                case 6: // PMTiles
                    PnlStyleFile.Visibility = Visibility.Visible;
                    PnlPmTilesFile.Visibility = Visibility.Visible;
                    if (vm != null) vm.LayerOptions.SelectedBaseLayer = "pmtiles";
                    break;
            }
        }
    }
}
