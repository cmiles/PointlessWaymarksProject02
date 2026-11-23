using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PointedWaymarks.Models;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class FileListControl : UserControl
    {
        public FileListControl()
        {
            InitializeComponent();
        }

        private void OnFileItem_Clicked(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is TrackDocument doc)
            {
                if (DataContext is MainViewModel vm)
                {
                    if (vm.IsTrackEditingMode) return;
                    vm.ActiveDocument = doc;
                }
            }
        }

        private void OnCloseFile_Clicked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is TrackDocument doc)
            {
                if (DataContext is MainViewModel vm)
                {
                    if (vm.IsTrackEditingMode) return;
                    vm.CloseDocument(doc);
                }
            }
        }
    }
}
