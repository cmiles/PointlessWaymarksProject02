using PointlessFossil.Common;

namespace PointlessFossil.Services;

public class PointlessFossilSettings : ObservableObject
{
    private string _fossilExecutableLocation = string.Empty;
    private string _programUpdateDirectory = "https://software.pointlesswaymarks.com/Software/PointlessWaymarksSoftwareList.json";

    public string FossilExecutableLocation
    {
        get => _fossilExecutableLocation;
        set => SetProperty(ref _fossilExecutableLocation, value);
    }

    public string ProgramUpdateDirectory
    {
        get => _programUpdateDirectory;
        set => SetProperty(ref _programUpdateDirectory, value);
    }
}
