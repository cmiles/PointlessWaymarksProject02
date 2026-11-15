using System;
using System.Windows;
using System.Windows.Controls;

namespace PointedHorizons.Controls;

public class WrapPanel : Panel
{
    public static readonly DependencyProperty OrientationProperty =
        DependencyProperty.Register(
            nameof(Orientation),
            typeof(Orientation),
            typeof(WrapPanel),
            new PropertyMetadata(Orientation.Horizontal, OnOrientationChanged));

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    private static void OnOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs _)
    {
        if (d is not WrapPanel panel) return;
        panel.InvalidateMeasure();
        panel.InvalidateArrange();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var curLineSize = new Size();
        var panelSize = new Size();
        var isHorizontal = Orientation == Orientation.Horizontal;

        var childAvailableSize = new Size(
            availableSize.Width,
            availableSize.Height);

        foreach (var child in Children)
        {
            if (child == null || child.Visibility == Visibility.Collapsed)
                continue;

            child.Measure(childAvailableSize);
            var sz = child.DesiredSize;

            if (isHorizontal)
            {
                if (curLineSize.Width + sz.Width > availableSize.Width && curLineSize.Width > 0)
                {
                    panelSize.Width = Math.Max(curLineSize.Width, panelSize.Width);
                    panelSize.Height += curLineSize.Height;
                    curLineSize = sz;
                }
                else
                {
                    curLineSize.Width += sz.Width;
                    curLineSize.Height = Math.Max(curLineSize.Height, sz.Height);
                }
            }
            else
            {
                if (curLineSize.Height + sz.Height > availableSize.Height && curLineSize.Height > 0)
                {
                    panelSize.Height = Math.Max(curLineSize.Height, panelSize.Height);
                    panelSize.Width += curLineSize.Width;
                    curLineSize = sz;
                }
                else
                {
                    curLineSize.Height += sz.Height;
                    curLineSize.Width = Math.Max(curLineSize.Width, sz.Width);
                }
            }
        }

        if (isHorizontal)
        {
            panelSize.Width = Math.Max(curLineSize.Width, panelSize.Width);
            panelSize.Height += curLineSize.Height;
        }
        else
        {
            panelSize.Height = Math.Max(curLineSize.Height, panelSize.Height);
            panelSize.Width += curLineSize.Width;
        }

        return panelSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var firstInLine = 0;
        var curLineSize = new Size();
        var accumulatedV = 0.0;
        var isHorizontal = Orientation == Orientation.Horizontal;

        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child == null || child.Visibility == Visibility.Collapsed)
                continue;

            var sz = child.DesiredSize;

            if (isHorizontal)
            {
                if (curLineSize.Width + sz.Width > finalSize.Width && curLineSize.Width > 0)
                {
                    ArrangeLine(accumulatedV, curLineSize.Height, firstInLine, i, isHorizontal);
                    accumulatedV += curLineSize.Height;
                    curLineSize = sz;
                    firstInLine = i;
                }
                else
                {
                    curLineSize.Width += sz.Width;
                    curLineSize.Height = Math.Max(curLineSize.Height, sz.Height);
                }
            }
            else
            {
                if (curLineSize.Height + sz.Height > finalSize.Height && curLineSize.Height > 0)
                {
                    ArrangeLine(accumulatedV, curLineSize.Width, firstInLine, i, isHorizontal);
                    accumulatedV += curLineSize.Width;
                    curLineSize = sz;
                    firstInLine = i;
                }
                else
                {
                    curLineSize.Height += sz.Height;
                    curLineSize.Width = Math.Max(curLineSize.Width, sz.Width);
                }
            }
        }

        if (firstInLine < Children.Count)
        {
            ArrangeLine(accumulatedV, isHorizontal ? curLineSize.Height : curLineSize.Width, firstInLine,
                Children.Count, isHorizontal);
        }

        return finalSize;
    }

    private void ArrangeLine(double v, double lineV, int start, int end, bool isHorizontal)
    {
        var u = 0.0;
        for (var i = start; i < end; i++)
        {
            var child = Children[i];
            if (child == null || child.Visibility == Visibility.Collapsed)
                continue;

            var sz = child.DesiredSize;
            if (isHorizontal)
            {
                var y = v;
                var h = sz.Height;
                if (child is FrameworkElement fe)
                {
                    switch (fe.VerticalAlignment)
                    {
                        case VerticalAlignment.Center:
                            y = v + Math.Max(0.0, (lineV - sz.Height) / 2.0);
                            break;
                        case VerticalAlignment.Bottom:
                            y = v + Math.Max(0.0, lineV - sz.Height);
                            break;
                        case VerticalAlignment.Stretch:
                            h = Math.Max(sz.Height, lineV);
                            break;
                    }
                }

                child.Arrange(new Rect(u, y, sz.Width, h));
                u += sz.Width;
            }
            else
            {
                var x = v;
                var w = sz.Width;
                if (child is FrameworkElement fe)
                {
                    switch (fe.HorizontalAlignment)
                    {
                        case HorizontalAlignment.Center:
                            x = v + Math.Max(0.0, (lineV - sz.Width) / 2.0);
                            break;
                        case HorizontalAlignment.Right:
                            x = v + Math.Max(0.0, lineV - sz.Width);
                            break;
                        case HorizontalAlignment.Stretch:
                            w = Math.Max(sz.Width, lineV);
                            break;
                    }
                }

                child.Arrange(new Rect(x, u, w, sz.Height));
                u += sz.Height;
            }
        }
    }
}