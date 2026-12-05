using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenSilver;
using PointedWaymarks.Services;

namespace PointedWaymarks.Controls;

public partial class ErrorLogViewerControl : UserControl
{
    public event EventHandler? CloseRequested;
    public event EventHandler? ErrorsUpdated;

    public ErrorLogViewerControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            UpdateTheme();
            PopulateLogItems();
        };
    }

    public void RefreshLog()
    {
        PopulateLogItems();
    }

    public void UpdateTheme()
    {
        var tm = ThemeManager.Current;

        if (CardBorder != null)
        {
            CardBorder.Background = tm.HeaderBackground;
            CardBorder.BorderBrush = tm.HeaderBorder;
        }

        if (Divider1 != null) Divider1.Background = tm.HeaderBorder;
        if (TxtDialogTitle != null) TxtDialogTitle.Foreground = tm.TextPrimary;

        if (BtnCloseHeader != null)
        {
            BtnCloseHeader.Background = tm.ButtonInactiveBackground;
            BtnCloseHeader.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseHeader.Foreground = tm.TextPrimary;
        }

        if (BtnCopyLog != null)
        {
            BtnCopyLog.Background = tm.ButtonInactiveBackground;
            BtnCopyLog.BorderBrush = tm.ButtonInactiveBorder;
            BtnCopyLog.Foreground = tm.TextPrimary;
        }

        if (BtnClearLog != null)
        {
            BtnClearLog.Background = tm.ButtonInactiveBackground;
            BtnClearLog.BorderBrush = tm.ButtonInactiveBorder;
            BtnClearLog.Foreground = tm.TextPrimary;
        }

        if (BtnCloseBottom != null)
        {
            BtnCloseBottom.Background = tm.ButtonInactiveBackground;
            BtnCloseBottom.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseBottom.Foreground = tm.TextPrimary;
        }
    }

    private void PopulateLogItems()
    {
        if (PanelErrorLogItems == null) return;
        PanelErrorLogItems.Children.Clear();

        var tm = ThemeManager.Current;
        var errors = AppErrorLogService.GetRecentErrors();

        if (errors.Count == 0)
        {
            var emptyPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40, 0, 40)
            };

            var icon = new TextBlock
            {
                Text = "✓",
                FontSize = 36,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };

            var title = new TextBlock
            {
                Text = "No errors recorded in the last 48 hours",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = tm.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            };

            var subtitle = new TextBlock
            {
                Text = "Application operations and background tasks are running smoothly.",
                FontSize = 11,
                Foreground = tm.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };

            emptyPanel.Children.Add(icon);
            emptyPanel.Children.Add(title);
            emptyPanel.Children.Add(subtitle);
            PanelErrorLogItems.Children.Add(emptyPanel);
            return;
        }

        for (var i = 0; i < errors.Count; i++)
        {
            var err = errors[i];
            var card = new Border
            {
                Background = tm.CardBackground,
                BorderBrush = tm.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var itemStack = new StackPanel { Orientation = Orientation.Vertical };

            // Top row: timestamp + category
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var txtTime = new TextBlock
            {
                Text = err.FormattedTime,
                FontSize = 10,
                Foreground = tm.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(txtTime, 0);

            var categoryBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(30, 239, 68, 68)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 239, 68, 68)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1)
            };
            var txtCat = new TextBlock
            {
                Text = err.Category.ToUpperInvariant(),
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
            };
            categoryBadge.Child = txtCat;
            Grid.SetColumn(categoryBadge, 1);

            headerGrid.Children.Add(txtTime);
            headerGrid.Children.Add(categoryBadge);
            itemStack.Children.Add(headerGrid);

            // Message
            var txtMessage = new TextBlock
            {
                Text = err.Message,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = tm.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            itemStack.Children.Add(txtMessage);

            // Exception details if available
            if (!string.IsNullOrWhiteSpace(err.Details))
            {
                var txtDetails = new TextBlock
                {
                    Text = err.Details,
                    FontSize = 10,
                    Foreground = tm.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                itemStack.Children.Add(txtDetails);
            }

            card.Child = itemStack;
            PanelErrorLogItems.Children.Add(card);
        }
    }

    private async void BtnCopyLog_Click(object sender, RoutedEventArgs e)
    {
        var logText = AppErrorLogService.FormatLogForClipboard();
        try
        {
            await System.Windows.Clipboard.SetTextAsync(logText);
        }
        catch { }

        try
        {
            Interop.ExecuteJavaScriptVoid(@"
                if (navigator.clipboard && navigator.clipboard.writeText) {
                    navigator.clipboard.writeText($0);
                }
            ", logText);
        }
        catch { }

        if (BtnCopyLog != null)
        {
            var orig = BtnCopyLog.Content;
            BtnCopyLog.Content = "✓ Copied!";
            await Task.Delay(2000);
            BtnCopyLog.Content = orig;
        }
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        AppErrorLogService.ClearErrors();
        PopulateLogItems();
        ErrorsUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void BtnClose_Click(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
