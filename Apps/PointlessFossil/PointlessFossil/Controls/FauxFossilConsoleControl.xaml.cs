using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PointlessFossil.Controls;

public partial class FauxFossilConsoleControl : UserControl
{
    public FauxFossilConsoleControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is FauxFossilConsoleContext oldContext)
        {
            oldContext.PropertyChanged -= Context_PropertyChanged;
        }

        if (e.NewValue is FauxFossilConsoleContext newContext)
        {
            newContext.PropertyChanged += Context_PropertyChanged;
            UpdateHistoryVisibility(newContext.HistoryVisible);
        }
    }

    private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FauxFossilConsoleContext.HistoryVisible) && DataContext is FauxFossilConsoleContext context)
        {
            UpdateHistoryVisibility(context.HistoryVisible);
        }
    }

    private void UpdateHistoryVisibility(bool visible)
    {
        HistoryOverlayGrid.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TxtConsoleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (DataContext is FauxFossilConsoleContext context)
            {
                context.SendInputWithEnterCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
