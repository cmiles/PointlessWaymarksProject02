using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using OpenSilver;

namespace PointlessFossil.Controls;

public partial class RepositoryViewControl : UserControl
{
    private ObservableCollection<RepositoryViewFile> _filteredFiles = [];
    private bool _isUpdatingSelection;

    public RepositoryViewControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateTimelineIframe();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is RepositoryViewContext oldContext)
        {
            oldContext.PropertyChanged -= Context_PropertyChanged;
            if (oldContext.Files != null)
                oldContext.Files.CollectionChanged -= Files_CollectionChanged;
        }

        if (e.NewValue is RepositoryViewContext newContext)
        {
            newContext.PropertyChanged += Context_PropertyChanged;
            if (newContext.Files != null)
                newContext.Files.CollectionChanged += Files_CollectionChanged;

            ApplyFileFilter();
            UpdatePreviewVisibility(newContext);
            UpdateTimelineIframe();
        }
    }

    private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not RepositoryViewContext context) return;

        if (e.PropertyName is nameof(RepositoryViewContext.PreviewTextDiffIsVisible) or
            nameof(RepositoryViewContext.PreviewImageIsVisible) or
            nameof(RepositoryViewContext.PreviewOpenIsVisible) or
            nameof(RepositoryViewContext.ImagePreviewDataUri))
        {
            UpdatePreviewVisibility(context);
        }
        else if (e.PropertyName == nameof(RepositoryViewContext.TimelineAddress))
        {
            UpdateTimelineIframe();
        }
        else if (e.PropertyName == nameof(RepositoryViewContext.SelectedFile))
        {
            if (!_isUpdatingSelection && context.SelectedFile != null && FilesDataGrid.SelectedItem != context.SelectedFile)
            {
                _isUpdatingSelection = true;
                FilesDataGrid.SelectedItem = context.SelectedFile;
                _isUpdatingSelection = false;
            }
        }
    }

    private void Files_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        ApplyFileFilter();
    }

    private void ApplyFileFilter()
    {
        if (DataContext is not RepositoryViewContext context) return;

        var filter = TxtFileFilter?.Text?.Trim().ToLowerInvariant() ?? string.Empty;

        if (string.IsNullOrEmpty(filter))
        {
            FilesDataGrid.ItemsSource = context.Files;
        }
        else
        {
            _filteredFiles = new ObservableCollection<RepositoryViewFile>(
                context.Files.Where(f =>
                    f.FileName.ToLowerInvariant().Contains(filter) ||
                    f.RepositoryDirectory.ToLowerInvariant().Contains(filter) ||
                    f.StatusString.ToLowerInvariant().Contains(filter)));

            FilesDataGrid.ItemsSource = _filteredFiles;
        }
    }

    private void TxtFileFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFileFilter();
    }

    private void FilesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelection || DataContext is not RepositoryViewContext context) return;

        _isUpdatingSelection = true;
        try
        {
            context.SelectedFiles.Clear();
            foreach (var item in FilesDataGrid.SelectedItems)
            {
                if (item is RepositoryViewFile file)
                {
                    context.SelectedFiles.Add(file);
                }
            }

            if (FilesDataGrid.SelectedItem is RepositoryViewFile selected)
            {
                context.SelectedFile = selected;
            }
            else
            {
                context.SelectedFile = context.SelectedFiles.FirstOrDefault();
            }
        }
        finally
        {
            _isUpdatingSelection = false;
        }
    }

    private void UpdatePreviewVisibility(RepositoryViewContext context)
    {
        DiffViewer.Visibility = context.PreviewTextDiffIsVisible ? Visibility.Visible : Visibility.Collapsed;

        if (context.PreviewImageIsVisible && !string.IsNullOrEmpty(context.ImagePreviewDataUri))
        {
            ImagePreviewContainer.Visibility = Visibility.Visible;
            try
            {
                ImgPreview.Source = new BitmapImage(new Uri(context.ImagePreviewDataUri));
            }
            catch { }
        }
        else
        {
            ImagePreviewContainer.Visibility = Visibility.Collapsed;
        }

        PreviewFallbackPanel.Visibility = context.PreviewOpenIsVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnReloadTimeline_Click(object sender, RoutedEventArgs e)
    {
        UpdateTimelineIframe(true);
    }

    private void UpdateTimelineIframe(bool forceReload = false)
    {
        if (DataContext is not RepositoryViewContext context || string.IsNullOrWhiteSpace(context.TimelineAddress))
            return;

        try
        {
            var div = Interop.GetDiv(TimelineIframeContainer);
            if (div != null)
            {
                Interop.ExecuteJavaScriptVoid(@"
                    var container = $0;
                    var iframe = container.querySelector('iframe');
                    if (!iframe) {
                        iframe = document.createElement('iframe');
                        iframe.style.width = '100%';
                        iframe.style.height = '100%';
                        iframe.style.border = 'none';
                        container.appendChild(iframe);
                    }
                    if ($2 || iframe.src !== $1) {
                        iframe.src = $1;
                    }
                ", div, context.TimelineAddress, forceReload);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Timeline] Update iframe error: {ex.Message}");
        }
    }

    private void TxtUserJsonInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (DataContext is RepositoryViewContext context)
            {
                context.RunJsonUserInputCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
