#nullable enable
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using PointedWaymarks.Services;

namespace PointedWaymarks.Models
{
    public class TrackModel : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString("N");
        private string _name = "Track";
        private string _description = string.Empty;
        private string _color = "#0284C7";
        private bool _isVisible = true;
        private bool _isSelected;
        private bool _isEditing;

        private double _totalDistanceMeters;
        private double _totalClimbMeters;
        private double _totalDescentMeters;
        private double _minElevationMeters;
        private double _maxElevationMeters;
        private DateTime? _startTime;
        private DateTime? _endTime;
        private TimeSpan _duration;
        private double _avgSpeedKmH;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ObservableCollection<TrackPointModel> Points { get; } = new();

        public TrackModel()
        {
            AppSettingsService.UnitsChanged += (_, _) => NotifyUnitsChanged();
        }

        public string PrimaryDistanceText => AppSettingsService.LoadUnitsIsMetric()
            ? $"{TotalDistanceKm:F2} km"
            : $"{TotalDistanceMiles:F2} mi";

        public string SecondaryDistanceText => AppSettingsService.LoadUnitsIsMetric()
            ? $"{TotalDistanceMiles:F2} mi"
            : $"{TotalDistanceKm:F2} km";

        public string ClimbText => AppSettingsService.LoadUnitsIsMetric()
            ? $"+ {TotalClimbMeters:N0} m"
            : $"+ {TotalClimbFeet:N0} ft";

        public string DescentText => AppSettingsService.LoadUnitsIsMetric()
            ? $"- {TotalDescentMeters:N0} m"
            : $"- {TotalDescentFeet:N0} ft";

        public string ElevationRangeText => AppSettingsService.LoadUnitsIsMetric()
            ? $"{MinElevationMeters:N0} - {MaxElevationMeters:N0} m"
            : $"{MinElevationFeet:N0} - {MaxElevationFeet:N0} ft";

        public string AvgSpeedText => AppSettingsService.LoadUnitsIsMetric()
            ? $"{AvgSpeedKmH:F1} km/h"
            : $"{AvgSpeedMph:F1} mph";

        public void NotifyUnitsChanged()
        {
            OnPropertyChanged(nameof(PrimaryDistanceText));
            OnPropertyChanged(nameof(SecondaryDistanceText));
            OnPropertyChanged(nameof(ClimbText));
            OnPropertyChanged(nameof(DescentText));
            OnPropertyChanged(nameof(ElevationRangeText));
            OnPropertyChanged(nameof(AvgSpeedText));
        }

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

        public string Color
        {
            get => _color;
            set { if (_color != value) { _color = value; OnPropertyChanged(nameof(Color)); } }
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

        public bool IsEditing
        {
            get => _isEditing;
            set { if (_isEditing != value) { _isEditing = value; OnPropertyChanged(nameof(IsEditing)); } }
        }

        public double TotalDistanceMeters
        {
            get => _totalDistanceMeters;
            set { if (Math.Abs(_totalDistanceMeters - value) > 1e-2) { _totalDistanceMeters = value; OnPropertyChanged(nameof(TotalDistanceMeters)); OnPropertyChanged(nameof(TotalDistanceKm)); OnPropertyChanged(nameof(TotalDistanceMiles)); } }
        }

        public double TotalDistanceKm => TotalDistanceMeters / 1000.0;
        public double TotalDistanceMiles => TotalDistanceMeters * 0.000621371;

        public double TotalClimbMeters
        {
            get => _totalClimbMeters;
            set { if (Math.Abs(_totalClimbMeters - value) > 1e-2) { _totalClimbMeters = value; OnPropertyChanged(nameof(TotalClimbMeters)); OnPropertyChanged(nameof(TotalClimbFeet)); } }
        }
        public double TotalClimbFeet => TotalClimbMeters * 3.28084;

        public double TotalDescentMeters
        {
            get => _totalDescentMeters;
            set { if (Math.Abs(_totalDescentMeters - value) > 1e-2) { _totalDescentMeters = value; OnPropertyChanged(nameof(TotalDescentMeters)); OnPropertyChanged(nameof(TotalDescentFeet)); } }
        }
        public double TotalDescentFeet => TotalDescentMeters * 3.28084;

        public double MinElevationMeters
        {
            get => _minElevationMeters;
            set { if (Math.Abs(_minElevationMeters - value) > 1e-2) { _minElevationMeters = value; OnPropertyChanged(nameof(MinElevationMeters)); OnPropertyChanged(nameof(MinElevationFeet)); } }
        }
        public double MinElevationFeet => MinElevationMeters * 3.28084;

        public double MaxElevationMeters
        {
            get => _maxElevationMeters;
            set { if (Math.Abs(_maxElevationMeters - value) > 1e-2) { _maxElevationMeters = value; OnPropertyChanged(nameof(MaxElevationMeters)); OnPropertyChanged(nameof(MaxElevationFeet)); } }
        }
        public double MaxElevationFeet => MaxElevationMeters * 3.28084;

        public DateTime? StartTime
        {
            get => _startTime;
            set { if (_startTime != value) { _startTime = value; OnPropertyChanged(nameof(StartTime)); } }
        }

        public DateTime? EndTime
        {
            get => _endTime;
            set { if (_endTime != value) { _endTime = value; OnPropertyChanged(nameof(EndTime)); } }
        }

        public TimeSpan Duration
        {
            get => _duration;
            set { if (_duration != value) { _duration = value; OnPropertyChanged(nameof(Duration)); } }
        }

        public double AvgSpeedKmH
        {
            get => _avgSpeedKmH;
            set { if (Math.Abs(_avgSpeedKmH - value) > 1e-2) { _avgSpeedKmH = value; OnPropertyChanged(nameof(AvgSpeedKmH)); OnPropertyChanged(nameof(AvgSpeedMph)); } }
        }
        public double AvgSpeedMph => AvgSpeedKmH * 0.621371;

        public int PointCount => Points.Count;

        public void RecalculateStatistics()
        {
            OnPropertyChanged(nameof(PointCount));

            if (Points.Count == 0)
            {
                TotalDistanceMeters = 0;
                TotalClimbMeters = 0;
                TotalDescentMeters = 0;
                MinElevationMeters = 0;
                MaxElevationMeters = 0;
                StartTime = null;
                EndTime = null;
                Duration = TimeSpan.Zero;
                AvgSpeedKmH = 0;
                return;
            }

            double dist = 0;
            double climb = 0;
            double descent = 0;
            double minEle = double.MaxValue;
            double maxEle = double.MinValue;
            DateTime? firstTime = null;
            DateTime? lastTime = null;

            Points[0].Index = 0;
            Points[0].DistanceFromStart = 0;

            if (Points[0].Time.HasValue) firstTime = Points[0].Time;
            if (Points[0].Elevation.HasValue)
            {
                minEle = Math.Min(minEle, Points[0].Elevation.Value);
                maxEle = Math.Max(maxEle, Points[0].Elevation.Value);
            }

            for (int i = 1; i < Points.Count; i++)
            {
                var prev = Points[i - 1];
                var curr = Points[i];

                curr.Index = i;

                double segDist = HaversineMeters(prev.Latitude, prev.Longitude, curr.Latitude, curr.Longitude);
                dist += segDist;
                curr.DistanceFromStart = dist;

                if (curr.Elevation.HasValue)
                {
                    minEle = Math.Min(minEle, curr.Elevation.Value);
                    maxEle = Math.Max(maxEle, curr.Elevation.Value);

                    if (prev.Elevation.HasValue)
                    {
                        double diff = curr.Elevation.Value - prev.Elevation.Value;
                        if (diff > 0.6) climb += diff;
                        else if (diff < -0.6) descent += Math.Abs(diff);
                    }
                }

                if (curr.Time.HasValue)
                {
                    if (!firstTime.HasValue) firstTime = curr.Time;
                    lastTime = curr.Time;
                }
            }

            TotalDistanceMeters = dist;
            TotalClimbMeters = climb;
            TotalDescentMeters = descent;
            MinElevationMeters = minEle < double.MaxValue ? minEle : 0;
            MaxElevationMeters = maxEle > double.MinValue ? maxEle : 0;
            StartTime = firstTime;
            EndTime = lastTime;

            if (firstTime.HasValue && lastTime.HasValue && lastTime > firstTime)
            {
                Duration = lastTime.Value - firstTime.Value;
                if (Duration.TotalHours > 0)
                {
                    AvgSpeedKmH = (dist / 1000.0) / Duration.TotalHours;
                }
            }
            else
            {
                Duration = TimeSpan.Zero;
                AvgSpeedKmH = 0;
            }
        }

        public static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
        {
            const double r = 6371000.0;
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            return r * c;
        }

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
