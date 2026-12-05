#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PointedWaymarks.Models;
using PointedWaymarks.Services;
using PointedWaymarks.ViewModels;

namespace PointedWaymarks.Controls
{
    public partial class ElevationProfileControl : UserControl
    {
        private MainViewModel? _viewModel;
        private double _chartWidth;
        private double _chartHeight;

        public ElevationProfileControl()
        {
            InitializeComponent();
            Loaded += ElevationProfileControl_Loaded;
            SizeChanged += ElevationProfileControl_SizeChanged;
            DataContextChanged += ElevationProfileControl_DataContextChanged;
            ThemeManager.Current.ThemeChanged += (s, e) => RenderChart();
            AppSettingsService.UnitsChanged += (s, e) => RenderChart();
        }

        private void ElevationProfileControl_Loaded(object sender, RoutedEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine("[ElevationProfileControl] Loaded");
            RenderChart();
        }

        private void ElevationProfileControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged -= Vm_PropertyChanged;
                _viewModel.ProfilePointSelected -= Vm_ProfilePointSelected;
            }

            _viewModel = DataContext as MainViewModel;
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged += Vm_PropertyChanged;
                _viewModel.ProfilePointSelected += Vm_ProfilePointSelected;
            }

            RenderChart();
        }

        private void Vm_ProfilePointSelected(object? sender, (TrackPointModel Point, bool ZoomIfNeeded) e)
        {
            UpdateIndicatorForPoint(e.Point);
        }

        private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTrack) ||
                e.PropertyName == nameof(MainViewModel.ProjectedWaypointMarkers) ||
                e.PropertyName == nameof(MainViewModel.BufferDistanceMeters))
            {
                RenderChart();
            }
        }

        private void ElevationProfileControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RenderChart();
        }

        public void RenderChart()
        {
            _chartWidth = ChartContainer.ActualWidth;
            _chartHeight = ChartContainer.ActualHeight;

            ProfileCanvas.Children.Clear();
            HoverLine.Visibility = Visibility.Collapsed;
            HoverDot.Visibility = Visibility.Collapsed;

            var track = _viewModel?.ActiveTrack;
            if (track == null || track.Points.Count < 2)
            {
                TxtHoverInfo.Text = track != null && track.Points.Count > 0 
                    ? $"Track: {track.Name} ({track.Points.Count} points)" 
                    : "Select a track to view elevation profile";
                return;
            }

            if (_chartWidth < 50 || _chartHeight < 50)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _chartWidth = ChartContainer.ActualWidth;
                    _chartHeight = ChartContainer.ActualHeight;
                    if (_chartWidth >= 50 && _chartHeight >= 50)
                    {
                        RenderChart();
                    }
                });
                return;
            }

            var points = track.Points;
            double totalDist = track.TotalDistanceMeters;
            if (totalDist <= 0)
            {
                track.RecalculateStatistics();
                totalDist = track.TotalDistanceMeters;
            }
            if (totalDist <= 0) return;

            // Show summary in header
            TxtHoverInfo.Text = $"Total: {track.TotalDistanceMiles:F2} mi · Min: {track.MinElevationFeet:N0} ft · Max: {track.MaxElevationFeet:N0} ft · +{track.TotalClimbFeet:N0} ft";

            // Determine elevation bounds
            double minEle = points.Where(p => p.Elevation.HasValue).Select(p => p.Elevation!.Value).DefaultIfEmpty(0).Min();
            double maxEle = points.Where(p => p.Elevation.HasValue).Select(p => p.Elevation!.Value).DefaultIfEmpty(100).Max();

            // Add margin to min/max
            double eleRange = maxEle - minEle;
            if (eleRange < 10) eleRange = 10;
            double displayMin = Math.Max(0, minEle - eleRange * 0.08);
            double displayMax = maxEle + eleRange * 0.12;
            double displayRange = displayMax - displayMin;

            // 1. Draw Elevation Grid Lines
            int numGridLines = 4;
            var isDark = ThemeManager.Current.IsDark;
            var gridColor = isDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0);
            var textColor = isDark ? Color.FromArgb(160, 255, 255, 255) : Color.FromArgb(160, 0, 0, 0);

            for (int i = 0; i <= numGridLines; i++)
            {
                double eleVal = displayMin + (displayRange / numGridLines) * i;
                double y = _chartHeight - ((eleVal - displayMin) / displayRange) * _chartHeight;

                var gridLine = new Line
                {
                    X1 = 0,
                    Y1 = y,
                    X2 = _chartWidth,
                    Y2 = y,
                    Stroke = new SolidColorBrush(gridColor),
                    StrokeThickness = 1
                };
                ProfileCanvas.Children.Add(gridLine);

                // Elevation Label in Feet and Meters
                bool isMetric = AppSettingsService.LoadUnitsIsMetric();
                double eleFt = eleVal * 3.28084;
                var lbl = new TextBlock
                {
                    Text = isMetric ? $"{eleVal:N0} m ({eleFt:N0} ft)" : $"{eleFt:N0} ft ({eleVal:N0} m)",
                    FontSize = 9,
                    Foreground = new SolidColorBrush(textColor)
                };
                Canvas.SetLeft(lbl, 6);
                Canvas.SetTop(lbl, Math.Max(0, y - 12));
                ProfileCanvas.Children.Add(lbl);
            }

            // 2. Build Polyline and Polygon Points
            var polylinePoints = new PointCollection();
            var polygonPoints = new PointCollection
            {
                new Point(0, _chartHeight)
            };

            // Sample points for high performance
            int maxSamples = Math.Min(points.Count, 800);
            double step = (double)(points.Count - 1) / (maxSamples - 1);

            for (int i = 0; i < maxSamples; i++)
            {
                int ptIdx = (int)Math.Round(i * step);
                if (ptIdx >= points.Count) ptIdx = points.Count - 1;
                var pt = points[ptIdx];

                double x = (pt.DistanceFromStart / totalDist) * _chartWidth;
                double ele = pt.Elevation ?? minEle;
                double y = _chartHeight - ((ele - displayMin) / displayRange) * _chartHeight;

                var p = new Point(x, y);
                polylinePoints.Add(p);
                polygonPoints.Add(p);
            }

            polygonPoints.Add(new Point(_chartWidth, _chartHeight));

            // Area polygon with gradient fill
            var fillBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            fillBrush.GradientStops.Add(new GradientStop(Color.FromArgb(120, 2, 132, 199), 0.0));
            fillBrush.GradientStops.Add(new GradientStop(Color.FromArgb(20, 2, 132, 199), 1.0));

            var areaPolygon = new Polygon
            {
                Points = polygonPoints,
                Fill = fillBrush
            };
            ProfileCanvas.Children.Add(areaPolygon);

            // Curve stroke line
            var curveLine = new Polyline
            {
                Points = polylinePoints,
                Stroke = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)),
                StrokeThickness = 2
            };
            ProfileCanvas.Children.Add(curveLine);

            // 3. Draw Projected Nearby Waypoints along the Elevation Profile
            if (_viewModel != null && _viewModel.ProjectedWaypointMarkers.Count > 0)
            {
                foreach (var marker in _viewModel.ProjectedWaypointMarkers)
                {
                    double x = (marker.DistanceAlongTrackMeters / totalDist) * _chartWidth;
                    double y = _chartHeight - ((marker.ElevationMeters - displayMin) / displayRange) * _chartHeight;

                    // Vertical dashed indicator line from chart bottom to waypoint elevation
                    var wptLine = new Line
                    {
                        X1 = x,
                        Y1 = _chartHeight,
                        X2 = x,
                        Y2 = y,
                        Stroke = new SolidColorBrush(Color.FromArgb(180, 245, 158, 11)), // Amber
                        StrokeThickness = 1.5,
                        StrokeDashArray = new DoubleCollection { 2, 2 }
                    };
                    ProfileCanvas.Children.Add(wptLine);

                    // Circular Pin Marker
                    var pin = new Border
                    {
                        Width = 16,
                        Height = 16,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
                        BorderBrush = new SolidColorBrush(Colors.White),
                        BorderThickness = new Thickness(1.5),
                        Cursor = Cursors.Hand
                    };

                    var pinText = new TextBlock
                    {
                        Text = "📍",
                        FontSize = 9,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    pin.Child = pinText;

                    Canvas.SetLeft(pin, x - 8);
                    Canvas.SetTop(pin, y - 8);

                    var currentWpt = marker.Waypoint;
                    pin.MouseLeftButtonDown += (s, ev) =>
                    {
                        if (_viewModel != null && _viewModel.IsTrackEditingMode) return;
                        _viewModel.ActiveWaypoint = currentWpt;
                        _viewModel.TriggerHoverScrub(currentWpt.Latitude, currentWpt.Longitude);
                    };

                    ToolTipService.SetToolTip(pin, $"{marker.Name}\nDistance on track: {(marker.DistanceAlongTrackMeters * 0.000621371):F2} mi ({(marker.DistanceAlongTrackMeters / 1000.0):F2} km)\nElevation: {(marker.ElevationMeters * 3.28084):N0} ft ({marker.ElevationMeters:N0} m)\nOffset from track: {marker.OffsetFromTrackMeters:N0}m");
                    ProfileCanvas.Children.Add(pin);

                    // Waypoint Name Label above pin
                    var nameLabel = new TextBlock
                    {
                        Text = marker.Name,
                        FontSize = 9,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(isDark ? Color.FromArgb(255, 248, 250, 252) : Color.FromArgb(255, 15, 23, 42)),
                        Cursor = Cursors.Hand
                    };
                    Canvas.SetLeft(nameLabel, Math.Min(_chartWidth - 80, Math.Max(2, x - 20)));
                    Canvas.SetTop(nameLabel, Math.Max(2, y - 24));
                    nameLabel.MouseLeftButtonDown += (s, ev) =>
                    {
                        if (_viewModel != null && _viewModel.IsTrackEditingMode) return;
                        _viewModel.ActiveWaypoint = currentWpt;
                    };
                    ProfileCanvas.Children.Add(nameLabel);
                }
            }

            if (_viewModel?.SelectedProfilePoint != null)
            {
                UpdateIndicatorForPoint(_viewModel.SelectedProfilePoint);
            }
            else
            {
                bool isMetric = AppSettingsService.LoadUnitsIsMetric();
                HoverLine.Y2 = _chartHeight;
                TxtHoverInfo.Text = isMetric
                    ? $"Total: {(totalDist / 1000.0):F2} km ({(totalDist * 0.000621371):F2} mi) · Min: {minEle:N0} m · Max: {maxEle:N0} m · +{track.TotalClimbMeters:N0} m"
                    : $"Total: {(totalDist * 0.000621371):F2} mi ({(totalDist / 1000.0):F2} km) · Min: {(minEle * 3.28084):N0} ft · Max: {(maxEle * 3.28084):N0} ft · +{(track.TotalClimbFeet):N0} ft";
            }
        }

        private void UpdateIndicatorForPoint(TrackPointModel pt)
        {
            var track = _viewModel?.ActiveTrack;
            if (track == null || track.Points.Count < 2 || _chartWidth <= 0 || _chartHeight <= 0) return;

            double totalDist = track.TotalDistanceMeters;
            if (totalDist <= 0) return;

            var points = track.Points;
            double minEle = points.Where(p => p.Elevation.HasValue).Select(p => p.Elevation!.Value).DefaultIfEmpty(0).Min();
            double maxEle = points.Where(p => p.Elevation.HasValue).Select(p => p.Elevation!.Value).DefaultIfEmpty(100).Max();
            double eleRange = maxEle - minEle;
            if (eleRange < 10) eleRange = 10;
            double displayMin = Math.Max(0, minEle - eleRange * 0.08);
            double displayMax = maxEle + eleRange * 0.12;
            double displayRange = displayMax - displayMin;

            double x = (pt.DistanceFromStart / totalDist) * _chartWidth;
            double ele = pt.Elevation ?? minEle;
            double y = _chartHeight - ((ele - displayMin) / displayRange) * _chartHeight;

            HoverLine.X1 = x;
            HoverLine.X2 = x;
            HoverLine.Y2 = _chartHeight;
            HoverLine.Visibility = Visibility.Visible;

            Canvas.SetLeft(HoverDot, x - 6);
            Canvas.SetTop(HoverDot, y - 6);
            HoverDot.Visibility = Visibility.Visible;

            bool isMetric = AppSettingsService.LoadUnitsIsMetric();
            double distMi = pt.DistanceFromStart * 0.000621371;
            double distKm = pt.DistanceFromStart / 1000.0;
            double eleFt = ele * 3.28084;
            TxtHoverInfo.Text = isMetric
                ? $"Profile Point: {distKm:F2} km ({distMi:F2} mi) · Ele: {ele:N0} m ({eleFt:N0} ft) · Pt #{pt.Index + 1}"
                : $"Profile Point: {distMi:F2} mi ({distKm:F2} km) · Ele: {eleFt:N0} ft ({ele:N0} m) · Pt #{pt.Index + 1}";
        }

        private TrackPointModel? FindClosestTrackPointByDistance(IList<TrackPointModel> points, double targetDist)
        {
            if (points == null || points.Count == 0) return null;
            int low = 0, high = points.Count - 1;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (points[mid].DistanceFromStart < targetDist)
                    low = mid + 1;
                else
                    high = mid;
            }
            int idx = Math.Clamp(low, 0, points.Count - 1);
            if (idx > 0)
            {
                double diffCur = Math.Abs(points[idx].DistanceFromStart - targetDist);
                double diffPrev = Math.Abs(points[idx - 1].DistanceFromStart - targetDist);
                if (diffPrev < diffCur) idx--;
            }
            return points[idx];
        }

        private void ChartContainer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var track = _viewModel?.ActiveTrack;
            if (track == null || track.Points.Count < 2 || _chartWidth <= 0 || _chartHeight <= 0) return;

            Point pos = e.GetPosition(ChartContainer);
            double clampedX = Math.Clamp(pos.X, 0, _chartWidth);
            double totalDist = track.TotalDistanceMeters;
            double targetDist = (clampedX / _chartWidth) * totalDist;

            var pt = FindClosestTrackPointByDistance(track.Points, targetDist);
            if (pt != null)
            {
                UpdateIndicatorForPoint(pt);
                _viewModel?.SelectProfilePoint(pt, zoomIfNeeded: true);
            }
        }

        private void ChartContainer_MouseMove(object sender, MouseEventArgs e)
        {
            var track = _viewModel?.ActiveTrack;
            if (track == null || track.Points.Count < 2 || _chartWidth <= 0 || _chartHeight <= 0) return;

            Point pos = e.GetPosition(ChartContainer);
            double clampedX = Math.Clamp(pos.X, 0, _chartWidth);
            double totalDist = track.TotalDistanceMeters;
            double hoverDist = (clampedX / _chartWidth) * totalDist;

            var pt = FindClosestTrackPointByDistance(track.Points, hoverDist);
            if (pt != null)
            {
                UpdateIndicatorForPoint(pt);
                _viewModel?.TriggerHoverScrub(pt.Latitude, pt.Longitude);
            }
        }

        private void ChartContainer_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_viewModel?.SelectedProfilePoint != null)
            {
                UpdateIndicatorForPoint(_viewModel.SelectedProfilePoint);
                _viewModel.TriggerHoverScrub(_viewModel.SelectedProfilePoint.Latitude, _viewModel.SelectedProfilePoint.Longitude);
            }
            else
            {
                HoverLine.Visibility = Visibility.Collapsed;
                HoverDot.Visibility = Visibility.Collapsed;
                _viewModel?.TriggerClearHoverScrub();

                var track = _viewModel?.ActiveTrack;
                if (track != null)
                {
                    bool isMetric = AppSettingsService.LoadUnitsIsMetric();
                    TxtHoverInfo.Text = isMetric
                        ? $"Total: {(track.TotalDistanceKm):F2} km · Min: {(track.MinElevationMeters):N0} m · Max: {(track.MaxElevationMeters):N0} m · +{(track.TotalClimbMeters):N0} m"
                        : $"Total: {(track.TotalDistanceMiles):F2} mi · Min: {(track.MinElevationFeet):N0} ft · Max: {(track.MaxElevationFeet):N0} ft · +{(track.TotalClimbFeet):N0} ft";
                }
            }
        }
    }
}
