#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using NetTopologySuite.IO;
using PointedWaymarks.Models;

namespace PointedWaymarks.Services
{
    public static class GpxFileService
    {
        public static Task<TrackDocument> LoadAsync(Stream stream, string fileName)
        {
            var doc = new TrackDocument
            {
                Name = Path.GetFileNameWithoutExtension(fileName),
                FilePath = fileName,
                FileFormat = "GPX"
            };

            using var xmlReader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true });
            var gpxFile = GpxFile.ReadFrom(xmlReader, new GpxReaderSettings());

            if (!string.IsNullOrWhiteSpace(gpxFile.Metadata?.Name))
            {
                doc.Name = gpxFile.Metadata.Name.Trim();
            }
            if (!string.IsNullOrWhiteSpace(gpxFile.Metadata?.Description))
            {
                doc.Description = gpxFile.Metadata.Description.Trim();
            }
            if (!string.IsNullOrWhiteSpace(gpxFile.Metadata?.Author?.Name))
            {
                doc.Author = gpxFile.Metadata.Author.Name.Trim();
            }
            if (gpxFile.Metadata?.CreationTimeUtc != null)
            {
                doc.TimeCreated = gpxFile.Metadata.CreationTimeUtc.Value;
            }

            // 1. Waypoints
            if (gpxFile.Waypoints != null)
            {
                int wptIdx = 1;
                foreach (var wpt in gpxFile.Waypoints)
                {
                    var w = new WaypointModel
                    {
                        Id = $"wpt_{wptIdx}_{Guid.NewGuid():N}",
                        Name = !string.IsNullOrWhiteSpace(wpt.Name) ? wpt.Name.Trim() : $"Waypoint {wptIdx}",
                        Description = wpt.Description?.Trim() ?? string.Empty,
                        Comment = wpt.Comment?.Trim() ?? string.Empty,
                        Symbol = !string.IsNullOrWhiteSpace(wpt.SymbolText) ? wpt.SymbolText.Trim() : "Flag",
                        Latitude = wpt.Latitude.Value,
                        Longitude = wpt.Longitude.Value,
                        ElevationInMeters = wpt.ElevationInMeters,
                        TimestampUtc = wpt.TimestampUtc,
                        Type = wpt.Classification?.Trim() ?? string.Empty,
                        RawData = wpt
                    };
                    doc.Waypoints.Add(w);
                    wptIdx++;
                }
            }

            // 2. Tracks
            if (gpxFile.Tracks != null && gpxFile.Tracks.Count > 0)
            {
                int trkIdx = 1;
                foreach (var trk in gpxFile.Tracks)
                {
                    var trackModel = new TrackModel
                    {
                        Id = $"trk_{trkIdx}_{Guid.NewGuid():N}",
                        Name = !string.IsNullOrWhiteSpace(trk.Name) ? trk.Name.Trim() : $"Track {trkIdx}",
                        Description = trk.Description?.Trim() ?? string.Empty,
                        Color = doc.Color
                    };

                    int ptIdx = 0;
                    if (trk.Segments != null)
                    {
                        foreach (var seg in trk.Segments)
                        {
                            if (seg.Waypoints == null) continue;
                            foreach (var pt in seg.Waypoints)
                            {
                                var p = new TrackPointModel
                                {
                                    Index = ptIdx++,
                                    Latitude = pt.Latitude.Value,
                                    Longitude = pt.Longitude.Value,
                                    Elevation = pt.ElevationInMeters,
                                    Time = pt.TimestampUtc,
                                    RawData = pt
                                };
                                trackModel.Points.Add(p);
                            }
                        }
                    }

                    trackModel.RecalculateStatistics();
                    doc.Tracks.Add(trackModel);
                    trkIdx++;
                }
            }
            // 3. Fallback: if no tracks but routes exist
            else if (gpxFile.Routes != null && gpxFile.Routes.Count > 0)
            {
                int rteIdx = 1;
                foreach (var rte in gpxFile.Routes)
                {
                    var trackModel = new TrackModel
                    {
                        Id = $"rte_{rteIdx}_{Guid.NewGuid():N}",
                        Name = !string.IsNullOrWhiteSpace(rte.Name) ? rte.Name.Trim() : $"Route {rteIdx}",
                        Description = rte.Description?.Trim() ?? string.Empty,
                        Color = doc.Color
                    };

                    int ptIdx = 0;
                    if (rte.Waypoints != null)
                    {
                        foreach (var pt in rte.Waypoints)
                        {
                            var p = new TrackPointModel
                            {
                                Index = ptIdx++,
                                Latitude = pt.Latitude.Value,
                                Longitude = pt.Longitude.Value,
                                Elevation = pt.ElevationInMeters,
                                Time = pt.TimestampUtc,
                                RawData = pt
                            };
                            trackModel.Points.Add(p);
                        }
                    }

                    trackModel.RecalculateStatistics();
                    doc.Tracks.Add(trackModel);
                    rteIdx++;
                }
            }

            doc.NotifyStructureChanged();
            return Task.FromResult(doc);
        }

        public static Task SaveAsync(TrackDocument document, Stream stream)
        {
            var gpxFile = new GpxFile();

            var author = !string.IsNullOrWhiteSpace(document.Author)
                ? new GpxPerson(document.Author, null, null)
                : new GpxPerson("PointedWaymarks", null, null);

            gpxFile.Metadata = new GpxMetadata("PointedWaymarks")
                .WithName(document.Name)
                .WithDescription(document.Description)
                .WithAuthor(author)
                .WithCreationTimeUtc(document.TimeCreated ?? DateTime.UtcNow);

            // Export Waypoints
            foreach (var w in document.Waypoints)
            {
                var gpxWpt = new GpxWaypoint(new GpxLongitude(w.Longitude), new GpxLatitude(w.Latitude))
                    .WithName(w.Name)
                    .WithDescription(string.IsNullOrEmpty(w.Description) ? null : w.Description)
                    .WithComment(string.IsNullOrEmpty(w.Comment) ? null : w.Comment)
                    .WithSymbolText(string.IsNullOrEmpty(w.Symbol) ? null : w.Symbol)
                    .WithClassification(string.IsNullOrEmpty(w.Type) ? null : w.Type);

                if (w.ElevationInMeters.HasValue)
                {
                    gpxWpt = gpxWpt.WithElevationInMeters(w.ElevationInMeters.Value);
                }
                if (w.TimestampUtc.HasValue)
                {
                    gpxWpt = gpxWpt.WithTimestampUtc(w.TimestampUtc.Value);
                }

                gpxFile.Waypoints.Add(gpxWpt);
            }

            // Export Tracks
            foreach (var trk in document.Tracks)
            {
                var trackWaypoints = new List<GpxWaypoint>();
                foreach (var p in trk.Points)
                {
                    var pt = new GpxWaypoint(new GpxLongitude(p.Longitude), new GpxLatitude(p.Latitude));
                    if (p.Elevation.HasValue)
                    {
                        pt = pt.WithElevationInMeters(p.Elevation.Value);
                    }
                    if (p.Time.HasValue)
                    {
                        pt = pt.WithTimestampUtc(p.Time.Value);
                    }
                    trackWaypoints.Add(pt);
                }

                var seg = new GpxTrackSegment().WithWaypoints(trackWaypoints);
                var gpxTrk = new GpxTrack()
                    .WithName(trk.Name)
                    .WithDescription(trk.Description)
                    .WithSegments(ImmutableArray.Create(seg));

                gpxFile.Tracks.Add(gpxTrk);
            }

            var xmlWriterSettings = new XmlWriterSettings
            {
                Encoding = Encoding.UTF8,
                Indent = true
            };

            using var xmlWriter = XmlWriter.Create(stream, xmlWriterSettings);
            gpxFile.WriteTo(xmlWriter, new GpxWriterSettings());
            xmlWriter.Flush();

            return Task.CompletedTask;
        }
    }
}
