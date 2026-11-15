using System.Windows;

namespace PointedHorizons.Controls;

public partial class GpsIcon
{
    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.Register(nameof(IconSize), typeof(double), typeof(GpsIcon),
            new PropertyMetadata(24.0, OnIconSizeChanged));

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public GpsIcon()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplySize(IconSize);
    }

    private static void OnIconSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GpsIcon icon && e.NewValue is double s)
        {
            icon.ApplySize(s);
        }
    }

    public void ApplySize(double s)
    {
        if (IconViewbox == null) return;
        IconViewbox.Width = s;
        IconViewbox.Height = s;
    }
}