using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class FossilProcessRunnerHistory : ObservableObject
{
    private string _historyContent = string.Empty;
    private DateTimeOffset _historyCreatedOn = DateTimeOffset.Now;

    public string HistoryContent
    {
        get => _historyContent;
        set => SetProperty(ref _historyContent, value);
    }

    public DateTimeOffset HistoryCreatedOn
    {
        get => _historyCreatedOn;
        set => SetProperty(ref _historyCreatedOn, value);
    }
}
