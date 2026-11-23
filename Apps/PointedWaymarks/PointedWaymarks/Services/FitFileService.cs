#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dynastream.Fit;
using PointedWaymarks.Models;
using DateTime = System.DateTime;

namespace PointedWaymarks.Services
{
    public static class FitFileService
    {
        private const double SemicirclesToDegrees = 180.0 / 2147483648.0;

        public static Task<TrackDocument> LoadAsync(Stream stream, string fileName)
        {
            var doc = new TrackDocument
            {
                Name = Path.GetFileNameWithoutExtension(fileName),
                FilePath = fileName,
                FileFormat = "FIT"
            };

            var trackModel = new TrackModel
            {
                Name = doc.Name,
                Color = doc.Color
            };

            var decode = new Decode();
            var broadcaster = new MesgBroadcaster();
            decode.MesgEvent += broadcaster.OnMesg;

            broadcaster.FileIdMesgEvent += (sender, e) =>
            {
                var fileId = new FileIdMesg(e.mesg);
                var timeCreated = fileId.GetTimeCreated();
                if (timeCreated != null)
                {
                    doc.TimeCreated = timeCreated.GetDateTime();
                    if (string.IsNullOrEmpty(doc.Description))
                    {
                        doc.Description = $"Recorded {doc.TimeCreated:yyyy-MM-dd HH:mm:ss}";
                    }
                }
            };

            int ptIdx = 0;
            broadcaster.RecordMesgEvent += (sender, e) =>
            {
                var rawMesg = new Mesg(e.mesg);
                var record = new RecordMesg(rawMesg);

                int? latSemicircles = record.GetPositionLat();
                int? lonSemicircles = record.GetPositionLong();

                if (!TryExtractValidPosition(latSemicircles, lonSemicircles, out double lat, out double lon))
                {
                    return;
                }

                var timestamp = record.GetTimestamp();
                DateTime? time = timestamp?.GetDateTime();

                var pt = new TrackPointModel
                {
                    Index = ptIdx++,
                    Latitude = lat,
                    Longitude = lon,
                    Elevation = record.GetAltitude(),
                    Time = time,
                    Speed = record.GetSpeed(),
                    HeartRate = record.GetHeartRate(),
                    Cadence = record.GetCadence(),
                    RawData = rawMesg
                };

                float? dist = record.GetDistance();
                if (dist.HasValue)
                {
                    pt.DistanceFromStart = dist.Value;
                }

                trackModel.Points.Add(pt);
            };

            decode.Read(stream);

            trackModel.RecalculateStatistics();
            if (trackModel.Points.Count > 0)
            {
                doc.Tracks.Add(trackModel);
            }

            doc.NotifyStructureChanged();
            return Task.FromResult(doc);
        }

        private static bool TryExtractValidPosition(int? latSemi, int? lonSemi, out double lat, out double lon)
        {
            lat = 0;
            lon = 0;

            if (!latSemi.HasValue || !lonSemi.HasValue) return false;
            if (latSemi.Value == 0x7FFFFFFF || lonSemi.Value == 0x7FFFFFFF) return false;

            lat = latSemi.Value * SemicirclesToDegrees;
            lon = lonSemi.Value * SemicirclesToDegrees;

            if (Math.Abs(lat) < 0.0001 && Math.Abs(lon) < 0.0001) return false;
            if (lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0) return false;

            return true;
        }
    }
}
