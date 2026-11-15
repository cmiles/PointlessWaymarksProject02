using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class FauxFossilConsoleOutputItem : ObservableObject
{
    private string _outputType = string.Empty;
    private string _text = string.Empty;

    public DateTimeOffset CreatedOn { get; init; } = DateTimeOffset.Now;

    public string OutputType
    {
        get => _outputType;
        set => SetProperty(ref _outputType, value);
    }

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }
}
