#nullable enable
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace PointedWaymarks.Models
{
    public class TrackDocument : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString("N");
        private string _name = "Untitled";
        private string? _filePath;
        private string _fileFormat = "GPX";
        private bool _isVisible = true;
        private bool _isSelected;
        private bool _isDirty;
        private string _color = "#0284C7";
        private string _author = string.Empty;
        private string _description = string.Empty;
        private DateTime? _timeCreated;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ObservableCollection<TrackModel> Tracks { get; } = new();
        public ObservableCollection<WaypointModel> Waypoints { get; } = new();

        public string Id
        {
            get => _id;
            set { if (_id != value) { _id = value; OnPropertyChanged(nameof(Id)); } }
        }

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); } }
        }

        public string? FilePath
        {
            get => _filePath;
            set { if (_filePath != value) { _filePath = value; OnPropertyChanged(nameof(FilePath)); } }
        }

        public string FileFormat
        {
            get => _fileFormat;
            set { if (_fileFormat != value) { _fileFormat = value; OnPropertyChanged(nameof(FileFormat)); } }
        }

        public bool IsVisible
        {
            get => _isVisible;
            set { if (_isVisible != value) { _isVisible = value; OnPropertyChanged(nameof(IsVisible)); } }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(nameof(IsSelected)); } }
        }

        public bool IsDirty
        {
            get => _isDirty;
            set { if (_isDirty != value) { _isDirty = value; OnPropertyChanged(nameof(IsDirty)); } }
        }

        public string Color
        {
            get => _color;
            set
            {
                if (_color != value)
                {
                    _color = value;
                    foreach (var trk in Tracks)
                    {
                        trk.Color = value;
                    }
                    OnPropertyChanged(nameof(Color));
                }
            }
        }

        public string Author
        {
            get => _author;
            set { if (_author != value) { _author = value; OnPropertyChanged(nameof(Author)); } }
        }

        public string Description
        {
            get => _description;
            set { if (_description != value) { _description = value; OnPropertyChanged(nameof(Description)); } }
        }

        public DateTime? TimeCreated
        {
            get => _timeCreated;
            set { if (_timeCreated != value) { _timeCreated = value; OnPropertyChanged(nameof(TimeCreated)); } }
        }

        public string SummaryText
        {
            get
            {
                int trackCount = Tracks.Count;
                int wptCount = Waypoints.Count;
                int totalPoints = Tracks.Sum(t => t.Points.Count);

                var parts = new System.Collections.Generic.List<string>();
                if (trackCount > 0)
                {
                    parts.Add($"{trackCount} trk ({totalPoints:N0} pts)");
                }
                if (wptCount > 0)
                {
                    parts.Add($"{wptCount} wpt");
                }
                if (parts.Count == 0) return "Empty document";
                return string.Join(" · ", parts);
            }
        }

        public void NotifyStructureChanged()
        {
            OnPropertyChanged(nameof(SummaryText));
        }

        public void MarkDirty()
        {
            IsDirty = true;
            NotifyStructureChanged();
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
