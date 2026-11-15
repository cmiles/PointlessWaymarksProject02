using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace PointlessFossil.Controls;

public partial class RepositoriesControl : UserControl
{
    public RepositoriesControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is RepositoriesContext oldContext)
        {
            oldContext.PropertyChanged -= Context_PropertyChanged;
        }

        if (e.NewValue is RepositoriesContext newContext)
        {
            newContext.PropertyChanged += Context_PropertyChanged;
            UpdateActiveRepoVisibility(newContext);
        }
    }

    private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is RepositoriesContext context && e.PropertyName == nameof(RepositoriesContext.SelectedItem))
        {
            UpdateActiveRepoVisibility(context);
        }
    }

    private void UpdateActiveRepoVisibility(RepositoriesContext context)
    {
        var hasRepo = context.SelectedItem != null;
        ActiveRepoView.Visibility = hasRepo ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateBorder.Visibility = hasRepo ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BtnMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RepositoriesContext context && (sender as FrameworkElement)?.DataContext is RepositoryViewContext repo)
        {
            context.MoveUpCommand.Execute(repo);
        }
    }

    private void BtnMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RepositoriesContext context && (sender as FrameworkElement)?.DataContext is RepositoryViewContext repo)
        {
            context.MoveDownCommand.Execute(repo);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RepositoriesContext context && (sender as FrameworkElement)?.DataContext is RepositoryViewContext repo)
        {
            context.CloseRepositoryCommand.Execute(repo);
        }
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RepositoriesContext context && (sender as FrameworkElement)?.DataContext is RepositoryViewContext repo)
        {
            context.EditViewNameCommand.Execute(repo);
        }
    }
}
