using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN.App.Controls;

/// <summary>
/// PRISM-inspired radial speed gauge with accent gradient arc, subtle tick marks,
/// crisp tabular readout, and full Light/Dark theme awareness.
/// </summary>
public sealed class SpeedGaugeControl : Control
{
    private double _mbps;
    private string _caption = "Mbps";

    public Color AccentStart { get; set; } = Color.Parse("#2FC489");
    public Color AccentEnd { get; set; } = Color.Parse("#2FCBE6");
    public bool IsDark { get; set; } = true;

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

        var trackColor = IsDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(24, 16, 20, 40);
        var bgPen = new Pen(new SolidColorBrush(trackColor), 10, lineCap: PenLineCap.Round);
        DrawArc(ctx, cx, cy, r, 135, 270, bgPen);

        // Subtle outer degree ticks
        var tickColor = IsDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(36, 16, 20, 40);
        var tickPen = new Pen(new SolidColorBrush(tickColor), 1.2, lineCap: PenLineCap.Round);
        for (var i = 0; i <= 12; i++)
        {
            var deg = 135 + 270.0 * i / 12.0;
            var rad = deg * Math.PI / 180.0;
            var r0 = r + 12;
            var r1 = r + (i % 3 == 0 ? 19 : 15);
            ctx.DrawLine(tickPen,
                new Point(cx + r0 * Math.Cos(rad), cy + r0 * Math.Sin(rad)),
                new Point(cx + r1 * Math.Cos(rad), cy + r1 * Math.Sin(rad)));
        }

        var norm = Math.Clamp(Math.Log10(1 + _mbps) / Math.Log10(1001), 0, 1); // 0..1000 Mbps log scale
        if (norm > 0.008)
        {
            var grad = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(AccentStart, 0),
                    new GradientStop(AccentEnd, 0.72),
                    new GradientStop(Color.Parse("#F2C14E"), 1)
                }
            };
            var sweep = 270 * norm;
            DrawArc(ctx, cx, cy, r, 135, sweep, new Pen(new SolidColorBrush(Color.FromArgb(46, AccentStart.R, AccentStart.G, AccentStart.B)), 18, lineCap: PenLineCap.Round));
            DrawArc(ctx, cx, cy, r, 135, sweep, new Pen(grad, 10, lineCap: PenLineCap.Round));
        }

        var textColor = IsDark ? Color.Parse("#ECEEF4") : Color.Parse("#111318");
        var subColor = IsDark ? Color.Parse("#888DA1") : Color.Parse("#5E6373");
        var ff = new FontFamily("avares://IranVPN/Assets/Fonts#Inter");

        var ftVal = new FormattedText(
            _mbps >= 100 ? $"{_mbps:0}" : $"{_mbps:0.0}",
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(ff, FontStyle.Normal, FontWeight.SemiBold),
            size * 0.19,
            new SolidColorBrush(textColor));
        ctx.DrawText(ftVal, new Point(cx - ftVal.Width / 2, cy - ftVal.Height / 2 - size * 0.03));

        var ftCap = new FormattedText(
            _caption,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(ff, FontStyle.Normal, FontWeight.Medium),
            size * 0.070,
            new SolidColorBrush(subColor));
        ctx.DrawText(ftCap, new Point(cx - ftCap.Width / 2, cy + size * 0.105));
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
