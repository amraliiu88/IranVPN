using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace IranVPN;

public sealed class SparklineControl : Control
{
    private List<long> _rx = [];
    private List<long> _tx = [];

    public void UpdateSeries(IReadOnlyList<long> rx, IReadOnlyList<long> tx)
    {
        _rx = [.. rx];
        _tx = [.. tx];
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 20) return;

        var maxVal = Math.Max(1024L, _rx.Concat(_tx).DefaultIfEmpty(0).Max());
        DrawLine(ctx, _rx, maxVal, w, h, Color.Parse("#3186FF"), Color.FromArgb(45, 49, 134, 255));
        DrawLine(ctx, _tx, maxVal, w, h, Color.Parse("#00D26A"), Color.FromArgb(30, 0, 210, 106));
    }

    private static void DrawLine(DrawingContext ctx, List<long> data, long maxVal, double w, double h, Color stroke, Color fill)
    {
        if (data.Count < 2)
        {
            var penIdle = new Pen(new SolidColorBrush(Color.FromArgb(40, stroke.R, stroke.G, stroke.B)), 1.5);
            ctx.DrawLine(penIdle, new Point(0, h - 3), new Point(w, h - 3));
            return;
        }
        var geo = new StreamGeometry();
        var fillGeo = new StreamGeometry();
        var step = w / Math.Max(1, data.Count - 1);
        using (var g = geo.Open())
        using (var fg = fillGeo.Open())
        {
            for (int i = 0; i < data.Count; i++)
            {
                var x = i * step;
                var y = h - 4 - (Math.Clamp((double)data[i] / maxVal, 0, 1) * (h - 8));
                var pt = new Point(x, y);
                if (i == 0) { g.BeginFigure(pt, false); fg.BeginFigure(new Point(0, h), true); fg.LineTo(pt); }
                else { g.LineTo(pt); fg.LineTo(pt); }
            }
            fg.LineTo(new Point((data.Count - 1) * step, h));
            fg.EndFigure(true);
            g.EndFigure(false);
        }
        ctx.DrawGeometry(new SolidColorBrush(fill), null, fillGeo);
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(stroke), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geo);
    }
}
