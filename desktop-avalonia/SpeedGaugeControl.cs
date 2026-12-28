using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN;

/// <summary>
/// Custom Liquid Glass semicircular speedometer arc driven strictly by real measured Mbps.
/// </summary>
public sealed class SpeedGaugeControl : Control
{
    private double _mbps;
    private string _stage = "IDLE";
    private bool _dark = true;

    public void UpdateValue(double mbps, string stage, bool isDark)
    {
        _mbps = Math.Max(0, mbps);
        _stage = stage;
        _dark = isDark;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 80 || h < 80) return;

        var cx = w / 2.0;
        var cy = h * 0.62;
        var r = Math.Min(w * 0.40, h * 0.50);

        var trackColor = _dark ? Color.FromArgb(65, 255, 255, 255) : Color.FromArgb(40, 20, 20, 30);
        var trackPen = new Pen(new SolidColorBrush(trackColor), 16, lineCap: PenLineCap.Round);
        DrawArc(ctx, cx, cy, r, 150, 240, trackPen);

        // Non-linear scale up to 500 Mbps for smooth visual response on both slow & fast links
        var maxScale = 250.0;
        var frac = Math.Clamp(Math.Log10(1 + _mbps * 9.0 / maxScale) / Math.Log10(10), 0, 1);
        if (_mbps > maxScale) frac = 1;

        var accent = _stage switch
        {
            "UPLOADING" => Color.Parse("#7C4DFF"),
            "DOWNLOADING" => Color.Parse("#3186FF"),
            "COMPLETED" => Color.Parse("#00D26A"),
            "ERROR" => Color.Parse("#FC413D"),
            _ => Color.Parse("#3186FF")
        };

        if (frac > 0.005)
        {
            var valPen = new Pen(new SolidColorBrush(accent), 16, lineCap: PenLineCap.Round);
            DrawArc(ctx, cx, cy, r, 150, 240 * frac, valPen);
        }

        // Speed text
        IBrush fg = _dark ? Brushes.White : new SolidColorBrush(Color.Parse("#111118"));
        IBrush muted = _dark ? new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)) : new SolidColorBrush(Color.FromArgb(170, 30, 30, 45));

        var speedText = new FormattedText(
            _mbps >= 100 ? $"{_mbps:0}" : $"{_mbps:0.0}",
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.Bold),
            Math.Max(28, r * 0.44),
            fg);
        ctx.DrawText(speedText, new Point(cx - speedText.Width / 2, cy - speedText.Height * 0.86));

        var unitText = new FormattedText(
            "Mbps",
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.SemiBold),
            13,
            muted);
        ctx.DrawText(unitText, new Point(cx - unitText.Width / 2, cy + 4));

        var stageText = new FormattedText(
            _stage,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.SemiBold),
            11,
            new SolidColorBrush(accent));
        ctx.DrawText(stageText, new Point(cx - stageText.Width / 2, cy + 26));
    }

    private static void DrawArc(DrawingContext ctx, double cx, double cy, double r, double startDeg, double sweepDeg, IPen pen)
    {
        var rad1 = startDeg * Math.PI / 180.0;
        var rad2 = (startDeg + sweepDeg) * Math.PI / 180.0;
        var p1 = new Point(cx + r * Math.Cos(rad1), cy + r * Math.Sin(rad1));
        var p2 = new Point(cx + r * Math.Cos(rad2), cy + r * Math.Sin(rad2));
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(p1, isFilled: false);
            g.ArcTo(p2, new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);
    }
}
