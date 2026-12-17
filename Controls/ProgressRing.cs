/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace CrimsonX.Controls
{
    public class ProgressRing : Control
    {
        public static readonly StyledProperty<double> ValueProperty =
            AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));

        public static readonly StyledProperty<IBrush?> RingBrushProperty =
            AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(RingBrush));

        public static readonly StyledProperty<IBrush?> TrackBrushProperty =
            AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(TrackBrush));

        public static readonly StyledProperty<double> ThicknessProperty =
            AvaloniaProperty.Register<ProgressRing, double>(nameof(Thickness), 2d);

        public static readonly StyledProperty<double> CornerRadiusProperty =
            AvaloniaProperty.Register<ProgressRing, double>(nameof(CornerRadius));

        static ProgressRing()
        {
            AffectsRender<ProgressRing>(ValueProperty, RingBrushProperty, TrackBrushProperty, ThicknessProperty, CornerRadiusProperty);
        }

        public double Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public IBrush? RingBrush
        {
            get => GetValue(RingBrushProperty);
            set => SetValue(RingBrushProperty, value);
        }

        public IBrush? TrackBrush
        {
            get => GetValue(TrackBrushProperty);
            set => SetValue(TrackBrushProperty, value);
        }

        public double Thickness
        {
            get => GetValue(ThicknessProperty);
            set => SetValue(ThicknessProperty, value);
        }

        public double CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }

        public override void Render(DrawingContext context)
        {
            double width = Bounds.Width, height = Bounds.Height;
            if (width <= 2 || height <= 2) return;
            double thickness = Math.Max(1, Thickness);
            double value = Math.Clamp(Value, 0, 1);
            double corner = CornerRadius;
            if (corner > 0.5)
            {
                RenderRounded(context, width, height, thickness, value, corner);
                return;
            }
            double radius = Math.Max(0, (Math.Min(width, height) - thickness) / 2);
            if (radius <= 0.5) return;
            var centre = new Point(width / 2, height / 2);
            if (value >= 0.999 && RingBrush != null)
            {
                context.DrawEllipse(null, new Pen(RingBrush, thickness), centre, radius, radius);
                return;
            }
            if (TrackBrush != null)
                context.DrawEllipse(null, new Pen(TrackBrush, thickness), centre, radius, radius);
            var arc = BuildArc(value, new Size(width, height), thickness);
            if (arc != null && RingBrush != null)
                context.DrawGeometry(null, new Pen(RingBrush, thickness, lineCap: PenLineCap.Round), arc);
        }

        private void RenderRounded(DrawingContext context, double width, double height, double thickness, double value, double corner)
        {
            double half = thickness / 2;
            double rectWidth = width - thickness;
            double rectHeight = height - thickness;
            if (rectWidth <= 0.5 || rectHeight <= 0.5) return;
            double radius = Math.Clamp(corner - half, 0, Math.Min(rectWidth, rectHeight) / 2);
            var rect = new Rect(half, half, rectWidth, rectHeight);
            if (value >= 0.999 && RingBrush != null)
            {
                context.DrawRectangle(null, new Pen(RingBrush, thickness), rect, radius, radius);
                return;
            }
            if (TrackBrush != null)
                context.DrawRectangle(null, new Pen(TrackBrush, thickness), rect, radius, radius);
            if (RingBrush == null) return;
            var path = BuildRoundedArc(value, new Size(width, height), thickness, corner);
            if (path != null)
                context.DrawGeometry(null, new Pen(RingBrush, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), path);
        }

        public static StreamGeometry? BuildRoundedArc(double value, Size size, double thickness, double cornerRadius)
        {
            double fraction = Math.Clamp(value, 0, 1);
            if (fraction <= 0) return null;
            double line = Math.Max(1, thickness);
            double width = size.Width, height = size.Height;
            double rectWidth = width - line, rectHeight = height - line;
            if (rectWidth <= 0.5 || rectHeight <= 0.5) return null;
            double half = line / 2;
            double radius = Math.Clamp(cornerRadius - half, 0, Math.Min(rectWidth, rectHeight) / 2);
            double left = half, top = half, right = width - half, bottom = height - half;
            double topLeft = Math.Max(0, width / 2 - (left + radius));
            double topRight = Math.Max(0, (right - radius) - width / 2);
            double side = Math.Max(0, rectHeight - 2 * radius);
            double bottomSide = Math.Max(0, rectWidth - 2 * radius);
            double quarter = Math.PI * radius / 2;
            double total = topLeft + topRight + 2 * side + bottomSide + 4 * quarter;
            if (total <= 0) return null;
            double remaining = fraction * total;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                var current = new Point(width / 2, top);
                context.BeginFigure(current, false);
                remaining = LineStep(context, ref current, remaining, new Point(right - radius, top));
                remaining = ArcStep(context, ref current, remaining, new Point(right - radius, top + radius), radius, -90);
                remaining = LineStep(context, ref current, remaining, new Point(right, bottom - radius));
                remaining = ArcStep(context, ref current, remaining, new Point(right - radius, bottom - radius), radius, 0);
                remaining = LineStep(context, ref current, remaining, new Point(left + radius, bottom));
                remaining = ArcStep(context, ref current, remaining, new Point(left + radius, bottom - radius), radius, 90);
                remaining = LineStep(context, ref current, remaining, new Point(left, top + radius));
                remaining = ArcStep(context, ref current, remaining, new Point(left + radius, top + radius), radius, 180);
                LineStep(context, ref current, remaining, new Point(width / 2, top));
                context.EndFigure(false);
            }
            return geometry;
        }

        public static (Point Start, Point End, double Sweep, bool IsLargeArc, double Radius)? ArcGeometry(
            double value, Size size, double thickness)
        {
            double fraction = Math.Clamp(value, 0, 1);
            if (fraction <= 0) return null;
            double line = Math.Max(1, thickness);
            double radius = Math.Max(0, (Math.Min(size.Width, size.Height) - line) / 2);
            if (radius <= 0.5) return null;
            var centre = new Point(size.Width / 2, size.Height / 2);
            double sweep = fraction * 360;
            return (PointOnRing(centre, radius, -90),
                    PointOnRing(centre, radius, sweep - 90),
                    sweep,
                    sweep > 180,
                    radius);
        }

        public static StreamGeometry? BuildArc(double value, Size size, double thickness)
        {
            var arc = ArcGeometry(value, size, thickness);
            if (arc == null) return null;
            var (start, end, sweep, isLargeArc, radius) = arc.Value;
            var top = new Point(size.Width / 2, size.Height / 2 - radius);
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                if (sweep >= 359.9)
                {
                    var bottom = new Point(top.X, top.Y + radius * 2);
                    context.BeginFigure(top, false);
                    context.ArcTo(bottom, new Size(radius, radius), 0, false, SweepDirection.Clockwise);
                    context.ArcTo(top, new Size(radius, radius), 0, false, SweepDirection.Clockwise);
                    context.EndFigure(false);
                    return geometry;
                }
                context.BeginFigure(start, false);
                context.ArcTo(end, new Size(radius, radius), 0, isLargeArc, SweepDirection.Clockwise);
                context.EndFigure(false);
            }
            return geometry;
        }

        private static double LineStep(StreamGeometryContext context, ref Point current, double remaining, Point end)
        {
            if (remaining <= 0) return 0;
            double dx = end.X - current.X, dy = end.Y - current.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length <= 0) return remaining;
            if (remaining >= length)
            {
                context.LineTo(end);
                current = end;
                return remaining - length;
            }
            double t = remaining / length;
            current = new Point(current.X + dx * t, current.Y + dy * t);
            context.LineTo(current);
            return 0;
        }

        private static double ArcStep(StreamGeometryContext context, ref Point current, double remaining, Point centre, double radius, double startDegrees)
        {
            if (remaining <= 0) return 0;
            double arcLength = Math.PI * radius / 2;
            if (arcLength <= 0) return remaining;
            double sweep = remaining >= arcLength ? 90 : 90 * (remaining / arcLength);
            double radians = (startDegrees + sweep) * Math.PI / 180.0;
            current = new Point(centre.X + radius * Math.Cos(radians), centre.Y + radius * Math.Sin(radians));
            context.ArcTo(current, new Size(radius, radius), 0, false, SweepDirection.Clockwise);
            return remaining >= arcLength ? remaining - arcLength : 0;
        }

        private static Point PointOnRing(Point centre, double radius, double degrees)
        {
            double radians = degrees * Math.PI / 180;
            return new Point(centre.X + radius * Math.Cos(radians), centre.Y + radius * Math.Sin(radians));
        }
    }
}
