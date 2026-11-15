using PointlessFossil.Common;

namespace PointlessFossil.Controls;

public class DataRequestHistoryItem : ObservableObject
{
    private DateTimeOffset _created = DateTimeOffset.Now;
    private string _data = string.Empty;
    private string _source = string.Empty;
    private string _title = string.Empty;
    private bool _trySelectAfterAdd;

    public DateTimeOffset Created
    {
        get => _created;
        set => SetProperty(ref _created, value);
    }

    public string Data
    {
        get => _data;
        set => SetProperty(ref _data, value);
    }

    public string Source
    {
        get => _source;
        set => SetProperty(ref _source, value);
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public bool TrySelectAfterAdd
    {
        get => _trySelectAfterAdd;
        set => SetProperty(ref _trySelectAfterAdd, value);
    }
}
