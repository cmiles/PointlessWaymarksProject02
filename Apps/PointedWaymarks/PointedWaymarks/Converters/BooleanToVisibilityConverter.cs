#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PointedWaymarks.Converters
{
    public class BooleanToVisibilityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool isVisible = false;
            string? paramStr = parameter as string;

            if (value is bool b)
            {
                isVisible = b;
            }
            else if (value is bool?)
            {
                isVisible = ((bool?)value).GetValueOrDefault();
            }
            else if (value is int count)
            {
                if (paramStr != null && (paramStr.Equals("ZeroToVisible", StringComparison.OrdinalIgnoreCase) || paramStr.Equals("Zero", StringComparison.OrdinalIgnoreCase)))
                {
                    isVisible = count == 0;
                }
                else
                {
                    isVisible = count > 0;
                }
            }
            else if (value is double or float or decimal or long)
            {
                isVisible = true;
            }

            // Support inversion if requested
            if (paramStr != null && (paramStr.Equals("Inverse", StringComparison.OrdinalIgnoreCase) || paramStr.Equals("Invert", StringComparison.OrdinalIgnoreCase)))
            {
                isVisible = !isVisible;
            }

            return isVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is Visibility vis)
            {
                bool isVisible = vis == Visibility.Visible;
                if (parameter is string paramStr && (paramStr.Equals("Inverse", StringComparison.OrdinalIgnoreCase) || paramStr.Equals("Invert", StringComparison.OrdinalIgnoreCase)))
                {
                    isVisible = !isVisible;
                }
                return isVisible;
            }
            return false;
        }
    }
}
