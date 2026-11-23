using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PointedWaymarks.Models;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class WaypointDetailsControl : UserControl
    {
        public WaypointDetailsControl()
        {
            InitializeComponent();
        }

        private void OnWaypointCard_Clicked(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is WaypointModel wpt)
            {
                if (DataContext is MainViewModel vm)
                {
                    if (vm.IsTrackEditingMode) return;
                    vm.ActiveWaypoint = wpt;
                }
            }
        }

        private void OnZoomToWaypoint_Clicked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is WaypointModel wpt)
            {
                if (DataContext is MainViewModel vm)
                {
                    if (vm.IsTrackEditingMode) return;
                    vm.ActiveWaypoint = wpt;
                    vm.TriggerHoverScrub(wpt.Latitude, wpt.Longitude);
                }
            }
        }

        private void OnDeleteWaypoint_Clicked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is WaypointModel wpt)
            {
                if (DataContext is MainViewModel vm)
                {
                    if (vm.IsTrackEditingMode) return;
                    vm.ActiveWaypoint = wpt;
                    vm.DeleteActiveWaypoint();
                }
            }
        }
    }
}
