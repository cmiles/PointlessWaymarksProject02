using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PointlessFossil.Controls;

public partial class StatusControl : UserControl
{
    private static readonly SolidColorBrush SuccessBg = new(Color.FromArgb(255, 230, 255, 236));
    private static readonly SolidColorBrush SuccessBorder = new(Color.FromArgb(255, 46, 160, 67));
    private static readonly SolidColorBrush SuccessFg = new(Color.FromArgb(255, 26, 127, 55));

    private static readonly SolidColorBrush ErrorBg = new(Color.FromArgb(255, 255, 235, 233));
    private static readonly SolidColorBrush ErrorBorder = new(Color.FromArgb(255, 207, 34, 46));
    private static readonly SolidColorBrush ErrorFg = new(Color.FromArgb(255, 207, 34, 46));

    private static readonly SolidColorBrush WarningBg = new(Color.FromArgb(255, 255, 248, 197));
    private static readonly SolidColorBrush WarningBorder = new(Color.FromArgb(255, 212, 167, 44));
    private static readonly SolidColorBrush WarningFg = new(Color.FromArgb(255, 154, 103, 0));

    private static readonly SolidColorBrush InfoBg = new(Color.FromArgb(255, 221, 244, 255));
    private static readonly SolidColorBrush InfoBorder = new(Color.FromArgb(255, 84, 174, 255));
    private static readonly SolidColorBrush InfoFg = new(Color.FromArgb(255, 9, 105, 218));

    public StatusControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is StatusControlContext oldContext)
        {
            oldContext.PropertyChanged -= Context_PropertyChanged;
        }

        if (e.NewValue is StatusControlContext newContext)
        {
            newContext.PropertyChanged += Context_PropertyChanged;
            UpdateUi(newContext);
        }
    }

    private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is StatusControlContext context)
        {
            UpdateUi(context);
        }
    }

    private void UpdateUi(StatusControlContext context)
    {
        BlockingOverlay.Visibility = context.BlockUi ? Visibility.Visible : Visibility.Collapsed;
        MessageBoxOverlay.Visibility = context.MessageBoxVisible ? Visibility.Visible : Visibility.Collapsed;
        StringEntryOverlay.Visibility = context.StringEntryVisible ? Visibility.Visible : Visibility.Collapsed;

        if (context.ToastVisible && !string.IsNullOrWhiteSpace(context.ToastMessage))
        {
            ToastBorder.Visibility = Visibility.Visible;
            switch (context.ToastType)
            {
                case "Success":
                    ToastBorder.Background = SuccessBg;
                    ToastBorder.BorderBrush = SuccessBorder;
                    TxtToastMessage.Foreground = SuccessFg;
                    break;
                case "Error":
                    ToastBorder.Background = ErrorBg;
                    ToastBorder.BorderBrush = ErrorBorder;
                    TxtToastMessage.Foreground = ErrorFg;
                    break;
                case "Warning":
                    ToastBorder.Background = WarningBg;
                    ToastBorder.BorderBrush = WarningBorder;
                    TxtToastMessage.Foreground = WarningFg;
                    break;
                default:
                    ToastBorder.Background = InfoBg;
                    ToastBorder.BorderBrush = InfoBorder;
                    TxtToastMessage.Foreground = InfoFg;
                    break;
            }
        }
        else
        {
            ToastBorder.Visibility = Visibility.Collapsed;
        }
    }
}
