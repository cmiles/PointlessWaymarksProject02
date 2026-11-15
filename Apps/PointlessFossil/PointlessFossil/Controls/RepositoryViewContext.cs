using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using PointlessFossil.Common;
using PointlessFossil.FossilJson;
using PointlessFossil.Services;

namespace PointlessFossil.Controls;

public class RepositoryViewContext : ObservableObject, IDisposable
{
    private const string GenerateStatementsRequestTag = "GenerateStatementsRequest";
    private const string GeneratePreviewRequestTag = "GeneratePreviewRequest";
    private const string RefreshRequestTag = "RefreshDataRequest";
    private readonly TaggedDebouncedDelayedTaskQueue _debouncedTaskQueue = new() { DebounceMilliseconds = 400 };

    public readonly List<string> PreviewImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg"];
    public readonly List<string> PreviewOpenExtensions = [".pdf", ".xls", ".xlsx", ".gpx"];
    public readonly List<string> PreviewSkipExtensions = [".exe", ".com", ".fossil", ".git", ".zip", ".tar", ".gz", ".7z"];

    private Process? _fossilJsonProcess;
    private FileSystemWatcher? _watcher;
    private static readonly HttpClient HttpClient = new();

    private string _addScript = string.Empty;
    private string _commitMessage = string.Empty;
    private string _commitScript = string.Empty;
    private BranchListPayload? _currentBranchListPayload;
    private StatusPayload? _currentStatusPayload;
    private string _imagePreviewDataUri = string.Empty;
    private int _jsonFossilPort;
    private string _leftDiffString = string.Empty;
    private bool _previewImageIsVisible;
    private bool _previewOpenIsVisible;
    private bool _previewTextDiffIsVisible = true;
    private string _removeScript = string.Empty;
    private string _renameScript = string.Empty;
    private string _revertScript = string.Empty;
    private string _rightDiffString = string.Empty;
    private RepositoryViewFile? _selectedFile;
    private DataRequestHistoryItem? _selectedOutputHistory;
    private bool _showAllFiles;
    private string _statusSummaryString = string.Empty;
    private string _targetDirectory = string.Empty;
    private string _timelineAddress = string.Empty;
    private string _userJsonInput = string.Empty;
    private string _viewName = "New View";

    public RepositoryViewContext()
    {
        Files = [];
        OutputHistory = [];
        SelectedFiles = [];

        OutputHistoryQueue = new WorkQueue<DataRequestHistoryItem>
        {
            Processor = OutputHistoryQueueProcessor
        };

        StatusContext = new StatusControlContext();
        FauxConsole = new FauxFossilConsoleContext { TargetDirectory = string.Empty };
        FauxConsole.CommandFinished += FauxConsole_CommandFinished;

        SelectedFiles.CollectionChanged += (_, _) =>
        {
            GenerateStatementsRequest("Selected Files Collection Changed");
            PreviewRequest("Selected Files Collection Changed");
        };

        // Commands
        ChooseNewDirectoryCommand = new RelayCommand(async () => await ChooseNewDirectory());
        ManualRefreshCommand = new RelayCommand(async () => await ManualRefresh());
        LaunchFossilUiCommand = new RelayCommand(async () => await LaunchFossilUi());
        RunCommitScriptCommand = new RelayCommand(async () => await RunCommitScript());
        CommitScriptToClipboardCommand = new RelayCommand(async () => await CommitScriptToClipboard());
        RunGeneratedScriptCommand = new RelayCommand<string>(async script => await RunGeneratedScript(script ?? string.Empty));
        StringToClipboardCommand = new RelayCommand<string>(async str => await StringToClipboard(str ?? string.Empty));
        RunJsonUserInputCommand = new RelayCommand(async () => await RunJsonUserInput());
        OpenFileTimelineInBrowserCommand = new RelayCommand(async () => await OpenFileTimelineInBrowser());
        OpenSelectedFileWithOsCommand = new RelayCommand(async () => await OpenSelectedFileWithOs());
        ExploreToDirectoryCommand = new RelayCommand(async () => await ExploreToDirectory());
        ExploreToSelectedFileCommand = new RelayCommand(async () => await ExploreToSelectedFile());
        SelectedFilenameWithExtensionToClipboardCommand = new RelayCommand(async () => await SelectedFilenameWithExtensionToClipboard());
        SelectedFilenameWithoutExtensionToClipboardCommand = new RelayCommand(async () => await SelectedFilenameWithoutExtensionToClipboard());
        SelectedPathAndFilenameToClipboardCommand = new RelayCommand(async () => await SelectedPathAndFilenameToClipboard());
        SelectedPathAndFilenamesToClipboardCommand = new RelayCommand(async () => await SelectedPathAndFilenamesToClipboard());
        FauxConsoleFossilCommandCommand = new RelayCommand<string>(async args => await FauxConsoleFossilCommand(args ?? string.Empty));

        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public static async Task<RepositoryViewContext> CreateInstance(StatusControlContext? statusContext)
    {
        await ThreadSwitcher.ResumeForegroundAsync();
        var context = new RepositoryViewContext();
        if (statusContext != null) context.StatusContext = statusContext;
        return context;
    }

    public string AddScript
    {
        get => _addScript;
        set => SetProperty(ref _addScript, value);
    }

    public string CommitMessage
    {
        get => _commitMessage;
        set
        {
            if (SetProperty(ref _commitMessage, value))
            {
                GenerateStatementsRequest("Commit Message Changed");
            }
        }
    }

    public string CommitScript
    {
        get => _commitScript;
        set => SetProperty(ref _commitScript, value);
    }

    public BranchListPayload? CurrentBranchListPayload
    {
        get => _currentBranchListPayload;
        set => SetProperty(ref _currentBranchListPayload, value);
    }

    public StatusPayload? CurrentStatusPayload
    {
        get => _currentStatusPayload;
        set => SetProperty(ref _currentStatusPayload, value);
    }

    public FauxFossilConsoleContext FauxConsole { get; set; }
    public ObservableCollection<RepositoryViewFile> Files { get; set; }

    public string ImagePreviewDataUri
    {
        get => _imagePreviewDataUri;
        set => SetProperty(ref _imagePreviewDataUri, value);
    }

    public int JsonFossilPort
    {
        get => _jsonFossilPort;
        set => SetProperty(ref _jsonFossilPort, value);
    }

    public string LeftDiffString
    {
        get => _leftDiffString;
        set => SetProperty(ref _leftDiffString, value);
    }

    public ObservableCollection<DataRequestHistoryItem> OutputHistory { get; set; }
    public WorkQueue<DataRequestHistoryItem> OutputHistoryQueue { get; set; }

    public bool PreviewImageIsVisible
    {
        get => _previewImageIsVisible;
        set => SetProperty(ref _previewImageIsVisible, value);
    }

    public bool PreviewOpenIsVisible
    {
        get => _previewOpenIsVisible;
        set => SetProperty(ref _previewOpenIsVisible, value);
    }

    public bool PreviewTextDiffIsVisible
    {
        get => _previewTextDiffIsVisible;
        set => SetProperty(ref _previewTextDiffIsVisible, value);
    }

    public string RemoveScript
    {
        get => _removeScript;
        set => SetProperty(ref _removeScript, value);
    }

    public string RenameScript
    {
        get => _renameScript;
        set => SetProperty(ref _renameScript, value);
    }

    public string RevertScript
    {
        get => _revertScript;
        set => SetProperty(ref _revertScript, value);
    }

    public string RightDiffString
    {
        get => _rightDiffString;
        set => SetProperty(ref _rightDiffString, value);
    }

    public RepositoryViewFile? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (SetProperty(ref _selectedFile, value))
            {
                if (value != null && !SelectedFiles.Contains(value))
                {
                    SelectedFiles.Clear();
                    SelectedFiles.Add(value);
                }
                PreviewRequest("Selected File Changed");
                GenerateStatementsRequest("Selected File Changed");
            }
        }
    }

    public ObservableCollection<RepositoryViewFile> SelectedFiles { get; set; }

    public DataRequestHistoryItem? SelectedOutputHistory
    {
        get => _selectedOutputHistory;
        set => SetProperty(ref _selectedOutputHistory, value);
    }

    public bool ShowAllFiles
    {
        get => _showAllFiles;
        set
        {
            if (SetProperty(ref _showAllFiles, value))
            {
                RefreshRequest($"Show All Files to {value}");
            }
        }
    }

    public StatusControlContext StatusContext { get; set; }

    public string StatusSummaryString
    {
        get => _statusSummaryString;
        set => SetProperty(ref _statusSummaryString, value);
    }

    public string TargetDirectory
    {
        get => _targetDirectory;
        set
        {
            if (SetProperty(ref _targetDirectory, value))
            {
                FauxConsole.TargetDirectory = value;
                _ = StatusContext.RunBlockingTask(TryUpdateTargetDirectory);
            }
        }
    }

    public string TimelineAddress
    {
        get => _timelineAddress;
        set => SetProperty(ref _timelineAddress, value);
    }

    public string UserJsonInput
    {
        get => _userJsonInput;
        set => SetProperty(ref _userJsonInput, value);
    }

    public string ViewName
    {
        get => _viewName;
        set => SetProperty(ref _viewName, value);
    }

    // Commands
    public RelayCommand ChooseNewDirectoryCommand { get; }
    public RelayCommand ManualRefreshCommand { get; }
    public RelayCommand LaunchFossilUiCommand { get; }
    public RelayCommand RunCommitScriptCommand { get; }
    public RelayCommand CommitScriptToClipboardCommand { get; }
    public RelayCommand<string> RunGeneratedScriptCommand { get; }
    public RelayCommand<string> StringToClipboardCommand { get; }
    public RelayCommand RunJsonUserInputCommand { get; }
    public RelayCommand OpenFileTimelineInBrowserCommand { get; }
    public RelayCommand OpenSelectedFileWithOsCommand { get; }
    public RelayCommand ExploreToDirectoryCommand { get; }
    public RelayCommand ExploreToSelectedFileCommand { get; }
    public RelayCommand SelectedFilenameWithExtensionToClipboardCommand { get; }
    public RelayCommand SelectedFilenameWithoutExtensionToClipboardCommand { get; }
    public RelayCommand SelectedPathAndFilenameToClipboardCommand { get; }
    public RelayCommand SelectedPathAndFilenamesToClipboardCommand { get; }
    public RelayCommand<string> FauxConsoleFossilCommandCommand { get; }

    public async Task ChooseNewDirectory()
    {
        var picked = await FolderPickerService.PickFolderAsync(TargetDirectory);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            if (!Directory.Exists(picked))
            {
                await StatusContext.ToastError($"Path {picked} doesn't exist?");
                return;
            }

            TargetDirectory = picked;
            ViewName = Path.GetFileName(picked);
            await StatusContext.ToastSuccess($"Folder path updated to: {TargetDirectory}");
        }
    }

    public Task ClearDiff()
    {
        LeftDiffString = string.Empty;
        RightDiffString = string.Empty;
        return Task.CompletedTask;
    }

    public Task ClearImagePreview()
    {
        ImagePreviewDataUri = string.Empty;
        return Task.CompletedTask;
    }

    public async Task CommitScriptToClipboard()
    {
        await ClipboardHelper.TextToClipboardIfPossible(CommitScript, StatusContext);
        CommitMessage = string.Empty;
    }

    public async Task ExploreToDirectory()
    {
        if (SelectedFile is null)
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        if (CurrentStatusPayload is null)
        {
            await StatusContext.ToastError("No repository data?");
            return;
        }

        var directory = Path.GetDirectoryName(SelectedFile.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot));
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            await StatusContext.ToastError("Directory doesn't exist?");
            return;
        }

        await ProcessHelpers.OpenExplorerWindowForDirectory(directory);
    }

    public async Task ExploreToSelectedFile()
    {
        if (SelectedFile is null)
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        if (CurrentStatusPayload is null)
        {
            await StatusContext.ToastError("No repository data?");
            return;
        }

        var file = SelectedFile.FullPathAndName(CurrentStatusPayload.LocalRoot);
        if (!File.Exists(file))
        {
            var possibleDirectory = Path.GetDirectoryName(file);
            if (Directory.Exists(possibleDirectory))
            {
                await ProcessHelpers.OpenExplorerWindowForDirectory(possibleDirectory);
                return;
            }

            await StatusContext.ToastError("File doesn't exist?");
            return;
        }

        await ProcessHelpers.OpenExplorerWindowForFile(file);
    }

    private void FauxConsole_CommandFinished(object? sender, FauxConsoleCommandFinishedEventArgs e)
    {
        StatusContext.RunBlockingAction(() =>
        {
            var truncated = e.Arguments.Length > 50 ? e.Arguments.Substring(0, 50) + "..." : e.Arguments;
            RefreshRequest($"Faux Console {e.Command} {truncated}");
        });
    }

    public async Task FauxConsoleFossilCommand(string arguments)
    {
        await FauxConsole.RunCommand(FossilExecutable.ResolveFossilExecutable(), [arguments], TargetDirectory);
    }

    private static int FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private async Task GenerateStatements(string requestSource)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (CurrentStatusPayload is null)
        {
            AddScript = string.Empty;
            RemoveScript = string.Empty;
            RevertScript = string.Empty;
            CommitScript = string.Empty;
            RenameScript = string.Empty;
            StatusSummaryString = string.Empty;
            return;
        }

        var frozenSelected = SelectedFiles.ToList();

        if (frozenSelected.Count == 2)
        {
            var missing = frozenSelected.Where(x => x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase)).ToList();
            if (missing.Count == 1)
            {
                var missingIndex = frozenSelected.IndexOf(missing[0]);
                var otherIndex = missingIndex == 0 ? 1 : 0;

                if (frozenSelected[otherIndex].Status.Contains("new", StringComparer.OrdinalIgnoreCase) ||
                    frozenSelected[otherIndex].Status.Contains("added", StringComparer.OrdinalIgnoreCase) ||
                    frozenSelected[otherIndex].Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase))
                {
                    var filesHaveSameName = frozenSelected[missingIndex].FileName.Equals(frozenSelected[otherIndex].FileName, StringComparison.OrdinalIgnoreCase);
                    RenameScript = $"fossil {(filesHaveSameName ? "mv" : "rename")} {frozenSelected[missingIndex].EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot)} {frozenSelected[otherIndex].EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot)}";
                }
            }
        }
        else if (frozenSelected.Any(x => x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase)) &&
                 frozenSelected.Any(x => x.Status.Contains("new", StringComparer.OrdinalIgnoreCase) ||
                                         x.Status.Contains("added", StringComparer.OrdinalIgnoreCase) ||
                                         x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase)))
        {
            var missing = frozenSelected.Where(x => x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase)).ToList();
            var notMissing = frozenSelected.Where(x => !x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase)).ToList();
            var fossilMoveScripts = new List<string>();

            foreach (var repositoryViewFile in missing)
            {
                var possibleMatch = notMissing.Where(x => string.Equals(x.FileName, repositoryViewFile.FileName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (possibleMatch.Count == 1)
                {
                    fossilMoveScripts.Add($"fossil mv {repositoryViewFile.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot)} {possibleMatch.First().EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot)}");
                }
            }

            RenameScript = string.Join("\n\n", fossilMoveScripts);
        }

        var toAdd = frozenSelected.Any(x => !x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase))
            ? []
            : frozenSelected.Where(x => x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase))
                .Select(x => x.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot))
                .ToList();

        var toRemove = frozenSelected.Any(x => x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase))
            ? []
            : frozenSelected.Where(x => !x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase))
                .Select(x => x.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot))
                .ToList();

        var toCommit = frozenSelected.Any(x =>
            x.Status.Contains("no changes", StringComparer.OrdinalIgnoreCase) ||
            (x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase) && x.Status.Count == 1))
            ? []
            : frozenSelected.Where(x => (!x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase) &&
                                         !x.Status.Contains("no changes", StringComparer.OrdinalIgnoreCase)) ||
                                        !x.Status.Contains("missing", StringComparer.OrdinalIgnoreCase))
                .Select(x => x.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot))
                .ToList();

        var toRevert = frozenSelected.Any(x =>
            x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase) ||
            x.Status.Contains("new", StringComparer.OrdinalIgnoreCase) ||
            x.Status.Contains("no changes", StringComparer.OrdinalIgnoreCase))
            ? []
            : frozenSelected.Where(x =>
                    !x.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase) &&
                    !x.Status.Contains("new", StringComparer.OrdinalIgnoreCase) &&
                    !x.Status.Contains("no changes", StringComparer.OrdinalIgnoreCase))
                .Select(x => x.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot))
                .ToList();

        AddScript = toAdd.Any() ? $"fossil add {string.Join(" ", toAdd)}" : string.Empty;
        RemoveScript = toRemove.Any() ? $"fossil rm {string.Join(" ", toRemove)}" : string.Empty;
        CommitScript = toCommit.Any()
            ? $"fossil commit {(string.IsNullOrWhiteSpace(CommitMessage) ? string.Empty : $"-m \"{CommitMessage.Trim()}\"")} {string.Join(" ", toCommit)}"
            : string.Empty;
        RevertScript = toRevert.Any() ? $"fossil revert {string.Join(" ", toRevert)}" : string.Empty;
    }

    public void GenerateStatementsRequest(string source)
    {
        var request = new TaggedDebouncedDelayedRequest
        {
            Tag = GenerateStatementsRequestTag,
            TaskFunc = GenerateStatements,
            Source = source
        };
        _debouncedTaskQueue.Enqueue(request);
    }

    public async Task<List<string>> GetFossilExtrasOutput()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = FossilExecutable.ResolveFossilExecutable(),
            Arguments = "extras",
            WorkingDirectory = TargetDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0) throw new Exception($"Error executing fossil extras: {error}");

        return output.Split(["\r\n", "\r", "\n"], StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private async Task<FileInfoResponse?> GetFossilJsonFileInfo(string source, RepositoryViewFile selectedFile)
    {
        var fileInfoRequestString = $"finfo --name {selectedFile.RepositoryName(true)}";
        var fileInfoResult = await FossilJsonHelpers.RunJsonCommandlineRequest(fileInfoRequestString, TargetDirectory);

        await ThreadSwitcher.ResumeForegroundAsync();
        OutputHistoryAddToQueue(fileInfoRequestString, PrettyPrintJson(fileInfoResult), source);

        await ThreadSwitcher.ResumeBackgroundAsync();

        var fileInfo = JsonSerializer.Deserialize<FileInfoResponse>(fileInfoResult, FossilJsonHelpers.JsonOptions);
        if (fileInfo?.Payload is null)
        {
            await StatusContext.ToastError($"Failed to get file info for {selectedFile.RepositoryName(true)}?");
            return null;
        }

        return fileInfo;
    }

    private bool IsIgnoredFileWatcherDirectory(string path)
    {
        return path.Contains("_FOSSIL_", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(".git", StringComparison.OrdinalIgnoreCase);
    }

    public async Task LaunchFossilUi()
    {
        var address = $"http://localhost:{JsonFossilPort}/";
        await ProcessHelpers.OpenUrlInBrowser(address);
    }

    public async Task LoadDiff(string source, RepositoryViewFile selectedFile)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (CurrentStatusPayload is null)
        {
            LeftDiffString = string.Empty;
            RightDiffString = string.Empty;
            return;
        }

        if (selectedFile.Status.Contains("not tracked", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("new", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("renamed", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("added", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("no changes", StringComparer.OrdinalIgnoreCase))
        {
            var singleFile = new FileInfo(Path.Combine(CurrentStatusPayload.LocalRoot, selectedFile.RepositoryName()));
            if (!singleFile.Exists)
            {
                await StatusContext.ToastError($"File {singleFile.FullName} doesn't exist?");
                LeftDiffString = string.Empty;
                RightDiffString = string.Empty;
                return;
            }

            var singleFileContents = await File.ReadAllTextAsync(singleFile.FullName);
            LeftDiffString = string.Empty;
            RightDiffString = singleFileContents;
            return;
        }

        var fileInfo = await GetFossilJsonFileInfo(source, selectedFile);
        if (fileInfo?.Payload is null)
        {
            LeftDiffString = string.Empty;
            RightDiffString = string.Empty;
            return;
        }

        if (fileInfo.Payload.Checkins.Length < 1)
        {
            await StatusContext.ToastError($"No checkins for {selectedFile.RepositoryName(true)}?");
        }

        var currentCheckin = fileInfo.Payload.Checkins[0];
        var artifactRequestString = $"artifact {currentCheckin.Uuid} --format raw";
        var artifactResult = await FossilJsonHelpers.RunJsonCommandlineRequest(artifactRequestString, TargetDirectory);

        await ThreadSwitcher.ResumeForegroundAsync();
        OutputHistoryAddToQueue(artifactRequestString, PrettyPrintJson(artifactResult), source);

        await ThreadSwitcher.ResumeBackgroundAsync();

        var artifactInfo = JsonSerializer.Deserialize<ArtifactResponse>(artifactResult, FossilJsonHelpers.JsonOptions);
        if (artifactInfo?.Payload is null)
        {
            await StatusContext.ToastError($"Failed to deserialize artifact for {selectedFile.RepositoryName(true)}?");
            LeftDiffString = string.Empty;
            RightDiffString = string.Empty;
            return;
        }

        var repoFileStringContents = artifactInfo.Payload.Content;

        if (selectedFile.Status.Contains("missing", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("deleted", StringComparer.OrdinalIgnoreCase))
        {
            LeftDiffString = repoFileStringContents;
            RightDiffString = string.Empty;
            return;
        }

        var localFile = new FileInfo(Path.Combine(CurrentStatusPayload.LocalRoot, selectedFile.RepositoryName()));
        if (!localFile.Exists)
        {
            await StatusContext.ToastError($"File {localFile.FullName} doesn't exist?");
            LeftDiffString = string.Empty;
            RightDiffString = string.Empty;
            return;
        }

        var currentFileContents = await File.ReadAllTextAsync(localFile.FullName);
        LeftDiffString = repoFileStringContents;
        RightDiffString = currentFileContents;
    }

    public async Task LoadImagePreview(string source, RepositoryViewFile selectedFile)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (CurrentStatusPayload is null) return;

        var fullPath = selectedFile.FullPathAndName(CurrentStatusPayload.LocalRoot);
        if (!File.Exists(fullPath)) return;

        try
        {
            var bytes = await File.ReadAllBytesAsync(fullPath);
            var base64 = Convert.ToBase64String(bytes);
            var ext = Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant();
            if (ext == "svg") ext = "svg+xml";
            ImagePreviewDataUri = $"data:image/{ext};base64,{base64}";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[LoadImagePreview] error: {ex.Message}");
        }
    }

    public async Task ManualRefresh()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();
        await Refresh("Manual Refresh");
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        try
        {
            if (_fossilJsonProcess is { HasExited: false }) _fossilJsonProcess.Kill();
        }
        catch { }
        finally
        {
            _fossilJsonProcess?.Dispose();
        }
    }

    public async Task OpenFileTimelineInBrowser()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (SelectedFile is null || string.IsNullOrWhiteSpace(SelectedFile.FileName))
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        var fileInfo = await GetFossilJsonFileInfo("Open File in Timeline", SelectedFile);
        if (fileInfo?.Payload is null || fileInfo.Payload.Checkins.Length < 1)
        {
            await StatusContext.ToastError($"No checkins found for {SelectedFile.FileName}");
            return;
        }

        var address = $"http://localhost:{JsonFossilPort}/timeline?uf={fileInfo.Payload.Checkins[0].Uuid}";
        await ProcessHelpers.OpenUrlInBrowser(address);
    }

    public async Task OpenSelectedFileWithOs()
    {
        if (CurrentStatusPayload is null || SelectedFile is null)
        {
            await StatusContext.ToastError("Please select a file to open.");
            return;
        }

        var path = SelectedFile.FullPathAndName(CurrentStatusPayload.LocalRoot);
        await ProcessHelpers.OpenFileWithOs(path);
    }

    private void OutputHistoryAddToQueue(string title, string data, string source)
    {
        var toAdd = new DataRequestHistoryItem
        {
            Title = title,
            Data = data,
            Source = source,
            TrySelectAfterAdd = true
        };
        OutputHistoryQueue.Enqueue(toAdd);
    }

    private async Task OutputHistoryQueueProcessor(DataRequestHistoryItem toAdd)
    {
        await ThreadSwitcher.ResumeForegroundAsync();

        OutputHistory.Insert(0, toAdd);
        if (OutputHistory.Count > 50)
        {
            for (var i = OutputHistory.Count - 1; i >= 50; i--)
                OutputHistory.RemoveAt(i);
        }

        SelectedOutputHistory = toAdd;
    }

    public static string PrettyPrintJson(string unPrettyJson)
    {
        try
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            var jsonElement = JsonSerializer.Deserialize<JsonElement>(unPrettyJson);
            return JsonSerializer.Serialize(jsonElement, options);
        }
        catch
        {
            return unPrettyJson;
        }
    }

    public void PreviewRequest(string source)
    {
        var request = new TaggedDebouncedDelayedRequest
        {
            Tag = GeneratePreviewRequestTag,
            TaskFunc = RefreshPreview,
            Source = source
        };
        _debouncedTaskQueue.Enqueue(request);
    }

    public async Task Refresh(string source)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (string.IsNullOrWhiteSpace(TargetDirectory) || !Directory.Exists(TargetDirectory))
            return;

        var statusRequestString = "status";
        var statusResult = await FossilJsonHelpers.RunJsonCommandlineRequest(statusRequestString, TargetDirectory);
        var status = JsonSerializer.Deserialize<StatusResponse>(statusResult, FossilJsonHelpers.JsonOptions);

        OutputHistoryAddToQueue(statusRequestString, PrettyPrintJson(statusResult), source);

        if (statusResult.Contains("not authorized", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                await HttpClient.GetAsync($"http://localhost:{JsonFossilPort}/");
                statusResult = await HttpClient.GetStringAsync($"http://localhost:{JsonFossilPort}/json/status");
                status = JsonSerializer.Deserialize<StatusResponse>(statusResult, FossilJsonHelpers.JsonOptions);
                OutputHistoryAddToQueue(statusRequestString, PrettyPrintJson(statusResult), source);
            }
            catch { }
        }

        var extras = new List<string>();
        try
        {
            extras = await GetFossilExtrasOutput();
            OutputHistoryAddToQueue("fossil extras", string.Join("\n", extras), source);
        }
        catch (Exception ex)
        {
            OutputHistoryAddToQueue("fossil extras error", ex.Message, source);
        }

        if (status is null && CurrentStatusPayload is null)
        {
            await StatusContext.ShowMessageWithOkButton("Repository Issue",
                $"Failed to get a Status for the repository - is the directory {TargetDirectory} a valid Fossil checkout?");
            await Files.ClearOnUiThread();
            return;
        }

        var branchListRequestString = "branch list";
        var branchListResult = await FossilJsonHelpers.RunJsonCommandlineRequest(branchListRequestString, TargetDirectory);
        OutputHistoryAddToQueue(branchListRequestString, PrettyPrintJson(branchListResult), source);

        var branchList = JsonSerializer.Deserialize<BranchListResponse>(branchListResult, FossilJsonHelpers.JsonOptions);
        CurrentBranchListPayload = branchList?.Payload;

        List<RepositoryViewFile> repositoryFiles = [];

        if (status?.Payload?.Checkout is not null)
        {
            CurrentStatusPayload = status.Payload;

            try
            {
                var dirEntries = await DirectoryResponse.GetAllEntries(TargetDirectory, CurrentStatusPayload.Checkout.Uuid);
                repositoryFiles = dirEntries.Where(x => !x.IsDir)
                    .Select(x => new RepositoryViewFile(x.FullName, ["no changes"]))
                    .ToList();
            }
            catch { }

            var statusFiles = status.Payload.Files.Select(x => new RepositoryViewFile(x.Name, x.Status)).ToList();
            foreach (var loopStatus in statusFiles)
            {
                var repositoryFile = repositoryFiles.SingleOrDefault(x => x.RepositoryName() == loopStatus.RepositoryName());
                if (repositoryFile is null) repositoryFiles.Add(loopStatus);
                else repositoryFile.Status = loopStatus.Status;
            }
        }

        repositoryFiles.AddRange(extras.Select(x => new RepositoryViewFile(x, ["not tracked"])));

        if (!ShowAllFiles)
            repositoryFiles = repositoryFiles.Where(x => !x.Status.Contains("no changes")).ToList();

        repositoryFiles = repositoryFiles.OrderBy(x => x.RepositoryDirectory).ThenBy(x => x.FileName).ToList();

        await ThreadSwitcher.ResumeForegroundAsync();

        // Sync items
        for (var i = Files.Count - 1; i >= 0; i--)
        {
            var file = Files[i];
            if (repositoryFiles.All(rf => rf.RepositoryName() != file.RepositoryName()))
                Files.RemoveAt(i);
        }

        foreach (var repoFile in repositoryFiles)
        {
            var existingFile = Files.FirstOrDefault(f => f.RepositoryName() == repoFile.RepositoryName());
            if (existingFile == null)
            {
                Files.Add(repoFile);
                continue;
            }

            existingFile.Status = repoFile.Status;
        }

        await ThreadSwitcher.ResumeBackgroundAsync();

        var allStatus = repositoryFiles.SelectMany(x => x.Status).Distinct().OrderBy(x => x).ToList();
        if (repositoryFiles.Any())
        {
            var statusStringPieces = allStatus.Select(loopStatus => $"{loopStatus}: {repositoryFiles.Count(x => x.Status.Contains(loopStatus))}").ToList();
            StatusSummaryString = string.Join("    ", statusStringPieces);
        }
        else
        {
            StatusSummaryString = string.Empty;
        }

        GenerateStatementsRequest($"{nameof(Refresh)} Method");
        PreviewRequest($"{nameof(Refresh)} Method");
    }

    public async Task RefreshPreview(string source)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        var selectedFile = SelectedFile;
        if (selectedFile is null || SelectedFiles.Count > 1 || CurrentStatusPayload is null)
        {
            await ClearDiff();
            await ClearImagePreview();
            PreviewTextDiffIsVisible = true;
            PreviewImageIsVisible = false;
            PreviewOpenIsVisible = false;
            return;
        }

        var ext = Path.GetExtension(selectedFile.FileName);

        if (PreviewSkipExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            await ClearDiff();
            await ClearImagePreview();
            PreviewTextDiffIsVisible = false;
            PreviewImageIsVisible = false;
            PreviewOpenIsVisible = false;
            return;
        }

        if (PreviewImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            await ClearDiff();
            PreviewTextDiffIsVisible = false;
            PreviewImageIsVisible = true;
            PreviewOpenIsVisible = false;
            await LoadImagePreview(source, selectedFile);
            return;
        }

        if (PreviewOpenExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            await ClearDiff();
            await ClearImagePreview();
            PreviewTextDiffIsVisible = false;
            PreviewImageIsVisible = false;
            PreviewOpenIsVisible = true;
            return;
        }

        var localPath = selectedFile.FullPathAndName(CurrentStatusPayload.LocalRoot);
        if (File.Exists(localPath))
        {
            var fileInfo = new FileInfo(localPath);
            const long maxPreviewSize = 150 * 1024; // 150 KB
            if (fileInfo.Length > maxPreviewSize)
            {
                await ClearDiff();
                await ClearImagePreview();
                PreviewTextDiffIsVisible = false;
                PreviewImageIsVisible = false;
                PreviewOpenIsVisible = false;
                return;
            }

            PreviewTextDiffIsVisible = true;
            PreviewImageIsVisible = false;
            PreviewOpenIsVisible = false;
            await LoadDiff(source, selectedFile);
            return;
        }

        if (selectedFile.Status.Contains("missing", StringComparer.OrdinalIgnoreCase) ||
            selectedFile.Status.Contains("deleted", StringComparer.OrdinalIgnoreCase))
        {
            var fileInfo = await GetFossilJsonFileInfo(source, selectedFile);
            if (fileInfo?.Payload is not null && fileInfo.Payload.Checkins.Length > 0)
            {
                PreviewTextDiffIsVisible = true;
                PreviewImageIsVisible = false;
                PreviewOpenIsVisible = false;
                await LoadDiff(source, selectedFile);
                return;
            }
        }

        await ClearDiff();
        await ClearImagePreview();
        PreviewTextDiffIsVisible = false;
        PreviewImageIsVisible = false;
        PreviewOpenIsVisible = false;
    }

    public void RefreshRequest(string source)
    {
        var request = new TaggedDebouncedDelayedRequest
        {
            Tag = RefreshRequestTag,
            TaskFunc = Refresh,
            Source = source
        };
        _debouncedTaskQueue.Enqueue(request);
    }

    public async Task RunCommitScript()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (string.IsNullOrWhiteSpace(CommitScript))
        {
            await StatusContext.ToastError("Nothing to run?");
            return;
        }

        var scriptToRun = CommitScript.Length > 7 ? CommitScript[7..] : CommitScript;
        await FauxConsole.RunCommand(FossilExecutable.ResolveFossilExecutable(), [scriptToRun], TargetDirectory);
        CommitMessage = string.Empty;
    }

    public async Task RunGeneratedScript(string script)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (string.IsNullOrWhiteSpace(script))
        {
            await StatusContext.ToastError("Nothing to run?");
            return;
        }

        var scriptSegments = script
            .Split(["\r\n\r\n", "\n\n", "\r\r"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.Length > 7 ? item[7..] : string.Empty)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();

        await FauxConsole.RunCommand(FossilExecutable.ResolveFossilExecutable(), scriptSegments, TargetDirectory);
    }

    public async Task RunJsonUserInput()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (UserJsonInput.StartsWith("/")) UserJsonInput = UserJsonInput[1..];
        if (string.IsNullOrWhiteSpace(UserJsonInput))
        {
            await StatusContext.ToastError("Nothing to send to the Json Api?");
            return;
        }

        var requestString = $"http://localhost:{JsonFossilPort}/json/{UserJsonInput}";
        var resultString = string.Empty;

        try
        {
            resultString = await HttpClient.GetStringAsync(requestString);
            try
            {
                var jsonElement = JsonSerializer.Deserialize<JsonElement>(resultString);
                resultString = JsonSerializer.Serialize(jsonElement, new JsonSerializerOptions { WriteIndented = true });
            }
            catch (Exception ex)
            {
                resultString = ex.Message + Environment.NewLine + resultString;
            }
        }
        catch (Exception ex)
        {
            resultString = ex.ToString();
        }

        await ThreadSwitcher.ResumeForegroundAsync();
        OutputHistoryAddToQueue(requestString, resultString, $"User Query - {UserJsonInput}");
    }

    public async Task SelectedFilenameWithExtensionToClipboard()
    {
        if (SelectedFile is null || string.IsNullOrWhiteSpace(SelectedFile.FileName))
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        await ClipboardHelper.TextToClipboardIfPossible(SelectedFile.FileName, StatusContext);
    }

    public async Task SelectedFilenameWithoutExtensionToClipboard()
    {
        if (SelectedFile is null || string.IsNullOrWhiteSpace(SelectedFile.FileName))
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        await ClipboardHelper.TextToClipboardIfPossible(Path.GetFileNameWithoutExtension(SelectedFile.FileName), StatusContext);
    }

    public async Task SelectedPathAndFilenamesToClipboard()
    {
        if (!SelectedFiles.Any() || CurrentStatusPayload is null)
        {
            await StatusContext.ToastError("No files selected?");
            return;
        }

        var fullReferences = string.Join(" ", SelectedFiles.Select(x => x.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot)));
        await ClipboardHelper.TextToClipboardIfPossible(fullReferences, StatusContext);
    }

    public async Task SelectedPathAndFilenameToClipboard()
    {
        if (SelectedFile is null || string.IsNullOrWhiteSpace(SelectedFile.FileName) || CurrentStatusPayload is null)
        {
            await StatusContext.ToastError("No file selected?");
            return;
        }

        var fullReference = SelectedFile.EscapedRepositoryFullName(CurrentStatusPayload.LocalRoot);
        await ClipboardHelper.TextToClipboardIfPossible(fullReference, StatusContext);
    }

    public async Task StartServerAndWatcher()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (string.IsNullOrWhiteSpace(TargetDirectory))
        {
            await StatusContext.ToastError("Folder Path not set?");
            ViewName = string.IsNullOrWhiteSpace(ViewName) ? "???" : ViewName.Trim();
            return;
        }

        if (!Directory.Exists(TargetDirectory))
        {
            await StatusContext.ToastError($"Folder Path {TargetDirectory} doesn't exist?");
            ViewName = string.IsNullOrWhiteSpace(ViewName) ? "???" : ViewName.Trim();
            return;
        }

        var directoryInfo = new DirectoryInfo(TargetDirectory);
        ViewName = string.IsNullOrWhiteSpace(ViewName) ? directoryInfo.Name : ViewName.Trim();

        var localFossil = FossilExecutable.ResolveFossilExecutable();
        JsonFossilPort = FreeTcpPort();

        var fossilJsonProcessStart = new ProcessStartInfo
        {
            FileName = localFossil,
            Arguments = $"ui --port {JsonFossilPort} --nobrowser",
            WorkingDirectory = TargetDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        _fossilJsonProcess = new Process { StartInfo = fossilJsonProcessStart };
        _fossilJsonProcess.Start();

        await StatusContext.ToastSuccess($"Fossil Server for JSON Started on Port {JsonFossilPort}");

        try
        {
            await HttpClient.GetAsync($"http://localhost:{JsonFossilPort}/");
        }
        catch { }

        TimelineAddress = $"http://localhost:{JsonFossilPort}/timeline";

        try
        {
            _watcher?.Dispose();
            var watcher = new FileSystemWatcher(TargetDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
            };

            watcher.Created += (_, e) =>
            {
                if (IsIgnoredFileWatcherDirectory(e.FullPath)) return;
                RefreshRequest($"File Watcher - Added {e.FullPath}");
            };
            watcher.Deleted += (_, e) =>
            {
                if (IsIgnoredFileWatcherDirectory(e.FullPath)) return;
                RefreshRequest($"File Watcher - Removed {e.FullPath}");
            };
            watcher.Renamed += (_, e) =>
            {
                if (IsIgnoredFileWatcherDirectory(e.FullPath)) return;
                RefreshRequest($"File Watcher - Renamed {e.FullPath}");
            };
            watcher.Changed += (_, e) =>
            {
                if (IsIgnoredFileWatcherDirectory(e.FullPath)) return;
                RefreshRequest($"File Watcher - Touched {e.FullPath}");
            };

            watcher.EnableRaisingEvents = true;
            _watcher = watcher;

            await StatusContext.ToastSuccess($"File Watcher Started: {TargetDirectory}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Watcher] Could not start: {ex.Message}");
        }

        RefreshRequest($"{nameof(StartServerAndWatcher)} Method");
    }

    public async Task StopJsonServer()
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (_fossilJsonProcess is not null)
        {
            try
            {
                if (_fossilJsonProcess is { HasExited: false }) _fossilJsonProcess.Kill();
            }
            catch { }
            finally
            {
                _fossilJsonProcess?.Dispose();
                _fossilJsonProcess = null;
            }

            await StatusContext.ToastSuccess("Fossil Server Stopped");
        }

        _watcher?.Dispose();
        _watcher = null;
    }

    public async Task StringToClipboard(string toClipboard)
    {
        await ClipboardHelper.TextToClipboardIfPossible(toClipboard, StatusContext);
    }

    public async Task TryUpdateTargetDirectory()
    {
        await StopJsonServer();
        await StartServerAndWatcher();
        FauxConsole.TargetDirectory = TargetDirectory;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        try
        {
            if (_fossilJsonProcess is { HasExited: false }) _fossilJsonProcess.Kill();
            _fossilJsonProcess?.Dispose();
        }
        catch { }
    }
}
