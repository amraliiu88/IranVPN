using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace IranVPN.App.Theme;

/// <summary>
/// Clean 24x24 stroke iconography (1.75px stroke, round caps/joins) matching
/// PRISM's visual grammar — replaces raw Unicode emojis across the desktop UI.
/// </summary>
public static class PrismIcons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["home"] = "M3 10.5L12 3l9 7.5M5.5 9.2V20a1 1 0 0 0 1 1h3.5v-5.5a1 1 0 0 1 1-1h2a1 1 0 0 1 1 1V21h3.5a1 1 0 0 0 1-1V9.2",
        ["servers"] = "M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6zm0 9a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-3zm4-7.5h.01M8 16.5h.01M12 7.5h5M12 16.5h5",
        ["speed"] = "M12 14l4-4M3.34 17a10 10 0 1 1 17.32 0",
        ["settings"] = "M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c.26.604.852.997 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z",
        ["power"] = "M12 3v8.5M6.8 6.4a8 8 0 1 0 10.4 0",
        ["plus"] = "M12 5v14M5 12h14",
        ["search"] = "M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16zm10 2l-4.35-4.35",
        ["shield"] = "M12 3l7.5 3v5.5c0 5.05-3.2 8.45-7.5 9.8-4.3-1.35-7.5-4.75-7.5-9.8V6L12 3z",
        ["shield-check"] = "M12 3l7.5 3v5.5c0 5.05-3.2 8.45-7.5 9.8-4.3-1.35-7.5-4.75-7.5-9.8V6L12 3zm-3 9.2l2.1 2.1L15.4 10",
        ["sliders"] = "M4 6h9M17 6h3M4 12h3M11 12h9M4 18h11M19 18h1M15 4v4M9 10v4M17 16v4",
        ["activity"] = "M3 12h4l2.5-7 5 14 2.5-7H21",
        ["more-v"] = "M12 5.5a.8.8 0 1 0 0 .01M12 12a.8.8 0 1 0 0 .01M12 18.5a.8.8 0 1 0 0 .01",
        ["menu"] = "M4 7h16M4 12h16M4 17h16",
        ["clipboard"] = "M9 4h6a1 1 0 0 1 1 1v1H8V5a1 1 0 0 1 1-1zm-1 2H6a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-2",
        ["qr"] = "M4 4h6v6H4V4zm10 0h6v6h-6V4zM4 14h6v6H4v-6zm10 0h2.5v2.5H14V14zm4 0H20v2h-2v-2zm-4 4h2v2h-2v-2zm3 1.5h3v-2.5",
        ["file"] = "M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8l-5-5zm0 0v5h5",
        ["link"] = "M10 13a5 5 0 0 0 7.07 0l2.83-2.83a5 5 0 0 0-7.07-7.07L11 4.93M14 11a5 5 0 0 0-7.07 0L4.1 13.83a5 5 0 0 0 7.07 7.07L13 19.07",
        ["refresh"] = "M20 11a8 8 0 1 0 2 5.3M20 4v7h-7",
        ["copy"] = "M9 9h10a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2zm-4 6H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v1",
        ["trash"] = "M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4h6v3",
        ["edit"] = "M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z",
        ["star"] = "M12 3l2.7 5.5 6.1.9-4.4 4.3 1 6.1L12 16.9 6.6 19.8l1-6.1-4.4-4.3 6.1-.9L12 3z",
        ["check"] = "M5 12.5l4.5 4.5L19 7.5",
        ["check-circle"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zm-3.5-9l2.4 2.4 4.8-4.8",
        ["alert-circle"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zm0-13v4.5M12 16.2h.01",
        ["x"] = "M6 6l12 12M18 6L6 18",
        ["moon"] = "M20.5 14.5A8.5 8.5 0 0 1 9.5 3.5a8.5 8.5 0 1 0 11 11z",
        ["sun"] = "M12 16.5a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9zM12 2.5v2M12 19.5v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2.5 12h2M19.5 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4",
        ["globe"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM3.6 9h16.8M3.6 15h16.8M12 3a13.5 13.5 0 0 1 0 18M12 3a13.5 13.5 0 0 0 0 18",
        ["lock"] = "M6 11h12a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-6a2 2 0 0 1 2-2zm2 0V7a4 4 0 0 1 8 0v4",
        ["bolt"] = "M13 2L4.5 13.5H11L10 22l9.5-11.5H13L13 2z",
        ["chevron-right"] = "M9 6l6 6-6 6",
        ["chevron-left"] = "M15 6l-6 6 6 6",
        ["info"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zm0-9v4.5M12 8.2h.01",
        ["wrench"] = "M14.7 6.3a4.5 4.5 0 0 0-5.9 5.9l-5.1 5.1a2 2 0 1 0 2.8 2.8l5.1-5.1a4.5 4.5 0 0 0 5.9-5.9l-2.6 2.6-2.4-.4-.4-2.4 2.6-2.6z",
        ["download"] = "M12 3v12m0 0l-4.5-4.5M12 15l4.5-4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2",
        ["upload"] = "M12 15V3m0 0L7.5 7.5M12 3l4.5 4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2",
        ["clock"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zm0-13.5V12l3 2",
        ["swap"] = "M7 7h13m0 0l-3-3m3 3l-3 3M17 17H4m0 0l3-3m-3 3l3 3",
        ["eye"] = "M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12zm9.5 3a3 3 0 1 0 0-6 3 3 0 0 0 0 6z",
        ["list"] = "M8 6h12M8 12h12M8 18h12M4 6h.01M4 12h.01M4 18h.01",
        ["grid"] = "M4 4h6.5v6.5H4V4zm9.5 0H20v6.5h-6.5V4zM4 13.5h6.5V20H4v-6.5zm9.5 0H20V20h-6.5v-6.5z",
        ["terminal"] = "M4 6l5 5-5 5M11.5 16H20",
        ["database"] = "M12 3c4.4 0 8 1.3 8 3s-3.6 3-8 3-8-1.3-8-3 3.6-3 8-3zm-8 3v6c0 1.7 3.6 3 8 3s8-1.3 8-3V6m-16 6v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6",
        ["arrow-up-right"] = "M7 17L17 7M9 7h8v8",
        ["heart"] = "M12 20.5s-7.5-4.5-7.5-10.2A4.3 4.3 0 0 1 12 7.5a4.3 4.3 0 0 1 7.5 2.8c0 5.7-7.5 10.2-7.5 10.2z",
        ["key"] = "M15 7a4 4 0 1 1-3.5 5.9L5 19.4H3v-2l6.5-6.5A4 4 0 0 1 15 7zm1 2.2h.01"
    };

    public static Control Make(string name, double size, IBrush stroke, double strokeWidth = 1.75, bool filled = false)
    {
        if (!Paths.TryGetValue(name, out var d)) d = Paths["info"];
        var geo = Geometry.Parse(d);
        var path = new Path
        {
            Data = geo,
            Stroke = stroke,
            StrokeThickness = strokeWidth,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = filled ? stroke : Brushes.Transparent,
            Width = 24,
            Height = 24
        };
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Canvas { Width = 24, Height = 24, Children = { path } }
        };
    }
}
