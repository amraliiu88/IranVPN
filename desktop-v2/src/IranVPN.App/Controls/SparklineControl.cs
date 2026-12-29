using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN.App.Controls;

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

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 8 || h <= 8) return;

        var primary = PrimarySeries ?? [];
        var secondary = SecondarySeries ?? [];
        var max = Math.Max(10d, primary.Concat(secondary).DefaultIfEmpty(10d).Max() * 1.15);

        // Subtle baseline grid
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
        context.DrawLine(gridPen, new Point(0, h - 2), new Point(w, h - 2));
        context.DrawLine(gridPen, new Point(0, h / 2), new Point(w, h / 2));

        DrawLine(context, secondary, max, w, h, Color.FromArgb(200, 56, 189, 248), 1.6);
        DrawLine(context, primary, max, w, h, Color.FromArgb(235, 34, 197, 94), 2.1);
    }

    private static void DrawLine(DrawingContext ctx, IReadOnlyList<double> series, double max, double w, double h, Color color, double thickness)
    {
        if (series.Count < 2) return;
        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            for (var i = 0; i < series.Count; i++)
            {
                var x = w * i / Math.Max(1, series.Count - 1);
                var y = h - 4 - (Math.Clamp(series[i] / max, 0, 1) * (h - 8));
                var pt = new Point(x, y);
                if (i == 0) gc.BeginFigure(pt, false);
                else gc.LineTo(pt);
            }
        }
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(color), thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geo);
    }
}
