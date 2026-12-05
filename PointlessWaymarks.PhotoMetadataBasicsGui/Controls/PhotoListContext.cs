using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.Messaging;
using GongSolutions.Wpf.DragDrop;
using Metalama.Patterns.Observability;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using PointlessWaymarks.CommonTools;
using PointlessWaymarks.FeatureIntersectionTags;
using PointlessWaymarks.FeatureIntersectionTags.Models;
using PointlessWaymarks.LlamaAspects;
using PointlessWaymarks.SpatialTools;
using PointlessWaymarks.WpfCommon;
using PointlessWaymarks.WpfCommon.AppMessages;
using PointlessWaymarks.WpfCommon.FileBasedGeoTagger;
using PointlessWaymarks.WpfCommon.PhotoPreview;
using PointlessWaymarks.WpfCommon.StarRating;
using PointlessWaymarks.WpfCommon.Status;
using PointlessWaymarks.WpfCommon.Utility;
using Serilog;
using Point = NetTopologySuite.Geometries.Point;
using SearchOption = System.IO.SearchOption;

namespace PointlessWaymarks.PhotoMetadataBasicsGui.Controls;

[Observable]
[GenerateStatusCommands]
public partial class PhotoListContext : IDropTarget
{
    private static readonly Regex NameIncrementRegex = new(@"\s+\d{2,3}\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private bool _previewFilterUnratedOnly;
    private PhotoPreviewLauncher? _previewLauncher;
    private PhotoListGroupListItem? _previouslySelectedItem;
    private bool _suppressCollectionChangedRefresh;
    public bool BestGuessPrimaryIsRaw { get; set; }

    [NotObservable]
    public List<PhotoListGroupListItem> CurrentFilteredListItems =>
        FilteredItems?.Cast<PhotoListGroupListItem>().ToList()
        ?? [];

    public StarRatingContext FilterMinimumRatingEntry { get; set; } = StarRatingContext.CreateInstance();
    public StarRatingContext BulkRatingEntry { get; set; } = StarRatingContext.CreateInstance();
    public bool FilterNoRatingOnly { get; set; }
    public ICollectionView? FilteredItems { get; set; }
    public required ObservableRangeCollection<PhotoListGroupListItem> Items { get; set; }
    public PhotoListGroupListItem? SelectedItem { get; set; }
    public List<PhotoListGroupListItem> SelectedItems { get; set; } = [];
    public required StatusControlContext StatusContext { get; set; }

    internal static string AddNameIncrement(string? title, int increment)
    {
        return $"{RemoveNameIncrement(title)} {increment:00}";
    }

    internal static string RemoveNameIncrement(string? title)
    {
        return NameIncrementRegex.Replace(title ?? string.Empty, string.Empty).Trim();
    }

    public void DragOver(IDropInfo dropInfo)
    {
        var files = DragAndDropFilesHelper.DroppedFileNames(dropInfo, true);
        dropInfo.Effects = files.Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
    }

    public void Drop(IDropInfo dropInfo)
    {
        var directories = DragAndDropFilesHelper.DroppedDirectories(dropInfo);
        if (directories.Count > 0)
        {
            StatusContext.RunBlockingTask(() => ProcessDroppedDirectoriesToFileGroups(directories));
            return;
        }

        var files = DragAndDropFilesHelper.DroppedFiles(dropInfo, FileLocationTools.TempStorageDirectory(),
            true);
        if (files.Count == 0) return;
        StatusContext.RunBlockingTask(() => LoadItems(files));
    }

    [BlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task AddFeatureIntersectTags(PhotoListGroupListItem? toProcess, CancellationToken cancellationToken)
    {
        await AddFeatureIntersectTags([toProcess!], cancellationToken);
    }

    public async Task AddFeatureIntersectTags(List<PhotoListGroupListItem> toProcess,
        CancellationToken cancellationToken)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var errorList = new List<string>();
        var successList = new List<string>();
        var noTagsList = new List<string>();

        var processedCount = 0;

        cancellationToken.ThrowIfCancellationRequested();

        var intersectResults = new List<IntersectResult>();

        var settings = await PhotoMetadataBasicsGuiSettingTools.FeatureIntersectSettings(StatusContext);
        var bufferInFeet = Math.Max((double)(settings.BufferPointsAndLinesByFeet ?? 0M), 50);

        foreach (var loopGroup in toProcess)
        {
            var validLatLong = await loopGroup.HasValidLatLong();
            if (!validLatLong)
            {
                await StatusContext.ToastError("No valid Lat/Long to check?");
                return;
            }

            var point = new Point(loopGroup.LongitudeEntry.UserValue!.Value,
                loopGroup.LatitudeEntry.UserValue!.Value);

            var feature = bufferInFeet <= 0
                ? new Feature(point, new AttributesTable())
                : new Feature(PointTools.CreateCircle(loopGroup.LongitudeEntry.UserValue!.Value,
                    loopGroup.LatitudeEntry.UserValue!.Value, bufferInFeet), new AttributesTable());

            var intersectionResult = new IntersectResult(feature)
            {
                ContentId = loopGroup.ContentId,
                Description = "Photo Basic Metadata Tagging",
                OsmIsInPoints =
                {
                    new Coordinate(loopGroup.LongitudeEntry.UserValue!.Value,
                        loopGroup.LatitudeEntry.UserValue!.Value)
                }
            };

            settings.UseOsmOverpass = true;
            settings.OsmInTagging = true;

            intersectResults.Add(intersectionResult);
        }

        await intersectResults.IntersectionTags(settings,
            cancellationToken,
            StatusContext.ProgressTracker());

        foreach (var loopSelected in toProcess)
        {
            processedCount++;

            var title = string.IsNullOrWhiteSpace(loopSelected.TitleEntryContext.UserValue)
                ? "[Blank Title]"
                : loopSelected.TitleEntryContext.UserValue;

            try
            {
                var taggerResult = intersectResults.Single(x => x.ContentId == loopSelected.ContentId);


                if (!taggerResult.Tags.Any())
                {
                    noTagsList.Add($"{title} - no tags found");
                    StatusContext.Progress(
                        $"Processed - {title} - no tags found - Photo {processedCount} of {toProcess.Count}");
                    continue;
                }

                var taggerTags = taggerResult.Tags.Distinct().ToList();
                var cleanedTaggerTags = SlugTagTools.TagListCleanupToSpacedString(taggerTags);
                var combinedTags =
                    SlugTagTools.TagListCleanupToSpacedString(loopSelected.TagEntryContext.TagsList()
                        .Union(cleanedTaggerTags)
                        .ToList());
                loopSelected.TagEntryContext.Tags = SlugTagTools.TagListJoinToSpacedString(combinedTags);

                successList.Add(
                    $"{title} - found Tags {string.Join(", ", taggerResult.Tags)}");
                StatusContext.Progress(
                    $"Processed - {title} - found Tags {string.Join(", ", taggerResult.Tags)} - Photo {processedCount} of {toProcess.Count}");
            }
            catch (Exception e)
            {
                Log.Error(e,
                    $"Photo Save Error during Selected Photo Feature Intersection Tagging {title}, {loopSelected.ContentId}");
                errorList.Add(
                    $"Save Failed! Photo: {title}, {e.Message}");
            }

            if (cancellationToken.IsCancellationRequested) break;
        }

        if (errorList.Any())
        {
            var bodyBuilder = new StringBuilder();
            bodyBuilder.AppendLine(
                $"There were errors getting Feature Intersection Tags and saving items - Errors: {errorList.Count}, Success: {successList.Count}, No Tags: {noTagsList.Count}.");
            bodyBuilder.AppendLine();
            bodyBuilder.AppendFormat("Errors:");
            bodyBuilder.AppendLine(string.Join(Environment.NewLine, errorList));
            bodyBuilder.AppendLine();
            bodyBuilder.AppendFormat("Successes:");
            bodyBuilder.AppendLine(string.Join(Environment.NewLine, successList));
            bodyBuilder.AppendLine();
            bodyBuilder.AppendFormat("No Tags Found:");
            bodyBuilder.AppendLine(string.Join(Environment.NewLine, noTagsList));

            await StatusContext.ShowMessageWithOkButton("Feature Intersection Errors", bodyBuilder.ToString());
        }
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task AddFeatureIntersectTagsForAll(CancellationToken cancellationToken)
    {
        await AddFeatureIntersectTags(CurrentFilteredListItems, cancellationToken);
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task AddFeatureIntersectTagsForSelected(CancellationToken cancellationToken)
    {
        await AddFeatureIntersectTags(SelectedItems, cancellationToken);
    }

    public async Task AddTags(List<PhotoListGroupListItem> toApplyTo, string tags)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (toApplyTo.Count == 0) return;

        foreach (var item in toApplyTo) item.TagEntryContext.TryAddTags(tags);
    }

    [BlockingCommand]
    [StopAndWarnIfNoItems]
    public async Task AddTagsToAll()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var frozenSelected = CurrentFilteredListItems.ToList();

        var toAddString = await StatusContext.ShowStringEntry("Add Tags to All Items", "Comma Separated Tags:", "");
        if (!toAddString.Item1)
        {
            await StatusContext.ToastWarning("Add Tags Cancelled");
            return;
        }

        if (string.IsNullOrWhiteSpace(toAddString.Item2))
        {
            await StatusContext.ToastWarning("Nothing Entered?");
            return;
        }

        var tagString = SlugTagTools.CreateRelaxedInputSpacedString(true, toAddString.Item2, [',', ' ', '-', '_'])
            .ToLower();

        if (string.IsNullOrWhiteSpace(tagString))
        {
            await StatusContext.ToastWarning("No Valid Tags Entered?");
            return;
        }

        await AddTags(frozenSelected, tagString);
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task AddTagsToSelected()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var frozenSelected = SelectedItems.ToList();

        var toAddString = await StatusContext.ShowStringEntry("Add Tags to Selected", "Comma Separated Tags:", "");
        if (!toAddString.Item1)
        {
            await StatusContext.ToastWarning("Add Tags Cancelled");
            return;
        }

        if (string.IsNullOrWhiteSpace(toAddString.Item2))
        {
            await StatusContext.ToastWarning("Nothing Entered?");
            return;
        }

        var tagString = SlugTagTools.CreateRelaxedInputSpacedString(true, toAddString.Item2, [',', ' ', '-', '_'])
            .ToLower();

        if (string.IsNullOrWhiteSpace(tagString))
        {
            await StatusContext.ToastWarning("No Valid Tags Entered?");
            return;
        }

        ;

        await AddTags(frozenSelected, tagString);
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task SetRatingForSelectedGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var frozenSelected = SelectedItems.ToList();
        if (frozenSelected.Count == 0) return;

        foreach (var group in frozenSelected) group.RatingEntry.UserValue = BulkRatingEntry.UserValue;

        await StatusContext.ToastSuccess(
            $"Set rating to {BulkRatingEntry.UserValue} stars for {frozenSelected.Count} selected group(s).");
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task ClearRatingForSelectedGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var frozenSelected = SelectedItems.ToList();
        if (frozenSelected.Count == 0) return;

        foreach (var group in frozenSelected) group.RatingEntry.UserValue = 0;

        await StatusContext.ToastSuccess($"Cleared ratings for {frozenSelected.Count} selected group(s).");
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task IncrementNameSelectedGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var selectedGroups = Items.Where(SelectedItems.Contains).ToList();
        for (var index = 0; index < selectedGroups.Count; index++)
        {
            var group = selectedGroups[index];
            group.TitleEntryContext.UserValue = AddNameIncrement(group.TitleEntryContext.UserValue, index + 1);
        }

        await StatusContext.ToastSuccess($"Added name increments to {selectedGroups.Count} selected group(s).");
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task RemoveIncrementSelectedGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var selectedGroups = Items.Where(SelectedItems.Contains).ToList();
        foreach (var group in selectedGroups)
            group.TitleEntryContext.UserValue = RemoveNameIncrement(group.TitleEntryContext.UserValue);

        await StatusContext.ToastSuccess($"Removed name increments from {selectedGroups.Count} selected group(s).");
    }

    /// <summary>
    ///     Determines the next item that should be selected when the specified items are removed or become hidden.
    ///     If the current SelectedItem is not being removed and is visible, it remains selected.
    ///     Otherwise, selects the closest remaining visible list item above the removed item;
    ///     if everything through the top of the list is removed, selects the first remaining visible item below.
    ///     Must be called on the UI thread before the items are removed from Items (or while reference position is known).
    /// </summary>
    private PhotoListGroupListItem? CalculateNextSelectedItem(IReadOnlyList<PhotoListGroupListItem> itemsToRemove)
    {
        if (FilteredItems == null) return null;

        var visible = FilteredItems.Cast<PhotoListGroupListItem>().ToList();
        if (visible.Count == 0) return null;

        var itemsToRemoveSet = new HashSet<PhotoListGroupListItem>(itemsToRemove);
        var remainingVisible = visible.Where(x => !itemsToRemoveSet.Contains(x)).ToList();
        if (remainingVisible.Count == 0) return null;

        if (SelectedItem != null && !itemsToRemoveSet.Contains(SelectedItem) && visible.Contains(SelectedItem))
            return SelectedItem;

        var reference = SelectedItem ?? _previouslySelectedItem;
        if (reference == null) return remainingVisible.FirstOrDefault();

        var referenceIndex = Items.IndexOf(reference);
        if (referenceIndex < 0)
        {
            var visibleRefIndex = visible.IndexOf(reference);
            if (visibleRefIndex >= 0)
            {
                for (var i = visibleRefIndex - 1; i >= 0; i--)
                    if (!itemsToRemoveSet.Contains(visible[i]))
                        return visible[i];

                for (var i = visibleRefIndex + 1; i < visible.Count; i++)
                    if (!itemsToRemoveSet.Contains(visible[i]))
                        return visible[i];
            }

            return remainingVisible.FirstOrDefault();
        }

        var visibleSet = visible.ToHashSet();

        for (var i = referenceIndex - 1; i >= 0; i--)
        {
            var candidate = Items[i];
            if (!itemsToRemoveSet.Contains(candidate) && visibleSet.Contains(candidate))
                return candidate;
        }

        for (var i = referenceIndex + 1; i < Items.Count; i++)
        {
            var candidate = Items[i];
            if (!itemsToRemoveSet.Contains(candidate) && visibleSet.Contains(candidate))
                return candidate;
        }

        return remainingVisible.FirstOrDefault();
    }

    public static async Task<PhotoListContext> CreateInstance(StatusControlContext? statusContext)
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var factoryReturn = new PhotoListContext
        {
            Items = new ObservableRangeCollection<PhotoListGroupListItem>(),
            StatusContext = statusContext ?? await StatusControlContext.CreateInstance()
        };

        factoryReturn.BuildCommands();

        var settings = PhotoMetadataBasicsGuiSettingTools.ReadSettings();
        factoryReturn.BestGuessPrimaryIsRaw = settings.BestGuessPrimaryIsRaw;

        factoryReturn.FilteredItems = CollectionViewSource.GetDefaultView(factoryReturn.Items);
        factoryReturn.FilteredItems.Filter = o =>
            o is PhotoListGroupListItem item &&
            item.RatingEntry.UserValue >= factoryReturn.FilterMinimumRatingEntry.UserValue &&
            (!factoryReturn.FilterNoRatingOnly || item.RatingEntry.UserValue == 0);

        await ThreadSwitcher.ResumeBackgroundAsync();

        factoryReturn.FilterMinimumRatingEntry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StarRatingContext.UserValue))
            {
                factoryReturn.FilteredItems?.Refresh();
                factoryReturn.EnsureSelectedItemVisible();
            }
        };

        factoryReturn.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName is nameof(FilterNoRatingOnly))
            {
                factoryReturn.FilteredItems?.Refresh();
                factoryReturn.EnsureSelectedItemVisible();
            }

            if (e.PropertyName is nameof(BestGuessPrimaryIsRaw))
            {
                foreach (var loopItems in factoryReturn.Items)
                    loopItems.BestGuessPrimaryIsRaw = factoryReturn.BestGuessPrimaryIsRaw;

                var current = PhotoMetadataBasicsGuiSettingTools.ReadSettings();
                current.BestGuessPrimaryIsRaw = factoryReturn.BestGuessPrimaryIsRaw;
                await PhotoMetadataBasicsGuiSettingTools.WriteSettings(current);
            }
        };

        factoryReturn.Items.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                foreach (var item in factoryReturn.Items)
                {
                    item.RatingEntry.PropertyChanged -= factoryReturn.OnItemRatingChanged;
                    item.RatingEntry.PropertyChanged += factoryReturn.OnItemRatingChanged;

                    item.PrimaryPhotoChanged -= factoryReturn.OnGroupPrimaryPhotoChanged;
                    item.PrimaryPhotoChanged += factoryReturn.OnGroupPrimaryPhotoChanged;
                }
            }
            else
            {
                if (args.NewItems != null)
                    foreach (PhotoListGroupListItem newItem in args.NewItems)
                    {
                        newItem.RatingEntry.PropertyChanged += factoryReturn.OnItemRatingChanged;
                        newItem.PrimaryPhotoChanged += factoryReturn.OnGroupPrimaryPhotoChanged;
                    }

                if (args.OldItems != null)
                    foreach (PhotoListGroupListItem oldItem in args.OldItems)
                    {
                        oldItem.RatingEntry.PropertyChanged -= factoryReturn.OnItemRatingChanged;
                        oldItem.PrimaryPhotoChanged -= factoryReturn.OnGroupPrimaryPhotoChanged;
                    }
            }

            if (factoryReturn._suppressCollectionChangedRefresh) return;

            factoryReturn.FilteredItems?.Refresh();
            if (factoryReturn.FilteredItems != null && args.Action == NotifyCollectionChangedAction.Remove &&
                args.OldStartingIndex >= 0 &&
                (factoryReturn.SelectedItem == null || !factoryReturn.FilteredItems.Cast<PhotoListGroupListItem>()
                    .Contains(factoryReturn.SelectedItem)))
            {
                var visible = factoryReturn.FilteredItems.Cast<PhotoListGroupListItem>().ToHashSet();
                if (visible.Count == 0)
                {
                    factoryReturn.SelectedItem = null;
                }
                else
                {
                    PhotoListGroupListItem? selected = null;
                    for (var i = args.OldStartingIndex - 1; i >= 0; i--)
                        if (visible.Contains(factoryReturn.Items[i]))
                        {
                            selected = factoryReturn.Items[i];
                            break;
                        }

                    if (selected == null)
                        for (var i = args.OldStartingIndex; i < factoryReturn.Items.Count; i++)
                            if (visible.Contains(factoryReturn.Items[i]))
                            {
                                selected = factoryReturn.Items[i];
                                break;
                            }

                    factoryReturn.SelectedItem = selected ?? visible.First();
                }
            }
            else
            {
                factoryReturn.EnsureSelectedItemVisible();
            }
        };

        WeakReferenceMessenger.Default.Register<PhotoPreviewNextItemMessage>(factoryReturn,
            (r, _) => ((PhotoListContext)r).StatusContext.RunFireAndForgetNonBlockingTask(
                ((PhotoListContext)r).OnPreviewNextItem));
        WeakReferenceMessenger.Default.Register<PhotoPreviewPreviousItemMessage>(factoryReturn,
            (r, _) => ((PhotoListContext)r).StatusContext.RunFireAndForgetNonBlockingTask(
                ((PhotoListContext)r).OnPreviewPreviousItem));
        WeakReferenceMessenger.Default.Register<PhotoItemRatingChangedMessage>(factoryReturn,
            (r, m) => ((PhotoListContext)r).StatusContext.RunFireAndForgetNonBlockingTask(() =>
                ((PhotoListContext)r).OnRatingChangedFromPreview(m.Value)));
        WeakReferenceMessenger.Default.Register<PhotoPreviewFilterUnratedMessage>(factoryReturn,
            (r, m) => ((PhotoListContext)r)._previewFilterUnratedOnly = m.Value);

        factoryReturn.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SelectedItem)) return;

            if (factoryReturn.SelectedItem != null)
                factoryReturn._previouslySelectedItem = factoryReturn.SelectedItem;

            if (factoryReturn._previewLauncher is { IsRunning: true })
                factoryReturn.SendPreviewRequest();
        };

        return factoryReturn;
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task DeleteAllFilesInSelectedGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var frozenGroups = SelectedItems.ToList();
        if (frozenGroups.Count == 0) return;

        var errors = new ConcurrentBag<string>();
        var deletedGroups = new ConcurrentBag<PhotoListGroupListItem>();
        var fileDeleteCount = 0;

        Parallel.ForEach(frozenGroups, group =>
        {
            var groupHadErrors = false;
            foreach (var fileItem in group.Items.ToList())
                try
                {
                    FileAndFolderTools.SendToRecycleBinWithRetry(fileItem.PhotoFile.FullName, 2);
                    Interlocked.Increment(ref fileDeleteCount);
                }
                catch (Exception ex)
                {
                    groupHadErrors = true;
                    errors.Add($"{fileItem.PhotoFile.Name}: {ex.Message}");
                }

            if (!groupHadErrors) deletedGroups.Add(group);
        });

        await ThreadSwitcher.ResumeForegroundAsync();
        RemoveGroups(deletedGroups.ToList());

        if (!errors.IsEmpty)
            await StatusContext.ShowMessageWithOkButton("Delete Errors",
                string.Join(Environment.NewLine, errors));
        else
            await StatusContext.ToastSuccess($"Deleted {fileDeleteCount} file(s) from {deletedGroups.Count} group(s).");
    }

    [BlockingCommand]
    public async Task DeleteFilteredOutGroups()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (FilteredItems == null) return;

        var visibleSet = FilteredItems.Cast<PhotoListGroupListItem>().ToHashSet();
        var hiddenGroups = Items.Where(x => !visibleSet.Contains(x)).ToList();

        if (hiddenGroups.Count == 0)
        {
            await StatusContext.ToastWarning("No filtered-out groups to delete.");
            return;
        }

        var fileDeleteCount = 0;
        var errors = new ConcurrentBag<string>();
        var deletedGroups = new ConcurrentBag<PhotoListGroupListItem>();

        Parallel.ForEach(hiddenGroups, group =>
        {
            var groupHadErrors = false;
            foreach (var fileItem in group.Items.ToList())
                try
                {
                    FileAndFolderTools.SendToRecycleBinWithRetry(fileItem.PhotoFile.FullName, 2);
                    Interlocked.Increment(ref fileDeleteCount);
                }
                catch (Exception ex)
                {
                    groupHadErrors = true;
                    errors.Add($"{fileItem.PhotoFile.Name}: {ex.Message}");
                }

            if (!groupHadErrors) deletedGroups.Add(group);
        });

        await ThreadSwitcher.ResumeForegroundAsync();
        RemoveGroups(deletedGroups.ToList());

        if (!errors.IsEmpty)
            await StatusContext.ShowMessageWithOkButton("Delete Errors",
                string.Join(Environment.NewLine, errors));
        else
            await StatusContext.ToastSuccess(
                $"Deleted {fileDeleteCount} file(s) from {deletedGroups.Count} filtered-out group(s).");
    }

    [BlockingCommand]
    public async Task DeleteGroupsWithNoRating()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var unratedGroups = CurrentFilteredListItems.Where(x => x.RatingEntry.UserValue < 1).ToList();
        if (unratedGroups.Count == 0) return;

        var errors = new ConcurrentBag<string>();
        var deletedGroups = new ConcurrentBag<PhotoListGroupListItem>();
        var fileDeleteCount = 0;

        Parallel.ForEach(unratedGroups, group =>
        {
            var groupHadErrors = false;
            foreach (var fileItem in group.Items.ToList())
                try
                {
                    FileAndFolderTools.SendToRecycleBinWithRetry(fileItem.PhotoFile.FullName, 2);
                    Interlocked.Increment(ref fileDeleteCount);
                }
                catch (Exception ex)
                {
                    groupHadErrors = true;
                    errors.Add($"{fileItem.PhotoFile.Name}: {ex.Message}");
                }

            if (!groupHadErrors) deletedGroups.Add(group);
        });

        await ThreadSwitcher.ResumeForegroundAsync();
        RemoveGroups(deletedGroups.ToList());

        if (!errors.IsEmpty)
            await StatusContext.ShowMessageWithOkButton("Delete Errors",
                string.Join(Environment.NewLine, errors));
        else
            await StatusContext.ToastSuccess(
                $"Deleted {fileDeleteCount} file(s) from {deletedGroups.Count} unrated group(s).");
    }

    [BlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task DeleteSelectedFiles(PhotoListGroupListItem? listItem)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var selectedFiles = listItem!.SelectedItems.ToList();

        if (selectedFiles.Count < 1)
        {
            await StatusContext.ToastWarning("Select at least one file to delete.");
            return;
        }

        var errors = new ConcurrentBag<string>();
        var deleted = new ConcurrentBag<PhotoListFileItem>();

        Parallel.ForEach(selectedFiles, loopFile =>
        {
            try
            {
                FileAndFolderTools.SendToRecycleBinWithRetry(loopFile.PhotoFile.FullName, 2);
                deleted.Add(loopFile);
            }
            catch (Exception ex)
            {
                errors.Add($"{loopFile.PhotoFile.Name}: {ex.Message}");
            }
        });

        await ThreadSwitcher.ResumeForegroundAsync();

        foreach (var loopDeleted in deleted)
            listItem.Items.Remove(loopDeleted);

        if (listItem.Items.Count == 0)
            RemoveGroups([listItem]);

        if (!errors.IsEmpty)
            await StatusContext.ShowMessageWithOkButton("Delete Errors",
                string.Join(Environment.NewLine, errors));
    }

    /// <summary>
    ///     If the current SelectedItem is no longer visible after a filter refresh,
    ///     selects the closest remaining visible item above the previous position,
    ///     or the first remaining visible item below if everything through the top is hidden.
    ///     Must be called on the UI thread.
    /// </summary>
    private void EnsureSelectedItemVisible()
    {
        if (FilteredItems == null) return;

        var visible = FilteredItems.Cast<PhotoListGroupListItem>().ToHashSet();

        if (SelectedItem != null && visible.Contains(SelectedItem)) return;

        if (visible.Count == 0)
        {
            SelectedItem = null;
            return;
        }

        var reference = SelectedItem ?? _previouslySelectedItem;
        var previousIndex = reference != null ? Items.IndexOf(reference) : -1;

        if (previousIndex >= 0)
        {
            for (var i = previousIndex - 1; i >= 0; i--)
                if (visible.Contains(Items[i]))
                {
                    SelectedItem = Items[i];
                    return;
                }

            for (var i = previousIndex + 1; i < Items.Count; i++)
                if (visible.Contains(Items[i]))
                {
                    SelectedItem = Items[i];
                    return;
                }
        }

        SelectedItem = visible.First();
    }

    internal static string GetGroupingBaseName(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);

        if (extension.Equals(".gcd", StringComparison.OrdinalIgnoreCase))
            baseName = Path.GetFileNameWithoutExtension(baseName);

        const string greycardSuffix = ".greycard";
        if (baseName.EndsWith(greycardSuffix, StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^greycardSuffix.Length];

        return baseName;
    }

    /// <summary>
    ///     Given an anchor file, finds all related files in the same directory by matching
    ///     base name prefixes (bidirectional with separator boundary) and numbered suffix
    ///     variants (when a base root file exists).
    /// </summary>
    internal static List<FileInfo> FindRelatedFiles(FileInfo anchor)
    {
        var dir = anchor.Directory;
        if (dir is not { Exists: true }) return [anchor];

        var baseName = GetGroupingBaseName(anchor.Name);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { anchor.FullName };
        var result = new List<FileInfo> { anchor };

        // Pre-compute the numbered suffix root (e.g. "photo" from "photo-1" or "photo_2")
        string? numberRoot = null;
        var suffixMatch = Regex.Match(baseName, @"^(.+)[_-]\d{1,2}$");
        if (suffixMatch.Success)
            numberRoot = suffixMatch.Groups[1].Value;

        var dirFiles = dir.GetFiles("*", SearchOption.TopDirectoryOnly);

        var hasRootFile = numberRoot is not null
                          && dirFiles.Any(f =>
                              GetGroupingBaseName(f.Name)
                                  .Equals(numberRoot, StringComparison.OrdinalIgnoreCase));

        foreach (var f in dirFiles)
        {
            if (!seen.Add(f.FullName)) continue;

            var candidateBase = GetGroupingBaseName(f.Name);

            // Same base name, different extension
            if (candidateBase.Equals(baseName, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(f);
                continue;
            }

            // Forward prefix: candidate starts with anchor's base name + separator
            if (candidateBase.Length > baseName.Length
                && candidateBase.StartsWith(baseName, StringComparison.OrdinalIgnoreCase)
                && IsGroupingSeparator(candidateBase[baseName.Length]))
            {
                var remainder = candidateBase[(baseName.Length + 1)..];
                if (!StartsWithLongNumericSequence(remainder))
                {
                    result.Add(f);
                    continue;
                }
            }

            // Reverse prefix: anchor starts with candidate's base name + separator
            // (e.g. anchor "2026_Base-Deep Prime 3" finds "2026_Base")
            if (baseName.Length > candidateBase.Length
                && baseName.StartsWith(candidateBase, StringComparison.OrdinalIgnoreCase)
                && IsGroupingSeparator(baseName[candidateBase.Length]))
            {
                var remainder = baseName[(candidateBase.Length + 1)..];
                if (!StartsWithLongNumericSequence(remainder))
                {
                    result.Add(f);
                    continue;
                }
            }

            // Numbered suffix grouping: if anchor is "root-N" or "root_N" and "root.xxx" exists in directory,
            // match "root" and "root-M" / "root_M". If anchor is "root", also match "root-M" / "root_M".
            if (hasRootFile && numberRoot is not null
                            && (candidateBase.Equals(numberRoot, StringComparison.OrdinalIgnoreCase)
                                || Regex.IsMatch(candidateBase, $@"^{Regex.Escape(numberRoot)}[_-]\d{{1,2}}$",
                                    RegexOptions.IgnoreCase)))
            {
                result.Add(f);
                continue;
            }

            if (numberRoot is null
                && Regex.IsMatch(candidateBase, $@"^{Regex.Escape(baseName)}[_-]\d{{1,2}}$",
                    RegexOptions.IgnoreCase))
                result.Add(f);
        }

        return result;
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task GeoTagAllItemsItems(CancellationToken cancellationToken)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        await GeoTagItems(CurrentFilteredListItems.SelectMany(g => g.Items).ToList(), cancellationToken);
    }

    public async Task GeoTagItems(List<PhotoListFileItem> toTag, CancellationToken cancellationToken)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        List<string>? gpsFiles = null;
        var settings = PhotoMetadataBasicsGuiSettingTools.ReadSettings();

        if (!string.IsNullOrWhiteSpace(settings.DefaultGpxDirectory) && Directory.Exists(settings.DefaultGpxDirectory))
        {
            var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".gpx", ".tcx", ".fit" };

            gpsFiles =
            [
                .. Directory.EnumerateFiles(settings.DefaultGpxDirectory)
                    .Where(file => allowedExtensions.Contains(Path.GetExtension(file)))
            ];
        }

        var window =
            await FileBasedGeoTaggerWindow.CreateInstance(toTag.Select(x => x.PhotoFile.FullName).ToList(),
                initialGpsFiles: gpsFiles);

        window.CloseAfterWrite = true;

        await window.PositionWindowAndShowDialogOnUiThread();
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task GeoTagSelectedItems(CancellationToken cancellationToken)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();
        var filesFromSelected = SelectedItems.SelectMany(g => g.Items).ToList();

        await GeoTagItems(filesFromSelected, cancellationToken);
    }

    private FileInfo? GetCurrentPrimaryFile()
    {
        var group = SelectedItem;
        if (group == null) return null;

        var primary = group.Items.FirstOrDefault(x => x.IsPrimaryPhoto) ?? group.Items.FirstOrDefault();
        return primary?.PhotoFile;
    }

    private static FileInfo? GetPrimaryFileForGroup(PhotoListGroupListItem group)
    {
        var primary = group.Items.FirstOrDefault(x => x.IsPrimaryPhoto) ?? group.Items.FirstOrDefault();
        return primary?.PhotoFile;
    }

    private static bool IsGroupingSeparator(char c)
    {
        return c is '-' or ' ';
    }

    private static bool StartsWithLongNumericSequence(string value)
    {
        return Regex.IsMatch(value, @"^\d{3,}");
    }

    [NonBlockingCommand]
    public async Task LaunchPreviewWindow()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var primaryFile = GetCurrentPrimaryFile();
        if (primaryFile == null)
        {
            await StatusContext.ToastWarning("No primary photo selected to preview.");
            return;
        }

        if (_previewLauncher == null)
        {
            _previewLauncher = new PhotoPreviewLauncher();
            _previewLauncher.RatingChangedReceived += (_, e) =>
            {
                StatusContext.RunFireAndForgetNonBlockingTask(() =>
                    OnRatingChangedFromPreview(new PhotoItemRatingChangedData(e.FilePath, e.Rating, e.SenderId)));
            };
            _previewLauncher.NavigateReceived += (_, e) =>
            {
                if (e.Direction.Equals("Next", StringComparison.OrdinalIgnoreCase))
                    StatusContext.RunFireAndForgetNonBlockingTask(OnPreviewNextItem);
                else if (e.Direction.Equals("Previous", StringComparison.OrdinalIgnoreCase))
                    StatusContext.RunFireAndForgetNonBlockingTask(OnPreviewPreviousItem);
            };
            _previewLauncher.FilterUnratedReceived += (_, e) => { _previewFilterUnratedOnly = e.FilterUnratedOnly; };
            _previewLauncher.ProcessExited += (_, _) => { StatusContext.Progress("Photo Preview window closed."); };
        }

        var title = SelectedItem?.TitleEntryContext.UserValue.TrimNullToEmpty() ?? primaryFile.Name;
        var rating = SelectedItem?.RatingEntry.UserValue ?? 0;

        var launched = await _previewLauncher.EnsureRunningAsync(primaryFile.FullName, title, rating);
        if (launched)
            SendPreviewRequest();
        else
            await StatusContext.ToastError("Could not launch Photo Preview application.");
    }

    public async Task LoadItems(List<string> files)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (files.Count < 1)
        {
            await StatusContext.ToastError("No files to load.");
            return;
        }

        StatusContext.Progress($"Loading {files.Count} file(s)...");

        List<FileInfo> confirmedFiles = [];

        foreach (var file in files)
        {
            if (!File.Exists(file)) continue;
            var fullPath = Path.GetFullPath(file);
            if (confirmedFiles.Any(x => x.FullName.Equals(fullPath, StringComparison.OrdinalIgnoreCase))) continue;
            confirmedFiles.Add(new FileInfo(fullPath));
        }

        // If a single file was dropped, expand the set with likely related files in the same folder.
        if (confirmedFiles.Count == 1) confirmedFiles = FindRelatedFiles(confirmedFiles[0]);

        var group = await PhotoListGroupListItem.CreateInstance(StatusContext, confirmedFiles, BestGuessPrimaryIsRaw);

        await ThreadSwitcher.ResumeForegroundAsync();
        Items.Add(group);
        StatusContext.Progress($"Added group with {group.Items.Count} item(s).");
    }

    [BlockingCommand]
    public async Task MergeSelectedGroups()
    {
        if (SelectedItems.Count < 2)
        {
            await StatusContext.ToastWarning("Select at least two groups to merge.");
            return;
        }

        var frozenSelectedItems = SelectedItems.ToList();
        var firstItem = frozenSelectedItems[0];

        for (var i = 1; i < frozenSelectedItems.Count; i++)
        {
            await firstItem.AddFiles(frozenSelectedItems[i].Items.Select(x => x.PhotoFile).ToList());

            await RemoveGroup(frozenSelectedItems[i]);
        }
    }

    private void OnGroupPrimaryPhotoChanged(object? sender, EventArgs e)
    {
        if (sender is PhotoListGroupListItem group && group == SelectedItem)
            StatusContext.RunFireAndForgetNonBlockingTask(async () =>
            {
                await ThreadSwitcher.ResumeForegroundAsync();
                if (group == SelectedItem)
                    SendPreviewRequest();
            });
    }

    private void OnItemRatingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StarRatingContext.UserValue))
            StatusContext.RunNonBlockingTask(async () =>
            {
                if (!FilterNoRatingOnly && FilterMinimumRatingEntry.UserValue == 0 &&
                    !_previewFilterUnratedOnly) return;
                await ThreadSwitcher.ResumeForegroundAsync();
                FilteredItems?.Refresh();
                EnsureSelectedItemVisible();
            });
    }

    private async Task OnPreviewNextItem()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (SelectedItem == null || FilteredItems == null) return;

        var visible = FilteredItems.Cast<PhotoListGroupListItem>().ToList();
        if (visible.Count == 0) return;

        var currentIndex = visible.IndexOf(SelectedItem);
        if (currentIndex < 0) return;

        for (var i = 1; i <= visible.Count; i++)
        {
            var candidate = visible[(currentIndex + i) % visible.Count];

            if (_previewFilterUnratedOnly && candidate.RatingEntry.UserValue > 0) continue;

            await ThreadSwitcher.ResumeForegroundAsync();
            SelectedItem = candidate;
            return;
        }
    }

    private async Task OnPreviewPreviousItem()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (SelectedItem == null || FilteredItems == null) return;

        var visible = FilteredItems.Cast<PhotoListGroupListItem>().ToList();
        if (visible.Count == 0) return;

        var currentIndex = visible.IndexOf(SelectedItem);
        if (currentIndex < 0) return;

        for (var i = 1; i <= visible.Count; i++)
        {
            var candidate = visible[(currentIndex - i + visible.Count) % visible.Count];

            if (_previewFilterUnratedOnly && candidate.RatingEntry.UserValue > 0) continue;

            await ThreadSwitcher.ResumeForegroundAsync();
            SelectedItem = candidate;
            return;
        }
    }

    private async Task OnRatingChangedFromPreview(PhotoItemRatingChangedData data)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var matchingItem = Items.FirstOrDefault(i =>
            i.Items.Any(x =>
                string.Equals(x.PhotoFile.FullName, data.FullFilePath, StringComparison.OrdinalIgnoreCase)));

        if (matchingItem != null)
        {
            matchingItem.RatingEntry.UserValue = data.Rating;
            if (FilterNoRatingOnly || FilterMinimumRatingEntry.UserValue > 0 || _previewFilterUnratedOnly)
            {
                await ThreadSwitcher.ResumeForegroundAsync();
                FilteredItems?.Refresh();
                if (matchingItem == SelectedItem) EnsureSelectedItemVisible();
            }
        }
    }

    public async Task ProcessDroppedDirectoriesToFileGroups(List<string> directories)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        StatusContext.Progress($"Processing {directories.Count} dropped directories...");

        var fileGroups = new List<List<string>>();

        foreach (var dirPath in directories)
        {
            var dirInfo = new DirectoryInfo(dirPath);
            if (!dirInfo.Exists) continue;

            var files = dirInfo.GetFiles();
            StatusContext.Progress($"Scanning {files.Length} file(s) in {dirInfo.FullName}...");

            foreach (var file in files)
            {
                if (!processed.Add(file.FullName)) continue;

                var related = FindRelatedFiles(file);
                foreach (var f in related) processed.Add(f.FullName);

                var fileGroup = related.Select(f => f.FullName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                if (fileGroup.Count > 0)
                {
                    StatusContext.Progress(
                        $"Found group of {fileGroup.Count} related file(s) starting with {file.Name}...");
                    fileGroups.Add(fileGroup);
                }
            }
        }

        var groupListItems = new ConcurrentBag<PhotoListGroupListItem>();

        Parallel.ForEach(fileGroups, fileGroup =>
        {
            var groupItem = PhotoListGroupListItem
                .CreateInstance(StatusContext, fileGroup.Select(f => new FileInfo(f)).ToList(), BestGuessPrimaryIsRaw)
                .Result;
            StatusContext.Progress(
                $"Created group for {fileGroup.Count} file(s) starting with {Path.GetFileName(fileGroup[0])}...");
            groupListItems.Add(groupItem);
        });

        var toAdd = groupListItems.OrderBy(g => g.Items.FirstOrDefault(x => x.IsPrimaryPhoto)?.PhotoFile.Name).ToList();

        StatusContext.Progress($"Adding {toAdd.Count} groups to the list...");

        await ThreadSwitcher.ResumeForegroundAsync();

        Items.AddRange(toAdd);

        FilteredItems?.Refresh();
        EnsureSelectedItemVisible();
    }

    [BlockingCommand]
    [StopAndWarnIfNoItems]
    public async Task RemoveAllGroups()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var frozenItems = CurrentFilteredListItems.ToList();
        if (frozenItems.Count == 0) return;

        RemoveGroups(frozenItems);
    }

    [BlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task RemoveGroup(PhotoListGroupListItem? toRemove)
    {
        if (toRemove == null) return;
        await ThreadSwitcher.ResumeForegroundAsync();

        RemoveGroups([toRemove]);
    }

    private void RemoveGroups(IReadOnlyList<PhotoListGroupListItem> groupsToRemove)
    {
        if (groupsToRemove.Count == 0) return;

        var nextSelected = CalculateNextSelectedItem(groupsToRemove);
        var removingAll = groupsToRemove.Count == Items.Count && groupsToRemove.All(Items.Contains);

        try
        {
            _suppressCollectionChangedRefresh = true;

            if (removingAll)
            {
                foreach (var item in Items)
                {
                    item.RatingEntry.PropertyChanged -= OnItemRatingChanged;
                    item.PrimaryPhotoChanged -= OnGroupPrimaryPhotoChanged;
                }

                Items.Clear();
            }
            else
            {
                foreach (var item in groupsToRemove)
                {
                    item.RatingEntry.PropertyChanged -= OnItemRatingChanged;
                    item.PrimaryPhotoChanged -= OnGroupPrimaryPhotoChanged;
                    Items.Remove(item);
                }
            }
        }
        finally
        {
            _suppressCollectionChangedRefresh = false;
        }

        FilteredItems?.Refresh();
        SelectedItem = nextSelected;
        if (SelectedItem != null)
            _previouslySelectedItem = SelectedItem;
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task RemoveSelectedGroups()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var frozenSelected = SelectedItems.ToList();
        if (frozenSelected.Count == 0) return;

        RemoveGroups(frozenSelected);
    }

    [BlockingCommand]
    public async Task RenameFilesAllItems(CancellationToken cancellationToken)
    {
        var toRename = CurrentFilteredListItems.ToList();

        foreach (var loopSelected in toRename) await loopSelected.RenameFiles();
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task RenameFilesSelectedItems(CancellationToken cancellationToken)
    {
        var frozenSelected = SelectedItems;

        foreach (var loopSelected in frozenSelected) await loopSelected.RenameFiles();
    }

    public PhotoListGroupListItem? SelectedListItem()
    {
        return SelectedItem;
    }

    public List<PhotoListGroupListItem> SelectedListItems()
    {
        return SelectedItems;
    }

    public void SendPreviewRequest()
    {
        var primaryFile = GetCurrentPrimaryFile();
        if (primaryFile == null)
        {
            WeakReferenceMessenger.Default.Send(new PhotoPreviewClearMessage());
            _previewLauncher?.SendClearPreview();
            return;
        }

        var title = SelectedItem?.TitleEntryContext.UserValue.TrimNullToEmpty() ?? primaryFile.Name;
        var rating = SelectedItem?.RatingEntry.UserValue ?? 0;

        var upcomingPaths = new List<string>();

        var visible = FilteredItems?.Cast<PhotoListGroupListItem>().ToList();
        var currentIndex = visible != null && SelectedItem != null ? visible.IndexOf(SelectedItem) : -1;

        if (currentIndex >= 0 && visible != null)
        {
            // Collect forward paths for prefetch
            var collected = 0;
            for (var i = 1; i <= visible.Count && collected < 5; i++)
            {
                var candidate = visible[(currentIndex + i) % visible.Count];

                if (_previewFilterUnratedOnly && candidate.RatingEntry.UserValue > 0) continue;

                var candidateFile = GetPrimaryFileForGroup(candidate);
                if (candidateFile != null)
                {
                    upcomingPaths.Add(candidateFile.FullName);
                    collected++;
                }
            }

            // Collect backward paths so back-navigation is also cached
            collected = 0;
            for (var i = 1; i <= visible.Count && collected < 3; i++)
            {
                var candidate = visible[(currentIndex - i + visible.Count) % visible.Count];

                if (_previewFilterUnratedOnly && candidate.RatingEntry.UserValue > 0) continue;

                var candidateFile = GetPrimaryFileForGroup(candidate);
                if (candidateFile != null)
                {
                    upcomingPaths.Add(candidateFile.FullName);
                    collected++;
                }
            }
        }

        var upcoming = upcomingPaths.Count > 0 ? upcomingPaths : null;
        WeakReferenceMessenger.Default.Send(
            new PhotoPreviewRequestMessage(new PhotoPreviewRequestData(primaryFile.FullName, title, rating, upcoming)));

        if (_previewLauncher is { IsRunning: true })
            _previewLauncher.SendPreviewRequest(primaryFile.FullName, title, rating, upcoming);
    }

    [NonBlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task ShowFileInExplorer(PhotoListGroupListItem? item)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var file = item!.SelectedItem?.PhotoFile
                   ?? item.Items.FirstOrDefault(x => x.IsPrimaryPhoto)?.PhotoFile
                   ?? item.Items.FirstOrDefault()?.PhotoFile;

        if (file == null)
        {
            await StatusContext.ToastWarning("No file found to show in Explorer.");
            return;
        }

        await ProcessHelpers.OpenExplorerWindowForFile(file.FullName);
    }

    [BlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task SplitSelectedFiles(PhotoListGroupListItem item)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var selectedFileItems = item.SelectedItems.ToList();

        if (selectedFileItems.Count == 0)
        {
            await StatusContext.ToastWarning("Select at least one file to split into a new group.");
            return;
        }

        var newGroup = await PhotoListGroupListItem.CreateInstance(StatusContext,
            selectedFileItems.Select(x => x.PhotoFile).ToList(), BestGuessPrimaryIsRaw);

        await ThreadSwitcher.ResumeForegroundAsync();

        Items.Add(newGroup);

        foreach (var x in selectedFileItems) await item.RemoveFile(x);
    }

    [BlockingCommand]
    public async Task WriteMetadataAllItems(CancellationToken cancellationToken)
    {
        var toWrite = CurrentFilteredListItems.ToList();

        foreach (var loopSelected in toWrite) await loopSelected.WriteMetadata();
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task WriteMetadataSelectedItems(CancellationToken cancellationToken)
    {
        var frozenSelected = SelectedItems;

        foreach (var loopSelected in frozenSelected) await loopSelected.WriteMetadata();
    }
}