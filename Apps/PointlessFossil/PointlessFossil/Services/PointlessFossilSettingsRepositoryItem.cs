using PointlessFossil.Common;

namespace PointlessFossil.Services;

public class PointlessFossilSettingsRepositoryItem : ObservableObject
{
    private string _targetDirectory = string.Empty;
    private string _viewName = string.Empty;

    public string TargetDirectory
    {
        get => _targetDirectory;
        set => SetProperty(ref _targetDirectory, value);
    }

    public string ViewName
    {
        get => _viewName;
        set => SetProperty(ref _viewName, value);
    }

    public string SettingsString()
    {
        return $"{TargetDirectory};{ViewName}";
    }
}
