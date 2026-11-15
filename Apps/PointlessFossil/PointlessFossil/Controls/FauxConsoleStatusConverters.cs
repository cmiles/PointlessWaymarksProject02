using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace PointlessFossil.Controls;

public class FauxConsoleStatusStringToBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush InputBrush = new(Color.FromArgb(255, 230, 248, 230));
    private static readonly SolidColorBrush StartBrush = new(Color.FromArgb(255, 230, 240, 255));
    private static readonly SolidColorBrush OutputBrush = new(Colors.White);
    private static readonly SolidColorBrush InputPromptBrush = new(Color.FromArgb(255, 255, 255, 224));
    private static readonly SolidColorBrush ErrorBrush = new(Color.FromArgb(255, 255, 220, 220));
    private static readonly SolidColorBrush ExitBrush = new(Color.FromArgb(255, 240, 240, 240));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string outputType)
        {
            return outputType switch
            {
                "Input" => InputBrush,
                "Start" => StartBrush,
                "Output" => OutputBrush,
                "InputPrompt" => InputPromptBrush,
                "Error" => ErrorBrush,
                "Exit" => ExitBrush,
                _ => OutputBrush
            };
        }

        return OutputBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class FauxConsoleStatusStringToForegroundConverter : IValueConverter
{
    private static readonly SolidColorBrush BlackBrush = new(Colors.Black);
    private static readonly SolidColorBrush DarkRedBrush = new(Color.FromArgb(255, 180, 0, 0));
    private static readonly SolidColorBrush DarkBlueBrush = new(Color.FromArgb(255, 0, 50, 150));
    private static readonly SolidColorBrush DarkGreenBrush = new(Color.FromArgb(255, 0, 120, 0));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string outputType)
        {
            return outputType switch
            {
                "Input" => DarkGreenBrush,
                "Start" => DarkBlueBrush,
                "Output" => BlackBrush,
                "InputPrompt" => BlackBrush,
                "Error" => DarkRedBrush,
                "Exit" => DarkBlueBrush,
                _ => BlackBrush
            };
        }

        return BlackBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
