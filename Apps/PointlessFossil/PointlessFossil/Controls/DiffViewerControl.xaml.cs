using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace PointlessFossil.Controls;

public partial class DiffViewerControl : UserControl
{
    public static readonly DependencyProperty OldTextProperty =
        DependencyProperty.Register(nameof(OldText), typeof(string), typeof(DiffViewerControl),
            new PropertyMetadata(string.Empty, OnDiffTextChanged));

    public static readonly DependencyProperty NewTextProperty =
        DependencyProperty.Register(nameof(NewText), typeof(string), typeof(DiffViewerControl),
            new PropertyMetadata(string.Empty, OnDiffTextChanged));

    private static readonly SolidColorBrush InsertedBg = new(Color.FromArgb(255, 230, 255, 236));
    private static readonly SolidColorBrush InsertedFg = new(Color.FromArgb(255, 26, 127, 55));
    private static readonly SolidColorBrush DeletedBg = new(Color.FromArgb(255, 255, 235, 233));
    private static readonly SolidColorBrush DeletedFg = new(Color.FromArgb(255, 207, 34, 46));
    private static readonly SolidColorBrush ModifiedBg = new(Color.FromArgb(255, 255, 248, 197));
    private static readonly SolidColorBrush ModifiedFg = new(Color.FromArgb(255, 154, 103, 0));
    private static readonly SolidColorBrush DefaultFg = new(Color.FromArgb(255, 36, 41, 47));
    private static readonly SolidColorBrush TransparentBg = new(Colors.Transparent);

    public DiffViewerControl()
    {
        InitializeComponent();
        LinesItemsControl.ItemsSource = DisplayLines;
    }

    public ObservableCollection<DiffDisplayLine> DisplayLines { get; } = [];

    public string OldText
    {
        get => (string)GetValue(OldTextProperty);
        set => SetValue(OldTextProperty, value);
    }

    public string NewText
    {
        get => (string)GetValue(NewTextProperty);
        set => SetValue(NewTextProperty, value);
    }

    private static void OnDiffTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DiffViewerControl control)
        {
            control.UpdateDiff();
        }
    }

    private void UpdateDiff()
    {
        DisplayLines.Clear();

        var oldStr = OldText ?? string.Empty;
        var newStr = NewText ?? string.Empty;

        if (string.IsNullOrEmpty(oldStr) && string.IsNullOrEmpty(newStr))
        {
            TxtDiffStats.Text = "No diff to display.";
            return;
        }

        try
        {
            var diff = InlineDiffBuilder.Instance.BuildDiffModel(oldStr, newStr);

            int additions = 0;
            int deletions = 0;

            foreach (var line in diff.Lines)
            {
                var displayLine = new DiffDisplayLine
                {
                    LineNumberText = line.Position?.ToString() ?? string.Empty,
                    Text = line.Text
                };

                switch (line.Type)
                {
                    case ChangeType.Inserted:
                        displayLine.Prefix = "+";
                        displayLine.Background = InsertedBg;
                        displayLine.Foreground = InsertedFg;
                        additions++;
                        break;
                    case ChangeType.Deleted:
                        displayLine.Prefix = "-";
                        displayLine.Background = DeletedBg;
                        displayLine.Foreground = DeletedFg;
                        deletions++;
                        break;
                    case ChangeType.Modified:
                        displayLine.Prefix = "~";
                        displayLine.Background = ModifiedBg;
                        displayLine.Foreground = ModifiedFg;
                        break;
                    default:
                        displayLine.Prefix = " ";
                        displayLine.Background = TransparentBg;
                        displayLine.Foreground = DefaultFg;
                        break;
                }

                DisplayLines.Add(displayLine);
            }

            TxtDiffStats.Text = $"+{additions} lines, -{deletions} lines";
        }
        catch (Exception ex)
        {
            TxtDiffStats.Text = $"Diff error: {ex.Message}";
        }
    }
}

public class DiffDisplayLine
{
    public string LineNumberText { get; set; } = string.Empty;
    public string Prefix { get; set; } = " ";
    public string Text { get; set; } = string.Empty;
    public Brush Background { get; set; } = new SolidColorBrush(Colors.Transparent);
    public Brush Foreground { get; set; } = new SolidColorBrush(Colors.Black);
}
