using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using IranVPN.App.Theme;

namespace IranVPN.App.Controls;

/// <summary>
/// Paints PRISM's Obsidian / Porcelain window canvas with subtle static radial
/// ambient pools so floating glass chrome (sidebar, status bar) refracts depth
/// without GPU-heavy full-screen blur.
/// </summary>
public sealed class AmbientCanvasControl : Control
{
    public PrismPalette? Palette { get; set; }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var p = Palette;
        if (p == null)
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#07080B")), new Rect(0, 0, w, h));
            return;
        }

        ctx.FillRectangle(p.Canvas, new Rect(0, 0, w, h));
        if (p.IsMatte) return;

        // Top-left accent light pool (or top-right in RTL)
        var x1 = p.IsRtl ? 1.0 : 0.0;
        DrawRadialPool(ctx, w, h, x1, 0.0, 0.62, p.Ambient1);
        // Bottom-left cool cyan pool
        DrawRadialPool(ctx, w, h, p.IsRtl ? 0.96 : 0.04, 1.0, 0.48, p.Ambient2);
        // Subtle warm rose pool bottom-center
        DrawRadialPool(ctx, w, h, 0.55, 1.08, 0.42, p.Ambient3);
    }

    private static void DrawRadialPool(DrawingContext ctx, double w, double h, double fx, double fy, double radiusFactor, Color c)
    {
        if (c.A == 0) return;
        var r = Math.Max(w, h) * radiusFactor;
        var cx = w * fx;
        var cy = h * fy;
        var brush = new RadialGradientBrush
        {
            Center = new RelativePoint(cx, cy, RelativeUnit.Absolute),
            GradientOrigin = new RelativePoint(cx, cy, RelativeUnit.Absolute),
            RadiusX = new RelativeScalar(r, RelativeUnit.Absolute),
            RadiusY = new RelativeScalar(r, RelativeUnit.Absolute),
            GradientStops =
            {
                new GradientStop(c, 0),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.72)
            }
        };
        ctx.FillRectangle(brush, new Rect(0, 0, w, h));
    }
}

/// <summary>
/// Tactile PRISM-inspired Connect Orb: layered obsidian disc, specular outer rim,
/// soft status glow, crisp vector power glyph, and animated progress arc when connecting.
/// </summary>
public sealed class ConnectOrbControl : Control
{
    public PrismPalette Palette { get; set; } = new(true, false, "emerald", false);
    public string State { get; set; } = "disconnected"; // disconnected | connecting | connected | error | hold
    public double SpinnerAngle { get; set; }
    public bool IsHovered { get; set; }
    public bool IsPressed { get; set; }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 60) return;

        var cx = Bounds.Width / 2;
        var cy = Bounds.Height / 2;
        var p = Palette;

        var (ringColor, glowColor, innerTop, innerBot, iconColor) = State switch
        {
            "connected" => (
                p.SuccessColor,
                Color.FromArgb(p.IsMatte ? (byte)0 : (byte)90, p.SuccessColor.R, p.SuccessColor.G, p.SuccessColor.B),
                p.IsDark ? Color.Parse("#10291D") : Color.Parse("#E6F8EF"),
                p.IsDark ? Color.Parse("#0B1A13") : Color.Parse("#D0F1E1"),
                p.SuccessColor),
            "connecting" => (
                p.InfoColor,
                Color.FromArgb(p.IsMatte ? (byte)0 : (byte)85, p.InfoColor.R, p.InfoColor.G, p.InfoColor.B),
                p.IsDark ? Color.Parse("#0E2030") : Color.Parse("#E5F4FC"),
                p.IsDark ? Color.Parse("#091521") : Color.Parse("#CEEAF8"),
                p.InfoColor),
            "hold" or "error" => (
                p.DangerColor,
                Color.FromArgb(p.IsMatte ? (byte)0 : (byte)75, p.DangerColor.R, p.DangerColor.G, p.DangerColor.B),
                p.IsDark ? Color.Parse("#2B1215") : Color.Parse("#FDECEC"),
                p.IsDark ? Color.Parse("#1C0B0D") : Color.Parse("#F9DADA"),
                p.DangerColor),
            _ => (
                p.IsDark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(44, 16, 20, 40),
                Color.FromArgb(0, 0, 0, 0),
                p.IsDark ? Color.Parse("#1A1C26") : Color.Parse("#FFFFFF"),
                p.IsDark ? Color.Parse("#111218") : Color.Parse("#EEF0F5"),
                p.IsDark ? Color.Parse("#D8DCE8") : Color.Parse("#383C48"))
        };

        var scale = IsPressed ? 0.96 : (IsHovered ? 1.02 : 1.0);
        var outerR = size * 0.44 * scale;

        // Ambient radial halo
        if (glowColor.A > 0)
        {
            var haloR = size * 0.50;
            var halo = new RadialGradientBrush
            {
                Center = new RelativePoint(cx, cy, RelativeUnit.Absolute),
                GradientOrigin = new RelativePoint(cx, cy, RelativeUnit.Absolute),
                RadiusX = new RelativeScalar(haloR, RelativeUnit.Absolute),
                RadiusY = new RelativeScalar(haloR, RelativeUnit.Absolute),
                GradientStops =
                {
                    new GradientStop(glowColor, 0.55),
                    new GradientStop(Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), 1.0)
                }
            };
            ctx.DrawEllipse(halo, null, new Point(cx, cy), haloR, haloR);
        }

        // Outer glass socket ring
        var socketBrush = new SolidColorBrush(p.IsDark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(22, 16, 20, 40));
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(p.IsDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(20, 16, 20, 40)), 1.5),
            new Point(cx, cy), outerR + 10, outerR + 10);

        // Main tactile surface disc
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.2, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.8, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(innerTop, 0), new GradientStop(innerBot, 1) }
        };
        ctx.DrawEllipse(fill, new Pen(new SolidColorBrush(ringColor), State == "disconnected" ? 1.5 : 2.2),
            new Point(cx, cy), outerR, outerR);

        // Top specular rim highlight (signature liquid glass cue)
        var rimPen = new Pen(new SolidColorBrush(p.IsDark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(180, 255, 255, 255)), 1.2);
        DrawArc(ctx, cx, cy, outerR - 2.5, 200, 140, rimPen);

        // Rotating arc when connecting/verifying
        if (State == "connecting")
        {
            var arcPen = new Pen(new SolidColorBrush(p.InfoColor), 3.0, lineCap: PenLineCap.Round);
            DrawArc(ctx, cx, cy, outerR + 10, SpinnerAngle, 86, arcPen);
            var trailPen = new Pen(new SolidColorBrush(Color.FromArgb(65, p.AccentColor.R, p.AccentColor.G, p.AccentColor.B)), 2.0, lineCap: PenLineCap.Round);
            DrawArc(ctx, cx, cy, outerR + 10, SpinnerAngle + 180, 50, trailPen);
        }
        else if (State == "connected")
        {
            var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(110, p.SuccessColor.R, p.SuccessColor.G, p.SuccessColor.B)), 2.0, lineCap: PenLineCap.Round);
            ctx.DrawEllipse(null, ringPen, new Point(cx, cy), outerR + 10, outerR + 10);
        }

        // Vector Power icon
        var iconR = outerR * 0.30;
        var strokeW = Math.Max(2.8, size * 0.025);
        var powerPen = new Pen(new SolidColorBrush(iconColor), strokeW, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        DrawArc(ctx, cx, cy + iconR * 0.08, iconR, -52, 284, powerPen);
        ctx.DrawLine(powerPen, new Point(cx, cy - iconR * 1.12), new Point(cx, cy - iconR * 0.05));
    }

    private static void DrawArc(DrawingContext ctx, double cx, double cy, double r, double startDeg, double sweepDeg, Pen pen)
    {
        var steps = Math.Max(10, (int)(sweepDeg / 4));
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
