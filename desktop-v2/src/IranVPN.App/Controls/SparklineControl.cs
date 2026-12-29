using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN.App.Controls;

/// <summary>
/// PRISM-inspired live throughput curve with soft gradient area fill, crisp stroke,
/// and glowing endpoint marker dot. Theme- and accent-aware.
/// </summary>
public sealed class SparklineControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> PrimarySeriesProperty =
        AvaloniaProperty.Register<SparklineControl, IReadOnlyList<double>?>(nameof(PrimarySeries));

    public static readonly StyledProperty<IReadOnlyList<double>?> SecondarySeriesProperty =
        AvaloniaProperty.Register<SparklineControl, IReadOnlyList<double>?>(nameof(SecondarySeries));

    public IReadOnlyList<double>? PrimarySeries
    {
        get => GetValue(PrimarySeriesProperty);
        set => SetValue(PrimarySeriesProperty, value);
    }

    public IReadOnlyList<double>? SecondarySeries
    {
        get => GetValue(SecondarySeriesProperty);
        set => SetValue(SecondarySeriesProperty, value);
    }

    public Color PrimaryColor { get; set; } = Color.Parse("#46D99C");
    public Color SecondaryColor { get; set; } = Color.Parse("#5CC8F0");
    public bool IsDark { get; set; } = true;
    public bool Compact { get; set; }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 8 || h <= 8) return;

        var primary = PrimarySeries ?? [];
        var secondary = SecondarySeries ?? [];
        var max = Math.Max(10d, primary.Concat(secondary).DefaultIfEmpty(10d).Max() * 1.18);

        var gridColor = IsDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(20, 16, 20, 40);
        var gridPen = new Pen(new SolidColorBrush(gridColor), 1);
        context.DrawLine(gridPen, new Point(0, h - 2), new Point(w, h - 2));
        if (!Compact)
            context.DrawLine(gridPen, new Point(0, h * 0.5), new Point(w, h * 0.5));

        if (secondary.Count >= 2)
            DrawSeries(context, secondary, max, w, h, SecondaryColor, 1.4, fillArea: false, dot: false);

        if (primary.Count >= 2)
            DrawSeries(context, primary, max, w, h, PrimaryColor, Compact ? 1.8 : 2.0, fillArea: true, dot: true);
        else
        {
            // Calm flat baseline curve when idle (exact PRISM feel)
            var idleLine = new Pen(new SolidColorBrush(Color.FromArgb(75, PrimaryColor.R, PrimaryColor.G, PrimaryColor.B)), 1.5, lineCap: PenLineCap.Round);
            context.DrawLine(idleLine, new Point(0, h - 3), new Point(w, h - 3));
        }
    }

    private static void DrawSeries(DrawingContext ctx, IReadOnlyList<double> series, double max, double w, double h, Color color, double thickness, bool fillArea, bool dot)
    {
        var pts = new Point[series.Count];
        for (var i = 0; i < series.Count; i++)
        {
            var x = (w - 4) * i / Math.Max(1, series.Count - 1);
            var y = h - 4 - (Math.Clamp(series[i] / max, 0, 1) * (h - 10));
            pts[i] = new Point(x, y);
        }

        var lineGeo = new StreamGeometry();
        using (var gc = lineGeo.Open())
        {
            gc.BeginFigure(pts[0], false);
            for (var i = 1; i < pts.Length; i++) gc.LineTo(pts[i]);
        }

        if (fillArea)
        {
            var areaGeo = new StreamGeometry();
            using (var gc = areaGeo.Open())
            {
                gc.BeginFigure(new Point(pts[0].X, h - 2), true);
                foreach (var pt in pts) gc.LineTo(pt);
                gc.LineTo(new Point(pts[^1].X, h - 2));
                gc.EndFigure(true);
            }
            var areaBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(78, color.R, color.G, color.B), 0),
                    new GradientStop(Color.FromArgb(4, color.R, color.G, color.B), 1)
                }
            };
            ctx.DrawGeometry(areaBrush, null, areaGeo);
        }

        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(color), thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), lineGeo);

        if (dot)
        {
            var last = pts[^1];
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(65, color.R, color.G, color.B)), null, last, 6, 6);
            ctx.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.2), last, 3.0, 3.0);
        }
    }
}
