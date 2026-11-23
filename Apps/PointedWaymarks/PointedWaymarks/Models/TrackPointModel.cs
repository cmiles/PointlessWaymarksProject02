#nullable enable
using System;
using System.ComponentModel;

namespace PointedWaymarks.Models
{
    public class TrackPointModel : INotifyPropertyChanged
    {
        private int _index;
        private double _latitude;
        private double _longitude;
        private double? _elevation;
        private DateTime? _time;
        private float? _speed;
        private byte? _heartRate;
        private byte? _cadence;
        private double _distanceFromStart;
        private bool _isSelected;

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Index
        {
            get => _index;
            set { if (_index != value) { _index = value; OnPropertyChanged(nameof(Index)); } }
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

        public double? Elevation
        {
            get => _elevation;
            set { if (_elevation != value) { _elevation = value; OnPropertyChanged(nameof(Elevation)); } }
        }

        public DateTime? Time
        {
            get => _time;
            set { if (_time != value) { _time = value; OnPropertyChanged(nameof(Time)); } }
        }

        public float? Speed
        {
            get => _speed;
            set { if (_speed != value) { _speed = value; OnPropertyChanged(nameof(Speed)); } }
        }

        public byte? HeartRate
        {
            get => _heartRate;
            set { if (_heartRate != value) { _heartRate = value; OnPropertyChanged(nameof(HeartRate)); } }
        }

        public byte? Cadence
        {
            get => _cadence;
            set { if (_cadence != value) { _cadence = value; OnPropertyChanged(nameof(Cadence)); } }
        }

        public double DistanceFromStart
        {
            get => _distanceFromStart;
            set
            {
                if (Math.Abs(_distanceFromStart - value) > 1e-3)
                {
                    _distanceFromStart = value;
                    OnPropertyChanged(nameof(DistanceFromStart));
                    OnPropertyChanged(nameof(DistanceFromStartMiles));
                    OnPropertyChanged(nameof(DistanceFromStartKm));
                }
            }
        }

        public double DistanceFromStartMiles => DistanceFromStart * 0.000621371;

        public double DistanceFromStartKm => DistanceFromStart / 1000.0;

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(nameof(IsSelected)); } }
        }

        public object? RawData { get; set; }

        public TrackPointModel Clone()
        {
            return new TrackPointModel
            {
                Index = Index,
                Latitude = Latitude,
                Longitude = Longitude,
                Elevation = Elevation,
                Time = Time,
                Speed = Speed,
                HeartRate = HeartRate,
                Cadence = Cadence,
                DistanceFromStart = DistanceFromStart,
                IsSelected = IsSelected,
                RawData = RawData
            };
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
