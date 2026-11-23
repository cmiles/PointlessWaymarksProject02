using System.Text.Json.Serialization;

namespace PointedWaymarks.Models
{
    public class DemPeakRecord
    {
        private string _name = string.Empty;
        private double _lat;
        private double _lon;
        private double _ele;

        [JsonPropertyName("name")]
        public string Name
        {
            get => _name;
            set => _name = value ?? string.Empty;
        }

        [JsonPropertyName("lat")]
        public double Lat
        {
            get => _lat;
            set => _lat = value;
        }

        [JsonPropertyName("latitude")]
        public double Latitude
        {
            get => _lat;
            set { if (_lat == 0) _lat = value; }
        }

        [JsonPropertyName("lon")]
        public double Lon
        {
            get => _lon;
            set => _lon = value;
        }

        [JsonPropertyName("longitude")]
        public double Longitude
        {
            get => _lon;
            set { if (_lon == 0) _lon = value; }
        }

        [JsonPropertyName("lng")]
        public double Lng
        {
            get => _lon;
            set { if (_lon == 0) _lon = value; }
        }

        [JsonPropertyName("ele")]
        public double Ele
        {
            get => _ele;
            set => _ele = value;
        }

        [JsonPropertyName("elevation")]
        public double Elevation
        {
            get => _ele;
            set { if (_ele == 0) _ele = value; }
        }

        [JsonPropertyName("alt")]
        public double Alt
        {
            get => _ele;
            set { if (_ele == 0) _ele = value; }
        }
    }

    public class DemTilePeaks
    {
        [JsonPropertyName("tile")]
        public string Tile { get; set; } = string.Empty;

        [JsonPropertyName("peakCount")]
        public int PeakCount { get; set; }

        [JsonPropertyName("peaks")]
        public System.Collections.Generic.List<DemPeakRecord> Peaks { get; set; } = [];

        [JsonPropertyName("points")]
        public System.Collections.Generic.List<DemPeakRecord>? Points { get; set; }
    }
}
