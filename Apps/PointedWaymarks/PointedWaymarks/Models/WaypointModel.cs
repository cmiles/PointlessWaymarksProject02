#nullable enable
using System;
using System.ComponentModel;

namespace PointedWaymarks.Models
{
    public class WaypointModel : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString("N");
        private string _name = "Waypoint";
        private string _description = string.Empty;
        private string _comment = string.Empty;
        private string _symbol = "Flag";
        private double _latitude;
        private double _longitude;
        private double? _elevationInMeters;
        private DateTime? _timestampUtc;
        private string _type = string.Empty;
        private bool _isSelected;
        private double? _distanceToSelectedTrackMeters;

        public event PropertyChangedEventHandler? PropertyChanged;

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

        public string Description
        {
            get => _description;
            set { if (_description != value) { _description = value; OnPropertyChanged(nameof(Description)); } }
        }

        public string Comment
        {
            get => _comment;
            set { if (_comment != value) { _comment = value; OnPropertyChanged(nameof(Comment)); } }
        }

        public string Symbol
        {
            get => _symbol;
            set { if (_symbol != value) { _symbol = value; OnPropertyChanged(nameof(Symbol)); } }
        }

        public double Latitude
        {
            get => _latitude;
            set { if (Math.Abs(_latitude - value) > 1e-9) { _latitude = value; OnPropertyChanged(nameof(Latitude)); } }
        }

        public double Longitude
        {
            get => _longitude;
            set { if (Math.Abs(_longitude - value) > 1e-9) { _longitude = value; OnPropertyChanged(nameof(Longitude)); } }
        }

        public double? ElevationInMeters
        {
            get => _elevationInMeters;
            set { if (_elevationInMeters != value) { _elevationInMeters = value; OnPropertyChanged(nameof(ElevationInMeters)); } }
        }

        public DateTime? TimestampUtc
        {
            get => _timestampUtc;
            set { if (_timestampUtc != value) { _timestampUtc = value; OnPropertyChanged(nameof(TimestampUtc)); } }
        }

        public string Type
        {
            get => _type;
            set { if (_type != value) { _type = value; OnPropertyChanged(nameof(Type)); } }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(nameof(IsSelected)); } }
        }

        public double? DistanceToSelectedTrackMeters
        {
            get => _distanceToSelectedTrackMeters;
            set { if (_distanceToSelectedTrackMeters != value) { _distanceToSelectedTrackMeters = value; OnPropertyChanged(nameof(DistanceToSelectedTrackMeters)); } }
        }

        public object? RawData { get; set; }

        public WaypointModel Clone()
        {
            return new WaypointModel
            {
                Id = Id,
                Name = Name,
                Description = Description,
                Comment = Comment,
                Symbol = Symbol,
                Latitude = Latitude,
                Longitude = Longitude,
                ElevationInMeters = ElevationInMeters,
                TimestampUtc = TimestampUtc,
                Type = Type,
                IsSelected = IsSelected,
                DistanceToSelectedTrackMeters = DistanceToSelectedTrackMeters,
                RawData = RawData
            };
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
