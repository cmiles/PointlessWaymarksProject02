using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using PointlessFossil.Common;
using PointlessFossil.Services;

namespace PointlessFossil.Controls;

public class RepositoriesContext : ObservableObject
{
    private RepositoryViewContext? _selectedItem;

    public RepositoriesContext(StatusControlContext? context)
    {
        StatusContext = context ?? new StatusControlContext();
        Items = [];
        Items.CollectionChanged += OnItemsCollectionChanged;

        MoveUpCommand = new RelayCommand<RepositoryViewContext>(async repo => await MoveUp(repo!));
        MoveDownCommand = new RelayCommand<RepositoryViewContext>(async repo => await MoveDown(repo!));
        AddTabCommand = new RelayCommand(async () => await AddTab());
        CloseRepositoryCommand = new RelayCommand<RepositoryViewContext>(async repo => await CloseRepository(repo!));
        EditViewNameCommand = new RelayCommand<RepositoryViewContext>(async repo => await EditViewName(repo!));

        _ = StatusContext.RunBlockingTask(LoadTabsFromSettings);
    }

    public ObservableCollection<RepositoryViewContext> Items { get; set; }

    public RepositoryViewContext? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    public StatusControlContext StatusContext { get; set; }

    public RelayCommand<RepositoryViewContext> MoveUpCommand { get; }
    public RelayCommand<RepositoryViewContext> MoveDownCommand { get; }
    public RelayCommand AddTabCommand { get; }
    public RelayCommand<RepositoryViewContext> CloseRepositoryCommand { get; }
    public RelayCommand<RepositoryViewContext> EditViewNameCommand { get; }

    public async Task MoveUp(RepositoryViewContext context)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        var index = Items.IndexOf(context);
        if (index < 1) return;

        Items.Move(index, index - 1);
        SaveTabsToSettings();
    }

    public async Task MoveDown(RepositoryViewContext context)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        var index = Items.IndexOf(context);
        if (index < 0 || index >= Items.Count - 1) return;

        Items.Move(index, index + 1);
        SaveTabsToSettings();
    }

    public async Task AddTab()
    {
        var picked = await FolderPickerService.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            if (!Directory.Exists(picked))
            {
                await StatusContext.ToastError($"Path {picked} doesn't exist?");
                return;
            }

            await StatusContext.ToastSuccess($"Folder set to: {picked}");

            await ThreadSwitcher.ResumeForegroundAsync();
            var newItem = await RepositoryViewContext.CreateInstance(StatusContext);
            newItem.TargetDirectory = picked;
            newItem.ViewName = Path.GetFileName(picked);
            Items.Add(newItem);
            SelectedItem = newItem;
        }
    }

    public async Task CloseRepository(RepositoryViewContext context)
    {
        await context.StopJsonServer();
        context.Dispose();
        await Items.RemoveOnUiThread(context);
        if (SelectedItem == context)
        {
            SelectedItem = Items.FirstOrDefault();
        }
    }

    public async Task EditViewName(RepositoryViewContext context)
    {
        var (approved, newName) = await StatusContext.ShowStringEntry("View Title", "Enter a new Tab/View Name Below", context.ViewName);
        if (!approved) return;

        if (string.IsNullOrWhiteSpace(newName))
        {
            await StatusContext.ToastError("Tab/View Name cannot be blank.");
            return;
        }

        context.ViewName = newName.Trim();
        SaveTabsToSettings();
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (RepositoryViewContext newItem in e.NewItems)
                newItem.PropertyChanged += OnItemPropertyChanged;
        }

        if (e.OldItems != null)
        {
            foreach (RepositoryViewContext oldItem in e.OldItems)
                oldItem.PropertyChanged -= OnItemPropertyChanged;
        }

        SaveTabsToSettings();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepositoryViewContext.TargetDirectory) or nameof(RepositoryViewContext.ViewName))
        {
            SaveTabsToSettings();
        }
    }

    private void SaveTabsToSettings()
    {
        StatusContext.RunNonBlockingAction(() =>
        {
            var currentTabs = Items
                .Where(x => !string.IsNullOrWhiteSpace(x.TargetDirectory))
                .Select(x => new PointlessFossilSettingsRepositoryItem
                {
                    TargetDirectory = x.TargetDirectory,
                    ViewName = x.ViewName
                })
                .ToList();

            PointlessFossilSettingsTools.WriteRepositoriesList(currentTabs);
        });
    }

    public async Task LoadTabsFromSettings()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        StatusContext.Progress($"Loading Directories File - {PointlessFossilSettingsTools.RepositoriesListFile}");
        var rawEntries = PointlessFossilSettingsTools.ReadRepositoriesList();

        StatusContext.Progress($"Processing {rawEntries.Count} Directories");

        var tabItems = new List<RepositoryViewContext>();

        await ThreadSwitcher.ResumeForegroundAsync();

        foreach (var loopEntry in rawEntries)
        {
            if (Directory.Exists(loopEntry.TargetDirectory))
            {
                var directory = new DirectoryInfo(loopEntry.TargetDirectory);
                var newTabItem = await RepositoryViewContext.CreateInstance(StatusContext);
                newTabItem.TargetDirectory = directory.FullName;
                newTabItem.ViewName = string.IsNullOrWhiteSpace(loopEntry.ViewName) ? directory.Name : loopEntry.ViewName;
                tabItems.Add(newTabItem);
            }
        }

        StatusContext.Progress("Setting up UI");

        await Items.AddOnUiThread(tabItems);

        if (!tabItems.Any())
        {
            var newTabItem = await RepositoryViewContext.CreateInstance(StatusContext);
            await Items.AddOnUiThread(newTabItem);
        }

        SelectedItem = Items.FirstOrDefault();
    }
}
