using System.Text;
using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class RepositoryViewFile : ObservableObject
{
    private string _fileName;
    private string _repositoryDirectory;
    private List<string> _status;
    private string _statusString;

    public RepositoryViewFile(string fullName, List<string> status)
    {
        _fileName = Path.GetFileName(fullName);
        _repositoryDirectory = Path.GetDirectoryName(fullName) ?? string.Empty;
        _status = status;
        _statusString = string.Join(", ", status);
    }

    public string FileName
    {
        get => _fileName;
        set => SetProperty(ref _fileName, value);
    }

    public string RepositoryDirectory
    {
        get => _repositoryDirectory;
        set => SetProperty(ref _repositoryDirectory, value);
    }

    public List<string> Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                StatusString = string.Join(", ", value ?? []);
            }
        }
    }

    public string StatusString
    {
        get => _statusString;
        set => SetProperty(ref _statusString, value);
    }

    public string RepositoryName(bool useForwardSlash = false)
    {
        var path = Path.Combine(RepositoryDirectory, FileName);
        if (useForwardSlash)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith('/')) path = path.TrimStart('/');
        }

        return path;
    }

    public string FullPathAndName(string localRoot)
    {
        return Path.GetFullPath(Path.Combine(localRoot, RepositoryName()));
    }

    public string EscapedRepositoryFullName(string localRoot)
    {
        var fullName = Path.GetFullPath(Path.Combine(localRoot, RepositoryName()));
        if (string.IsNullOrEmpty(fullName)) return string.Empty;

        var needsQuotes = fullName.Any(c => char.IsWhiteSpace(c) || c == '"');
        if (!needsQuotes) return fullName;

        var sb = new StringBuilder();
        sb.Append('"');
        foreach (var c in fullName)
        {
            if (c is '\\' or '"') sb.Append('\\');
            sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }
}
