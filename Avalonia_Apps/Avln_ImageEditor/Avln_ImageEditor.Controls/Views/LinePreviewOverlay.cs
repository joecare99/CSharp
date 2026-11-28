using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Avln_ImageEditor.Controls.Views;

/// <summary>Draws a non-interactive position guide, not a pixel-accurate stroke.</summary>
public sealed class LinePreviewOverlay : Control
{
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<LinePreviewOverlay, double>(nameof(Zoom), 1);

    static LinePreviewOverlay() => AffectsRender<LinePreviewOverlay>(ZoomProperty);

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public Point Start { get; private set; }
    public Point End { get; private set; }
    public bool HasPreview { get; private set; }
    public bool IsRectangle { get; private set; }
    public bool IsEllipse { get; private set; }

    internal void SetPreview(Point start, Point end, PixelSize imageSize, bool rectangle = false, bool ellipse = false)
    {
        Start = new Point(Math.Floor(start.X) + .5, Math.Floor(start.Y) + .5);
        var target = new Point(Math.Floor(end.X) + .5, Math.Floor(end.Y) + .5);
        IsRectangle = rectangle;
        IsEllipse = ellipse;
        if (rectangle)
        {
            End = target;
            HasPreview = true;
            InvalidateVisual();
            return;
        }
        double dx = target.X - Start.X, dy = target.Y - Start.Y, fraction = 1;
        if (dx > 0) fraction = Math.Min(fraction, (imageSize.Width - Start.X) / dx);
        else if (dx < 0) fraction = Math.Min(fraction, -Start.X / dx);
        if (dy > 0) fraction = Math.Min(fraction, (imageSize.Height - Start.Y) / dy);
        else if (dy < 0) fraction = Math.Min(fraction, -Start.Y / dy);
        End = new Point(Start.X + fraction * dx, Start.Y + fraction * dy);
        HasPreview = true;
        InvalidateVisual();
    }

    internal void ClearPreview()
    {
        if (!HasPreview) return;
        HasPreview = false;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!HasPreview || !double.IsFinite(Zoom) || Zoom <= 0) return;
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            var outer = new Pen(Brushes.Black, 4 / Zoom);
            var inner = new Pen(Brushes.Yellow, 2 / Zoom);
            if (IsEllipse)
            {
                double left = Math.Min(Start.X, End.X), right = Math.Max(Start.X, End.X);
                double top = Math.Min(Start.Y, End.Y), bottom = Math.Max(Start.Y, End.Y);
                if (left == right || top == bottom)
                {
                    var a = new Point(Math.Clamp(Start.X, 0, Bounds.Width), Math.Clamp(Start.Y, 0, Bounds.Height));
                    var b = new Point(Math.Clamp(End.X, 0, Bounds.Width), Math.Clamp(End.Y, 0, Bounds.Height));
                    context.DrawLine(outer, a, b);
                    context.DrawLine(inner, a, b);
                }
                else if (right - left <= 100000 && bottom - top <= 100000)
                {
                    var center = new Point((left + right) / 2, (top + bottom) / 2);
                    context.DrawEllipse(null, outer, center, (right - left) / 2, (bottom - top) / 2);
                    context.DrawEllipse(null, inner, center, (right - left) / 2, (bottom - top) / 2);
                }
                else
                {
                    var geometry = CreateBoundedEllipse(left, top, right, bottom);
                    context.DrawGeometry(null, outer, geometry);
                    context.DrawGeometry(null, inner, geometry);
                }
            }
            else if (IsRectangle)
            {
                double left = Math.Min(Start.X, End.X), right = Math.Max(Start.X, End.X);
                double top = Math.Min(Start.Y, End.Y), bottom = Math.Max(Start.Y, End.Y);
                void Edge(Point a, Point b)
                {
                    context.DrawLine(outer, a, b);
                    context.DrawLine(inner, a, b);
                }
                double margin = 2 / Zoom;
                double x0 = Math.Clamp(left, -margin, Bounds.Width + margin), x1 = Math.Clamp(right, -margin, Bounds.Width + margin);
                double y0 = Math.Clamp(top, -margin, Bounds.Height + margin), y1 = Math.Clamp(bottom, -margin, Bounds.Height + margin);
                if (top >= -margin && top <= Bounds.Height + margin) Edge(new Point(x0, top), new Point(x1, top));
                if (bottom != top && bottom >= -margin && bottom <= Bounds.Height + margin) Edge(new Point(x0, bottom), new Point(x1, bottom));
                if (left >= -margin && left <= Bounds.Width + margin) Edge(new Point(left, y0), new Point(left, y1));
                if (right != left && right >= -margin && right <= Bounds.Width + margin) Edge(new Point(right, y0), new Point(right, y1));
            }
            else
            {
                context.DrawLine(outer, Start, End);
                context.DrawLine(inner, Start, End);
            }
            context.DrawEllipse(Brushes.Black, null, Start, 3 / Zoom, 3 / Zoom);
            context.DrawEllipse(Brushes.Yellow, null, Start, 1.5 / Zoom, 1.5 / Zoom);
        }
    }

    private StreamGeometry CreateBoundedEllipse(double left, double top, double right, double bottom)
    {
        double cx = (left + right) / 2, cy = (top + bottom) / 2;
        double rx = (right - left) / 2, ry = (bottom - top) / 2;
        double margin = 4 / Zoom;
        double minX = -margin, maxX = Bounds.Width + margin;
        double minY = -margin, maxY = Bounds.Height + margin;
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        void Segment(Point a, Point b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, first = 0, last = 1;
            bool Clip(double p, double q)
            {
                if (p == 0) return q >= 0;
                double t = q / p;
                if (p < 0) first = Math.Max(first, t);
                else last = Math.Min(last, t);
                return first <= last;
            }
            if (!Clip(-dx, a.X - minX) || !Clip(dx, maxX - a.X) ||
                !Clip(-dy, a.Y - minY) || !Clip(dy, maxY - a.Y)) return;
            path.BeginFigure(new Point(a.X + first * dx, a.Y + first * dy), false);
            path.LineTo(new Point(a.X + last * dx, a.Y + last * dy));
            path.EndFigure(false);
        }
        void Sample(bool horizontal)
        {
            double low = Math.Max(horizontal ? left : top, horizontal ? minX : minY);
            double high = Math.Min(horizontal ? right : bottom, horizontal ? maxX : maxY);
            if (high <= low) return;
            int count = (int)Math.Clamp(Math.Ceiling((high - low) * Zoom), 1, 2048);
            Point Evaluate(double value, int sign)
            {
                double unit = horizontal ? (value - cx) / rx : (value - cy) / ry;
                double offset = Math.Sqrt(Math.Max(0, 1 - unit * unit));
                return horizontal ? new Point(value, cy + sign * ry * offset) :
                    new Point(cx + sign * rx * offset, value);
            }
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var previous = Evaluate(low, sign);
                for (int i = 1; i <= count; i++)
                {
                    var next = Evaluate(low + (high - low) * i / count, sign);
                    Segment(previous, next);
                    previous = next;
                }
            }
        }
        Sample(true);
        Sample(false);
        return geometry;
    }
}
