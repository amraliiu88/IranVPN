using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN.App.Controls;

public sealed class SpeedGaugeControl : Control
{
    private double _mbps;
    private string _caption = "Mbps";

    public double Mbps
    {
        get => _mbps;
        set { _mbps = Math.Max(0, value); InvalidateVisual(); }
    }

    public string Caption
    {
        get => _caption;
        set { _caption = value; InvalidateVisual(); }
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 40) return;

        var cx = Bounds.Width / 2;
        var cy = Bounds.Height / 2;
        var r = size * 0.41;

        var bgPen = new Pen(new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)), 12, lineCap: PenLineCap.Round);
        DrawArc(ctx, cx, cy, r, 135, 270, bgPen);

        var norm = Math.Clamp(Math.Log10(1 + _mbps) / Math.Log10(1001), 0, 1); // 0..1000 Mbps log scale
        var grad = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#22C55E"), 0),
                new GradientStop(Color.Parse("#3B82F6"), 0.55),
                new GradientStop(Color.Parse("#EF4444"), 1)
            }
        };
        if (norm > 0.01)
            DrawArc(ctx, cx, cy, r, 135, 270 * norm, new Pen(grad, 12, lineCap: PenLineCap.Round));

        var ftVal = new FormattedText(
            _mbps >= 100 ? $"{_mbps:0}" : $"{_mbps:0.0}",
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.Bold),
            size * 0.17,
            Brushes.White);
        ctx.DrawText(ftVal, new Point(cx - ftVal.Width / 2, cy - ftVal.Height / 2 - size * 0.03));

        var ftCap = new FormattedText(
            _caption,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.SemiBold),
            size * 0.075,
            new SolidColorBrush(Color.Parse("#94A3B8")));
        ctx.DrawText(ftCap, new Point(cx - ftCap.Width / 2, cy + size * 0.09));
    }

    private static void DrawArc(DrawingContext ctx, double cx, double cy, double r, double startDeg, double sweepDeg, Pen pen)
    {
        if (sweepDeg <= 0.5) return;
        var steps = Math.Max(8, (int)(sweepDeg / 4));
        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            for (var i = 0; i <= steps; i++)
            {
                var rad = (startDeg + sweepDeg * i / steps) * Math.PI / 180.0;
                var pt = new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
                if (i == 0) gc.BeginFigure(pt, false);
                else gc.LineTo(pt);
            }
        }
        ctx.DrawGeometry(null, pen, geo);
    }
}
