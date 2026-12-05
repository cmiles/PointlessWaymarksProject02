using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using MathNet.Numerics;
using Metalama.Patterns.Observability;
using Microsoft.Win32;
using PointlessWaymarks.CommonTools;
using PointlessWaymarks.LlamaAspects;
using PointlessWaymarks.SpatialTools;
using PointlessWaymarks.WpfCommon;
using PointlessWaymarks.WpfCommon.AppMessages;
using PointlessWaymarks.WpfCommon.ChangesAndValidation;
using PointlessWaymarks.WpfCommon.ConversionDataEntry;
using PointlessWaymarks.WpfCommon.FileBasedGeoTagger;
using PointlessWaymarks.WpfCommon.FileMetadataDisplay;
using PointlessWaymarks.WpfCommon.LocationPicker;
using PointlessWaymarks.WpfCommon.StarRating;
using PointlessWaymarks.WpfCommon.Status;
using PointlessWaymarks.WpfCommon.StringDataEntry;
using PointlessWaymarks.WpfCommon.Utility;

namespace PointlessWaymarks.PhotoMetadataBasicsGui.Controls;

[Observable]
[GenerateStatusCommands]
public partial class PhotoListGroupListItem : IHasChanges, ICheckForChangesAndValidation,
    IHasValidationIssues
{
    private static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".orf", ".nef", ".cr2", ".cr3", ".arw", ".dng", ".raf", ".rw2", ".pef",
        ".srw", ".x3f", ".3fr", ".nrw", ".raw", ".rwl", ".mrw", ".iiq", ".erf"
    };

    private static readonly HashSet<string> ImageExtensions = new(RawExtensions, StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".tif", ".tiff", ".png", ".heic", ".heif", ".webp", ".bmp", ".gif", ".avif", ".jxl"
    };

    private const string GreycardSidecarExtension = ".gcd";

    private static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xmp", ".dop", ".pp3"
    };

    private static readonly Regex GreycardTokenRegex = new(@"\.?greycard\.?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private sealed class RenameFileAction
    {
        public PhotoListFileItem? Item { get; init; }
        public required string OriginalPath { get; init; }
        public required string TargetPath { get; init; }
        public string TemporaryPath { get; set; } = string.Empty;
        public bool IsStaged { get; set; }
        public bool IsFinalized { get; set; }
    }

    public bool BestGuessPrimaryIsRaw { get; set; }

    public Guid ContentId { get; set; } = Guid.NewGuid();
    public required ConversionDataEntryContext<double?> ElevationEntry { get; set; }
    public required ObservableCollection<PhotoListFileItem> Items { get; set; }
    public required ConversionDataEntryContext<double?> LatitudeEntry { get; set; }
    public required StringDataEntryContext LicenseEntry { get; set; }
    public required ConversionDataEntryContext<double?> LongitudeEntry { get; set; }
    public required StringDataEntryContext PhotoCreatedByEntry { get; set; }
    public required StarRatingContext RatingEntry { get; set; }
    public PhotoListFileItem? SelectedItem { get; set; }
    public List<PhotoListFileItem> SelectedItems { get; set; } = [];
    public required StatusControlContext StatusContext { get; set; }
    public required StringDataEntryContext SummaryEntryContext { get; set; }
    public required TagsEditorContext TagEntryContext { get; set; }
    public required StringDataEntryContext TitleEntryContext { get; set; }

    public void CheckForChangesAndValidationIssues()
    {
        HasChanges = PropertyScanners.ChildPropertiesHaveChanges(this);
        HasValidationIssues = PropertyScanners.ChildPropertiesHaveValidationIssues(this);
    }

    public bool HasChanges { get; set; }

    public bool HasValidationIssues { get; set; }

    [NonBlockingCommand]
    public async Task AddCopyWriteSymbolToLicense()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();
        var current = LicenseEntry.UserValue.TrimNullToEmpty();
        if (current.Contains("©"))
        {
            await StatusContext.ToastWarning("License already contains a copyright symbol.");
            return;
        }

        LicenseEntry.UserValue = $"© {current}".Trim();
    }

    public async Task AddFiles(List<FileInfo> inputFiles)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var existingPaths = Items
            .Select(x => x.PhotoFile.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var newFiles = inputFiles
            .Where(f => !existingPaths.Contains(f.FullName))
            .ToList();

        if (newFiles.Count == 0) return;

        var itemTasks = newFiles.Select(PhotoListFileItem.CreateInstance);
        var items = await Task.WhenAll(itemTasks).ConfigureAwait(false);

        await ThreadSwitcher.ResumeForegroundAsync();

        foreach (var item in items) Items.Add(item);
    }

    [BlockingCommand]
    public async Task ChooseAndAddFiles()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var filePicker = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Image Files|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp;*.gif|All Files|*.*"
        };
        if (filePicker.ShowDialog() == true)
        {
            var selectedFiles = filePicker.FileNames.Select(f => new FileInfo(f)).ToList();
            await AddFiles(selectedFiles);
        }
    }

    [BlockingCommand]
    public async Task ChooseLocationOnMap()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var initialLat = LatitudeEntry.UserValue ?? 32.1092;
        var initialLong = LongitudeEntry.UserValue ?? -110.5315;
        var initialElev = ElevationEntry.UserValue;

        var locationWindow = await LocationPickerWindow.CreateInstance(
            initialLat, initialLong, initialElev,
            $"Choose Location - {TitleEntryContext.UserValue.TrimNullToEmpty()}");

        await ThreadSwitcher.ResumeForegroundAsync();

        locationWindow.Owner = Application.Current.MainWindow;
        var result = locationWindow.ShowDialog();

        if (result != true) return;

        await ThreadSwitcher.ResumeBackgroundAsync();

        var picker = locationWindow.LocationPicker!;
        LatitudeEntry.UserText = picker.LatitudeEntry!.UserValue.ToString("F6");
        LongitudeEntry.UserText = picker.LongitudeEntry!.UserValue.ToString("F6");
        if (picker.ElevationEntry?.UserValue is not null)
            ElevationEntry.UserText = picker.ElevationEntry.UserValue.Value.ToString("N0");
    }

    public static async Task<PhotoListGroupListItem> CreateInstance(
        StatusControlContext? statusContext, List<FileInfo> inputFiles, bool bestGuessPrimaryIsRaw)
    {
        var factoryStatusContext = statusContext ?? await StatusControlContext.CreateInstance(statusContext);

        var itemTasks = inputFiles.Where(x => x.Exists).Select(PhotoListFileItem.CreateInstance);
        var items = await Task.WhenAll(itemTasks);

        var composite = GetCompositeMetadata(items.ToList());

        var titleEntryContext = StringDataEntryContext.CreateInstance();
        titleEntryContext.Title = "Title";
        titleEntryContext.HelpText =
            "Photograph Title";

        var summaryEntryContext = StringDataEntryContext.CreateInstance();
        summaryEntryContext.Title = "Summary";
        summaryEntryContext.HelpText =
            "A summary for the photograph - will sometimes be used as a caption.";

        var tagEntryContext = TagsEditorContext.CreateInstance();
        tagEntryContext.TagsReference = SlugTagTools.TagListParseToSpacedString(composite.Tags);

        var photoCreatedByEntry = StringDataEntryContext.CreateInstance();
        photoCreatedByEntry.Title = "Photo Created By";
        photoCreatedByEntry.HelpText = "Who created the photo";

        var licenseEntry = StringDataEntryContext.CreateInstance();
        licenseEntry.Title = "License";
        licenseEntry.HelpText = "The Photo's License";

        var latitudeEntry =
            await ConversionDataEntryContext<double?>.CreateInstance(
                ConversionDataEntryHelpers.DoubleNullableConversion);
        latitudeEntry.ValidationFunctions = [SpatialValueValidations.LatitudeValidationWithNullOk];
        latitudeEntry.ComparisonFunction = (o, u) => o.IsApproximatelyEqualTo(u?.Round(6), .0000001);
        latitudeEntry.Title = "Latitude";
        latitudeEntry.HelpText = "In DDD.DDDDDD°";

        var longitudeEntry =
            await ConversionDataEntryContext<double?>.CreateInstance(
                ConversionDataEntryHelpers.DoubleNullableConversion);
        longitudeEntry.ValidationFunctions = [SpatialValueValidations.LongitudeValidationWithNullOk];
        longitudeEntry.ComparisonFunction = (o, u) => o.IsApproximatelyEqualTo(u?.Round(6), .0000001);
        longitudeEntry.Title = "Longitude";
        longitudeEntry.HelpText = "In DDD.DDDDDD°";

        var elevationEntry =
            await ConversionDataEntryContext<double?>.CreateInstance(
                ConversionDataEntryHelpers.DoubleNullableConversion);
        elevationEntry.ValidationFunctions = [SpatialValueValidations.ElevationValidation];
        elevationEntry.ComparisonFunction = (o, u) => o.IsApproximatelyEqualTo(u?.Round(0), .1);
        elevationEntry.Title = "Elevation (feet)";
        elevationEntry.HelpText = "Elevation in Feet";

        var ratingEntry = StarRatingContext.CreateInstance();
        ratingEntry.Title = "Rating";
        ratingEntry.HelpText = "Photo rating (0–5 stars)";

        var factoryReturn = new PhotoListGroupListItem
        {
            Items = new ObservableCollection<PhotoListFileItem>(items),
            StatusContext = factoryStatusContext,
            TitleEntryContext = titleEntryContext,
            SummaryEntryContext = summaryEntryContext,
            TagEntryContext = tagEntryContext,
            PhotoCreatedByEntry = photoCreatedByEntry,
            LicenseEntry = licenseEntry,
            LatitudeEntry = latitudeEntry,
            LongitudeEntry = longitudeEntry,
            ElevationEntry = elevationEntry,
            RatingEntry = ratingEntry,
            BestGuessPrimaryIsRaw = bestGuessPrimaryIsRaw
        };

        factoryReturn.BuildCommands();

        factoryReturn.DesignateBestGuessPrimary();

        factoryReturn.OverwriteAllEntriesWithCurrentMetadata();

        factoryReturn.RatingEntry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StarRatingContext.UserValue))
                factoryReturn.StatusContext.RunFireAndForgetNonBlockingTask(factoryReturn.WriteRatingToFiles);
            if (e.PropertyName == nameof(BestGuessPrimaryIsRaw))
                factoryReturn.DesignateBestGuessPrimary();
        };

        factoryReturn.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BestGuessPrimaryIsRaw))
                factoryReturn.DesignateBestGuessPrimary();
        };

        PropertyScanners.SubscribeToChildHasChangesAndHasValidationIssues(factoryReturn,
            factoryReturn.CheckForChangesAndValidationIssues);

        foreach (var fileItem in factoryReturn.Items)
            fileItem.PropertyChanged += factoryReturn.OnFileItemPropertyChanged;

        factoryReturn.Items.CollectionChanged += (s, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                foreach (var item in factoryReturn.Items)
                {
                    item.PropertyChanged -= factoryReturn.OnFileItemPropertyChanged;
                    item.PropertyChanged += factoryReturn.OnFileItemPropertyChanged;
                }
            }
            else
            {
                if (e.OldItems != null)
                    foreach (PhotoListFileItem oldItem in e.OldItems)
                        oldItem.PropertyChanged -= factoryReturn.OnFileItemPropertyChanged;

                if (e.NewItems != null)
                    foreach (PhotoListFileItem newItem in e.NewItems)
                        newItem.PropertyChanged += factoryReturn.OnFileItemPropertyChanged;
            }
        };

        WeakReferenceMessenger.Default.Register<FileMetadataLocationUpdateMessage>(factoryReturn,
            (r, m) => ((PhotoListGroupListItem)r).StatusContext.RunFireAndForgetNonBlockingTask(() =>
                ((PhotoListGroupListItem)r).OnFileMetadataLocationUpdate(m)));

        return factoryReturn;
    }

    private void DesignateBestGuessPrimary()
    {
        if (BestGuessPrimaryIsRaw)
            DesignateRawBestGuessPrimary();
        else
            DesignateJpgBestGuessPrimary();
    }

    private void DesignateJpgBestGuessPrimary()
    {
        // Pick a primary photo:
        //  1. Prefer .jpg/.jpeg files
        //  2. Prefer .dng files
        //  3. Prefer raw file types over processed image formats
        //  4. Prefer DxO_DeepPRIME processed files
        //  5. Prefer the "base" filename (shortest name without extension) — e.g.
        //     "2026 Jan Photo.orf" over "2026 Jan Photo 01.orf"
        //  6. Fall back to the most recent write time
        var primaryCandidate = Items
            .OrderByDescending(i => i.PhotoFile.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                    i.PhotoFile.Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(i => i.PhotoFile.Extension.Equals(".dng", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(i => RawExtensions.Contains(i.PhotoFile.Extension))
            .ThenByDescending(i => i.PhotoFile.Name.Contains("DxO_DeepPRIME", StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => Path.GetFileNameWithoutExtension(i.PhotoFile.Name).Length)
            .ThenByDescending(i => i.PhotoFile.LastWriteTimeUtc)
            .FirstOrDefault();

        if (primaryCandidate != null)
            foreach (var loopListItem in Items)
                loopListItem.IsPrimaryPhoto = primaryCandidate == loopListItem;
    }

    private void DesignateRawBestGuessPrimary()
    {
        // Pick a primary photo:
        //  1. Prefer .dng files
        //  2. Prefer raw file types over processed image formats
        //  3. Prefer DxO_DeepPRIME processed files
        //  4. Prefer the "base" filename (shortest name without extension) — e.g.
        //     "2026 Jan Photo.orf" over "2026 Jan Photo 01.orf"
        //  5. Fall back to the most recent write time
        var primaryCandidate = Items
            .OrderByDescending(i => i.PhotoFile.Extension.Equals(".dng", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(i => RawExtensions.Contains(i.PhotoFile.Extension))
            .ThenByDescending(i => i.PhotoFile.Name.Contains("DxO_DeepPRIME", StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => Path.GetFileNameWithoutExtension(i.PhotoFile.Name).Length)
            .ThenByDescending(i => i.PhotoFile.LastWriteTimeUtc)
            .FirstOrDefault();

        if (primaryCandidate != null)
            foreach (var loopListItem in Items)
                loopListItem.IsPrimaryPhoto = primaryCandidate == loopListItem;
    }

    [BlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task FileItemPreview(PhotoListFileItem? item)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        await PhotoListFileItem.ShowPreviewInOperatingSystem(item!.PhotoFile, StatusContext.ProgressTracker());
    }

    [NonBlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task FileMetadataReport(PhotoListFileItem? fileItem)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();
        var window = await FileMetadataDisplayWindow.CreateInstance(fileItem!.PhotoFile.FullName, null);
        await window.PositionWindowAndShowOnUiThread();
    }

    public async Task GeoTagAllFiles(CancellationToken cancellationToken)
    {
        await GeoTagFiles(Items.ToList(), cancellationToken);
    }

    public async Task GeoTagFiles(List<PhotoListFileItem> toProcess, CancellationToken cancellationToken)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        List<string>? gpxFiles = null;
        var settings = PhotoMetadataBasicsGuiSettingTools.ReadSettings();
        if (!string.IsNullOrWhiteSpace(settings.DefaultGpxDirectory) && Directory.Exists(settings.DefaultGpxDirectory))
            gpxFiles = Directory.GetFiles(settings.DefaultGpxDirectory, "*.gpx").ToList();

        var window =
            await FileBasedGeoTaggerWindow.CreateInstance(toProcess.Select(x => x.PhotoFile.FullName).ToList(),
                initialGpsFiles: gpxFiles);

        window.CloseAfterWrite = true;

        await window.PositionWindowAndShowDialogOnUiThread();
    }

    [BlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task GeoTagSelectedFiles(CancellationToken cancellationToken)
    {
        await GeoTagFiles(SelectedItems, cancellationToken);
    }

    private static PhotoGroupMetadata GetCompositeMetadata(List<PhotoListFileItem> items)
    {
        // Local helpers: pick the most frequent non-blank/null value; ties are broken by
        // first-encountered order because GroupBy preserves insertion order in .NET.
        static string? MostFrequentString(IEnumerable<PhotoListFileItem> source,
            Func<PhotoListFileItem, string?> select)
        {
            return source.Select(select)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .GroupBy(v => v!, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault()?.Key;
        }

        static T? MostFrequentValue<T>(IEnumerable<PhotoListFileItem> source,
            Func<PhotoListFileItem, T?> select) where T : struct
        {
            return source.Select(select)
                .Where(v => v.HasValue)
                .GroupBy(v => v)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault()?.Key;
        }

        // At this point Items are empty; composite metadata will be populated once files are added.
        // Rating: mode of non-zero ratings; fall back to 0 if every file is unrated
        var ratedValues = items.Select(x => x.Metadata.Rating).Where(r => r > 0).ToList();
        var compositeRating = ratedValues.Count > 0
            ? ratedValues.GroupBy(r => r).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key
            : 0;

        var composite = new PhotoGroupMetadata
        {
            Tags = SlugTagTools.TagListCleanupToSpacedString(string.Join(",",
                items.Select(x => x.Metadata.Tags))),
            License = MostFrequentString(items, x => x.Metadata.License),
            PhotoCreatedBy = MostFrequentString(items, x => x.Metadata.PhotoCreatedBy),
            Rating = compositeRating,
            Summary = MostFrequentString(items, x => x.Metadata.Summary),
            Title = MostFrequentString(items, x => x.Metadata.Title),
            Elevation = MostFrequentValue(items, x => x.Metadata.Elevation),
            Latitude = MostFrequentValue(items, x => x.Metadata.Latitude),
            Longitude = MostFrequentValue(items, x => x.Metadata.Longitude)
        };
        return composite;
    }


    public async Task<bool> HasValidLatLong()
    {
        if (LongitudeEntry.UserValue is null || LatitudeEntry.UserValue is null) return false;

        if (!(await SpatialValueValidations.LatitudeValidation(LatitudeEntry.UserValue.Value)).Valid) return false;
        if (!(await SpatialValueValidations.LongitudeValidation(LongitudeEntry.UserValue.Value)).Valid) return false;

        return true;
    }

    [NonBlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task MakePrimaryPhoto(PhotoListFileItem? item)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        foreach (var loopItems in Items) loopItems.IsPrimaryPhoto = loopItems == item;
    }

    private void OnFileItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoListFileItem.IsPrimaryPhoto) &&
            sender is PhotoListFileItem { IsPrimaryPhoto: true }) PrimaryPhotoChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task OnFileMetadataLocationUpdate(FileMetadataLocationUpdateMessage message)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var changedFiles = message.Value.writtenFiles
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var affectedItems = Items
            .Where(x => changedFiles.Contains(x.PhotoFile.FullName))
            .ToList();

        if (affectedItems.Count == 0) return;

        foreach (var item in affectedItems)
            await item.RefreshMetadata();

        UpdateLocation();
    }

    public void OverwriteAllEntriesWithCurrentMetadata()
    {
        var composite = GetCompositeMetadata(Items.ToList());
        TitleEntryContext.ReferenceValue = composite.Title.TrimNullToEmpty();
        TitleEntryContext.UserValue = composite.Title.TrimNullToEmpty();
        SummaryEntryContext.ReferenceValue = composite.Summary.TrimNullToEmpty();
        SummaryEntryContext.UserValue = composite.Summary.TrimNullToEmpty();
        TagEntryContext.TagsReference = SlugTagTools.TagListParseToSpacedString(composite.Tags);
        TagEntryContext.Tags = composite.Tags ?? string.Empty;
        PhotoCreatedByEntry.ReferenceValue = composite.PhotoCreatedBy.TrimNullToEmpty();
        PhotoCreatedByEntry.UserValue = composite.PhotoCreatedBy.TrimNullToEmpty();
        LicenseEntry.ReferenceValue = composite.License.TrimNullToEmpty();
        LicenseEntry.UserValue = composite.License.TrimNullToEmpty();
        LatitudeEntry.ReferenceValue = composite.Latitude;
        LatitudeEntry.UserText = composite.Latitude?.ToString("F6") ?? string.Empty;
        LongitudeEntry.ReferenceValue = composite.Longitude;
        LongitudeEntry.UserText = composite.Longitude?.ToString("F6") ?? string.Empty;
        ElevationEntry.ReferenceValue = composite.Elevation;
        ElevationEntry.UserText = composite.Elevation?.ToString("N0") ?? string.Empty;
        RatingEntry.ReferenceValue = composite.Rating;
        RatingEntry.UserValue = composite.Rating;

        SetDefaultCreatedByAndLicenseIfPossible();
    }

    public void OverwriteUnChangedEntriesWithCurrentMetadata()
    {
        var composite = GetCompositeMetadata(Items.ToList());
        ResetStringEntry(TitleEntryContext, composite.Title);
        ResetStringEntry(SummaryEntryContext, composite.Summary);
        ResetStringEntry(PhotoCreatedByEntry, composite.PhotoCreatedBy);
        ResetStringEntry(LicenseEntry, composite.License);
        var ratingHadChanges = RatingEntry.HasChanges;
        RatingEntry.ReferenceValue = composite.Rating;
        if (!ratingHadChanges) RatingEntry.UserValue = composite.Rating;
        ResetTagsEntry(TagEntryContext, composite.Tags);

        ResetConversionEntry(LatitudeEntry, composite.Latitude, "F6");
        ResetConversionEntry(LongitudeEntry, composite.Longitude, "F6");
        ResetConversionEntry(ElevationEntry, composite.Elevation, "N0");

        SetDefaultCreatedByAndLicenseIfPossible();

        void ResetStringEntry(StringDataEntryContext entry, string? value)
        {
            var newValue = value.TrimNullToEmpty();
            var hadChanges = entry.HasChanges;
            entry.ReferenceValue = newValue;
            if (!hadChanges) entry.UserValue = newValue;
        }

        void ResetTagsEntry(TagsEditorContext entry, string? tags)
        {
            var tagString = tags ?? string.Empty;
            var tagList = SlugTagTools.TagListParseToSpacedString(tagString);
            var hadChanges = entry.HasChanges;
            entry.TagsReference = tagList;
            if (!hadChanges) entry.Tags = tagString;
        }

        void ResetConversionEntry(ConversionDataEntryContext<double?> entry, double? value, string format)
        {
            var hadChanges = entry.HasChanges;
            entry.ReferenceValue = value;
            if (!hadChanges)
                entry.UserText = value?.ToString(format, CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    public event EventHandler? PrimaryPhotoChanged;

    [NonBlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task RemoveFile(PhotoListFileItem? file)
    {
        if (file == null) return;
        await ThreadSwitcher.ResumeForegroundAsync();
        Items.Remove(file);

        if (Items.Count > 0 && !Items.Any(x => x.IsPrimaryPhoto)) DesignateBestGuessPrimary();
    }

    [NonBlockingCommand]
    [StopAndWarnIfNoSelectedListItems]
    public async Task RemoveSelectedFiles()
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        var frozenSelected = SelectedItems.ToList();
        if (frozenSelected.Count == 0) return;

        if (frozenSelected.Count == Items.Count)
            Items.Clear();
        else
            foreach (var item in frozenSelected)
                Items.Remove(item);

        if (Items.Count > 0 && !Items.Any(x => x.IsPrimaryPhoto)) DesignateBestGuessPrimary();
    }

    /// <summary>
    ///     Greycard stores edits in a sidecar named with the full file name of the edited file plus '.gcd'
    ///     (e.g. _B271189.dng -> _B271189.dng.gcd). Returns the path of the file the sidecar belongs to,
    ///     or the path unchanged if it is not a Greycard sidecar.
    /// </summary>
    internal static string GetGreycardSidecarParentPath(string path)
    {
        while (path.EndsWith(GreycardSidecarExtension, StringComparison.OrdinalIgnoreCase) &&
               path.Length > GreycardSidecarExtension.Length)
            path = path[..^GreycardSidecarExtension.Length];

        return path;
    }

    /// <summary>
    ///     Finds existing Greycard '.gcd' sidecar files on disk for the source files that are not
    ///     already part of the source list so they can be renamed along with the file they belong to.
    /// </summary>
    internal static List<string> FindUnlistedGreycardSidecars(List<string> sourcePaths)
    {
        var sourcePathSet = sourcePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return sourcePaths
            .Where(x => !x.EndsWith(GreycardSidecarExtension, StringComparison.OrdinalIgnoreCase))
            .Select(x => x + GreycardSidecarExtension)
            .Where(x => !sourcePathSet.Contains(x) && File.Exists(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static (string GroupKey, string DxoSuffix, bool IsGreycard, string ExtensionChain)
        GetRenameFileNameParts(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);

        // A Greycard sidecar is named for the full file name of the file it belongs to - it takes
        // all of its naming parts from that file and only adds '.gcd' at the end.
        if (extension.Equals(GreycardSidecarExtension, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(stem))
        {
            var parentParts = GetRenameFileNameParts(stem);
            return (parentParts.GroupKey, parentParts.DxoSuffix, parentParts.IsGreycard,
                parentParts.ExtensionChain + extension);
        }

        var extensionChain = extension;

        if (SidecarExtensions.Contains(extension))
        {
            var innerExtension = Path.GetExtension(stem);
            if (ImageExtensions.Contains(innerExtension))
            {
                extensionChain = innerExtension + extension;
                stem = Path.GetFileNameWithoutExtension(stem);
            }
        }

        var isGreycard = GreycardTokenRegex.IsMatch(stem);
        stem = GreycardTokenRegex.Replace(stem, string.Empty);

        var dxoIndex = stem.LastIndexOf("-DxO_", StringComparison.OrdinalIgnoreCase);
        var dxoSuffix = dxoIndex > 0 ? stem[dxoIndex..] : string.Empty;
        var groupKey = dxoIndex > 0 ? stem[..dxoIndex] : stem;

        return (groupKey, dxoSuffix, isGreycard, extensionChain);
    }

    private static bool IsImageExtensionChain(string extensionChain)
    {
        return ImageExtensions.Any(extension =>
            extensionChain.Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            extensionChain.StartsWith($"{extension}.", StringComparison.OrdinalIgnoreCase));
    }

    internal static (Dictionary<string, string> TargetNamesBySourcePath, List<string> Collisions)
        BuildRenameTargetFileNames(List<string> sourcePaths, string primaryPath, string baseName)
    {
        var parsedFiles = sourcePaths
            .Select(path => (SourcePath: path, Parts: GetRenameFileNameParts(Path.GetFileName(path))))
            .ToList();

        var primaryParts = parsedFiles
            .First(x => x.SourcePath.Equals(primaryPath, StringComparison.OrdinalIgnoreCase))
            .Parts;

        var primaryGroupKey = primaryParts.GroupKey;
        var newBaseNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [primaryGroupKey] = baseName
        };

        var groupedFiles = parsedFiles
            .GroupBy(x => x.Parts.GroupKey, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var suffix = 1;
        foreach (var group in groupedFiles.Where(x =>
                     !x.Key.Equals(primaryGroupKey, StringComparison.OrdinalIgnoreCase)))
            newBaseNames[group.Key] = $"{baseName}-{suffix++:00}";

        // Distinguishing suffix decisions are made per parent file so Greycard sidecars follow it.
        var preserveDxoSuffixParentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var preserveGreycardParentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keepGreycardInTitle = baseName.Contains("greycard", StringComparison.OrdinalIgnoreCase);

        string TargetName((string SourcePath, (string GroupKey, string DxoSuffix, bool IsGreycard,
            string ExtensionChain) Parts) file)
        {
            var targetBaseName = newBaseNames[file.Parts.GroupKey];
            var parentPath = GetGreycardSidecarParentPath(file.SourcePath);
            if (preserveDxoSuffixParentPaths.Contains(parentPath))
                targetBaseName += file.Parts.DxoSuffix;
            if (file.Parts.IsGreycard &&
                (keepGreycardInTitle || !IsImageExtensionChain(file.Parts.ExtensionChain) ||
                 preserveGreycardParentPaths.Contains(parentPath)))
                targetBaseName += ".greycard";
            return targetBaseName + file.Parts.ExtensionChain;
        }

        var initiallyDuplicateTargets = parsedFiles
            .GroupBy(TargetName, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .SelectMany(x => x)
            .ToList();

        foreach (var file in initiallyDuplicateTargets)
        {
            var parentPath = GetGreycardSidecarParentPath(file.SourcePath);
            if (!string.IsNullOrEmpty(file.Parts.DxoSuffix))
                preserveDxoSuffixParentPaths.Add(parentPath);
            if (file.Parts.IsGreycard)
                preserveGreycardParentPaths.Add(parentPath);
        }

        var targetNamesBySourcePath = parsedFiles.ToDictionary(x => x.SourcePath, TargetName,
            StringComparer.OrdinalIgnoreCase);
        var collisions = targetNamesBySourcePath.Values
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToList();

        return (targetNamesBySourcePath, collisions);
    }

    [BlockingCommand]
    public async Task RenameFiles()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var primaryPhoto = Items.FirstOrDefault(i => i.IsPrimaryPhoto);

        if (primaryPhoto is null)
        {
            await StatusContext.ToastError("Please designate a primary file before renaming.");
            return;
        }

        var title = TitleEntryContext.UserValue.TrimNullToEmpty();

        if (string.IsNullOrWhiteSpace(title))
        {
            await StatusContext.ToastError("Title is required to rename files.");
            return;
        }

        var baseDirectory = primaryPhoto.PhotoFile.DirectoryName;
        var baseName = SlugTagTools.CreateSlug(false, title, 240);
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            await StatusContext.ToastError("Unable to determine base directory.");
            return;
        }

        var baseDirectoryInfo = new DirectoryInfo(baseDirectory);

        StatusContext.Progress($"Renaming files in {baseDirectoryInfo.FullName}...");

        var itemPaths = Items.Select(i => i.PhotoFile.FullName).ToList();

        // Greycard sidecars that exist on disk but are not in the group still need to be renamed
        // so they stay associated with the file they belong to.
        var unlistedGreycardSidecars = FindUnlistedGreycardSidecars(itemPaths);

        var renamePlan = BuildRenameTargetFileNames([..itemPaths, ..unlistedGreycardSidecars],
            primaryPhoto.PhotoFile.FullName, baseName);

        if (renamePlan.Collisions.Count > 0)
        {
            await StatusContext.ToastError("Rename would produce duplicate target file names. Aborting.");
            return;
        }

        var sourcePaths = itemPaths.Concat(unlistedGreycardSidecars)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var renameActions = Items
            .Select(i => new RenameFileAction
            {
                Item = i,
                OriginalPath = i.PhotoFile.FullName,
                TargetPath = Path.Combine(baseDirectoryInfo.FullName,
                    renamePlan.TargetNamesBySourcePath[i.PhotoFile.FullName])
            })
            .Concat(unlistedGreycardSidecars.Select(x => new RenameFileAction
            {
                OriginalPath = x,
                TargetPath = Path.Combine(baseDirectoryInfo.FullName, renamePlan.TargetNamesBySourcePath[x])
            }))
            .ToList();

        static void UpdateItemFile(RenameFileAction action, string path)
        {
            if (action.Item is not null) action.Item.PhotoFile = new FileInfo(path);
        }

        var targetPaths = renameActions.Select(x => x.TargetPath).ToList();
        var targetPathSet = targetPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var conflicting = baseDirectoryInfo
            .EnumerateFiles()
            .Where(f => targetPathSet.Contains(f.FullName) && !sourcePaths.Contains(f.FullName))
            .ToList();

        if (conflicting.Any())
        {
            await StatusContext.ToastError("Rename would overwrite existing files. Aborting.");
            return;
        }

        var moves = renameActions
            .Where(x => !x.OriginalPath.Equals(x.TargetPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        string GetUniqueTemporaryPath()
        {
            string temporaryPath;
            do
            {
                temporaryPath = Path.Combine(baseDirectoryInfo.FullName, $".{Guid.NewGuid():N}.rename-tmp");
            } while (File.Exists(temporaryPath) || targetPathSet.Contains(temporaryPath) ||
                     sourcePaths.Contains(temporaryPath));

            return temporaryPath;
        }

        StatusContext.Progress("No conflicts detected; staging file renames...");

        try
        {
            foreach (var move in moves)
            {
                move.TemporaryPath = GetUniqueTemporaryPath();
                File.Move(move.OriginalPath, move.TemporaryPath);
                move.IsStaged = true;
            }

            StatusContext.Progress("Moving staged files to their new names...");

            foreach (var move in renameActions.Where(x => x.IsStaged).ToList())
            {
                File.Move(move.TemporaryPath, move.TargetPath);
                move.IsStaged = false;
                move.IsFinalized = true;
                UpdateItemFile(move, move.TargetPath);
            }
        }
        catch (Exception e)
        {
            var rollbackErrors = new List<string>();

            foreach (var move in renameActions.Where(x => x.IsFinalized).Reverse().ToList())
            {
                try
                {
                    File.Move(move.TargetPath, move.TemporaryPath);
                    move.IsStaged = true;
                    move.IsFinalized = false;
                    UpdateItemFile(move, move.TemporaryPath);
                }
                catch (Exception rollbackException)
                {
                    rollbackErrors.Add(rollbackException.Message);
                }
            }

            foreach (var move in renameActions.Where(x => x.IsStaged).Reverse().ToList())
            {
                try
                {
                    File.Move(move.TemporaryPath, move.OriginalPath);
                    move.IsStaged = false;
                    UpdateItemFile(move, move.OriginalPath);
                }
                catch (Exception rollbackException)
                {
                    rollbackErrors.Add(rollbackException.Message);
                    if (File.Exists(move.TemporaryPath))
                        UpdateItemFile(move, move.TemporaryPath);
                }
            }

            var rollbackMessage = rollbackErrors.Count == 0
                ? string.Empty
                : $" Rollback also encountered an error: {string.Join("; ", rollbackErrors)}";
            await StatusContext.ToastError($"Rename failed: {e.Message}.{rollbackMessage}");
            return;
        }

        StatusContext.Progress("Rename complete.");
    }


    [NonBlockingCommand]
    public async Task RescanMetadataAndOverwrite()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        OverwriteAllEntriesWithCurrentMetadata();

        await StatusContext.ToastSuccess($"Updated Metadata for {TitleEntryContext.UserValue}");
    }

    [NonBlockingCommand]
    public async Task RescanMetadataAndUpdate()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        OverwriteUnChangedEntriesWithCurrentMetadata();

        await StatusContext.ToastSuccess($"Updated Metadata for {TitleEntryContext.UserValue}");
    }

    public PhotoListFileItem? SelectedListItem()
    {
        return SelectedItem;
    }

    public List<PhotoListFileItem> SelectedListItems()
    {
        return SelectedItems;
    }

    public void SetDefaultCreatedByAndLicenseIfPossible()
    {
        var currentSettings = PhotoMetadataBasicsGuiSettingTools.ReadSettings();

        if (string.IsNullOrWhiteSpace(LicenseEntry.UserValue) &&
            !string.IsNullOrWhiteSpace(currentSettings.DefaultCreatedBy))
        {
            var year = Items.FirstOrDefault(x => x.IsPrimaryPhoto)?.Metadata.PhotoCreatedOn?.Year.ToString() ??
                       DateTime.Now.Year.ToString();
            LicenseEntry.UserValue = $"© {year} {currentSettings.DefaultCreatedBy}";
        }

        if (string.IsNullOrWhiteSpace(PhotoCreatedByEntry.UserValue) &&
            !string.IsNullOrWhiteSpace(currentSettings.DefaultCreatedBy))
            PhotoCreatedByEntry.UserValue = $"{currentSettings.DefaultCreatedBy}";
    }

    [NonBlockingCommand]
    [StopAndWarnIfFirstParameterIsNull]
    public async Task ShowFileLocationInOperatingSystem(PhotoListFileItem? item)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();
        await ProcessHelpers.OpenExplorerWindowForFile(item!.PhotoFile.FullName);
    }

    public void UpdateLocation()
    {
        var composite = GetCompositeMetadata(Items.ToList());

        LatitudeEntry.ReferenceValue = composite.Latitude;
        LatitudeEntry.UserText = composite.Latitude?.ToString("F6") ?? string.Empty;
        LongitudeEntry.ReferenceValue = composite.Longitude;
        LongitudeEntry.UserText = composite.Longitude?.ToString("F6") ?? string.Empty;
        ElevationEntry.ReferenceValue = composite.Elevation;
        ElevationEntry.UserText = composite.Elevation?.ToString("N0") ?? string.Empty;
        RatingEntry.ReferenceValue = composite.Rating;
        RatingEntry.UserValue = composite.Rating;
    }

    [BlockingCommand]
    public async Task WriteMetadata()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (HasValidationIssues)
        {
            await StatusContext.ToastError("Please fix validation issues before writing metadata.");
            return;
        }

        if (!HasChanges)
        {
            var result = await StatusContext.ShowMessageWithYesNoButton("No Changes?",
                "The program is not detecting any changes to write - write anyway?");

            if (!result.Equals("yes", StringComparison.CurrentCultureIgnoreCase))
                return;
        }

        var exifToolCheckResult =
            await FileLocationTools.FindDownloadUpdateExifTool(null, StatusContext.ProgressTracker());

        if (!exifToolCheckResult.Success || exifToolCheckResult.ExifToolExe is null)
        {
            await StatusContext.ShowMessageWithOkButton("ExifTool Issue", exifToolCheckResult.Message);
            return;
        }

        var supportedExt = FileMetadataTools.ExifToolWriteSupportedExtensions;
        var filesToProcess = Items
            .Select(i => i.PhotoFile)
            .Where(f => supportedExt.Contains(f.Extension.ToUpperInvariant()))
            .ToList();

        if (filesToProcess.Count == 0)
        {
            await StatusContext.ToastError("No files with ExifTool-supported extensions to write.");
            return;
        }

        var request = new ExifToolWriteRequest
        {
            Title = TitleEntryContext.UserValue.TrimNullToEmpty(),
            Description = SummaryEntryContext.UserValue.TrimNullToEmpty(),
            Creator = PhotoCreatedByEntry.UserValue.TrimNullToEmpty(),
            Copyright = LicenseEntry.UserValue.TrimNullToEmpty(),
            Keywords = SlugTagTools.TagListParseToSpacedString(TagEntryContext.Tags),
            Latitude = LatitudeEntry.UserValue?.Round(6),
            Longitude = LongitudeEntry.UserValue?.Round(6),
            AltitudeInMeters = ElevationEntry.UserValue?.FeetToMeters().Round(2)
        };

        var writeResult = await ExifToolWriter.WriteMetadataAsync(
            exifToolCheckResult.ExifToolExe, request, filesToProcess, StatusContext.ProgressTracker());

        if (!writeResult.Success)
        {
            var message = string.Join("\n", writeResult.Errors);
            await StatusContext.ShowMessageWithOkButton("Metadata Write Errors", message);
        }
        else
        {
            await StatusContext.ToastSuccess("Metadata written successfully.");
        }

        foreach (var loopItems in Items) await loopItems.RefreshMetadata();

        OverwriteAllEntriesWithCurrentMetadata();
    }

    public async Task WriteRatingToFiles()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var exifToolCheckResult =
            await FileLocationTools.FindDownloadUpdateExifTool(null, StatusContext.ProgressTracker());

        if (!exifToolCheckResult.Success || exifToolCheckResult.ExifToolExe is null) return;

        var supportedExt = FileMetadataTools.ExifToolWriteSupportedExtensions;
        var filesToProcess = Items
            .Select(i => i.PhotoFile)
            .Where(f => supportedExt.Contains(f.Extension.ToUpperInvariant()))
            .ToList();

        if (filesToProcess.Count == 0) return;

        var request = new ExifToolWriteRequest { Rating = RatingEntry.UserValue };

        await ExifToolWriter.WriteMetadataAsync(
            exifToolCheckResult.ExifToolExe, request, filesToProcess, StatusContext.ProgressTracker());

        foreach (var item in Items) await item.RefreshMetadata();
    }
}