using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using IranVPN.Core.Storage;

namespace IranVPN.App.Theme;

/// <summary>
/// UI-only visual preferences persisted separately from vault.json so core data
/// models, engines, and encrypted profiles remain completely untouched.
/// </summary>
public sealed class PrismUiPrefs
{
    public string Accent { get; set; } = "emerald"; // emerald | prism | cyan | amber | rose | graphite
    public string Density { get; set; } = "comfortable"; // comfortable | compact
    public bool ReduceMotion { get; set; }
    public bool AdvancedUiMode { get; set; }

    private static string FilePath => Path.Combine(AppPaths.DataDir, "ui-prefs.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static PrismUiPrefs Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var p = JsonSerializer.Deserialize<PrismUiPrefs>(File.ReadAllText(FilePath), JsonOpts);
                if (p != null)
                {
                    p.Accent = PrismPalette.NormalizeAccent(p.Accent);
                    p.Density = p.Density == "compact" ? "compact" : "comfortable";
                    return p;
                }
            }
        }
        catch { }
        return new PrismUiPrefs();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }
}

public sealed record AccentSpec(
    string Key,
    string LabelEn,
    string LabelFa,
    string DarkText,
    string DarkSolid,
    string DarkSolidHover,
    string DarkOnSolid,
    string DarkPartner,
    byte DarkR, byte DarkG, byte DarkB,
    string LightText,
    string LightSolid,
    string LightSolidHover,
    string LightOnSolid,
    string LightPartner,
    byte LightR, byte LightG, byte LightB);

/// <summary>
/// Color and typography palette inspired by PRISM Download Manager ("Obsidian Glass"
/// dark theme &amp; "Porcelain" light theme), tailored for Iran VPN's identity.
/// </summary>
public sealed class PrismPalette
{
    public static readonly AccentSpec[] Accents =
    [
        new("emerald", "Emerald", "زمردی", "#46D99C", "#2FC489", "#45CF97", "#04150E", "#2FCBE6", 47, 196, 137,
            "#087F53", "#087F53", "#06704A", "#FFFFFF", "#0B8FB0", 8, 127, 83),
        new("prism", "Prism", "منشور", "#8E8CFF", "#6461F2", "#6F6CF8", "#FFFFFF", "#5FB4FF", 124, 120, 255,
            "#4F4BE0", "#5653EA", "#4A47DC", "#FFFFFF", "#2F8FF0", 86, 83, 234),
        new("cyan", "Cyan", "فیروزه‌ای", "#4FD3EE", "#36C5E6", "#52D0EC", "#03141B", "#6A8CFF", 54, 197, 230,
            "#0A7899", "#0B7FA0", "#097190", "#FFFFFF", "#4F6FF0", 11, 127, 160),
        new("amber", "Amber", "کهربایی", "#F5BD55", "#F2B54A", "#F6C062", "#1A1203", "#FF8F6B", 242, 181, 74,
            "#A35F00", "#A86200", "#965700", "#FFFFFF", "#D0503A", 168, 98, 0),
        new("rose", "Rose", "رز", "#FF8AA5", "#D03A64", "#DA4A72", "#FFFFFF", "#B37BFF", 245, 92, 132,
            "#C42D58", "#CF3760", "#BC2C54", "#FFFFFF", "#8B5CF6", 207, 55, 96),
        new("graphite", "Graphite", "گرافیت", "#D6D9E2", "#E6E8EE", "#F3F4F7", "#111318", "#9AA0B0", 200, 204, 216,
            "#2B2F38", "#1F2229", "#2D3039", "#FFFFFF", "#5B6070", 31, 34, 41)
    ];

    public static string NormalizeAccent(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "emerald";
        return Accents.Any(a => a.Key == key) ? key : "emerald";
    }

    public static AccentSpec GetAccent(string? key) =>
        Accents.FirstOrDefault(a => a.Key == key) ?? Accents[0];

    public bool IsDark { get; }
    public bool IsMatte { get; }
    public bool IsRtl { get; }
    public AccentSpec AccentSpec { get; }

    public Color CanvasColor { get; }
    public Color Ambient1 { get; }
    public Color Ambient2 { get; }
    public Color Ambient3 { get; }

    public Color AccentColor { get; }
    public Color AccentSolidColor { get; }
    public Color AccentPartnerColor { get; }
    public Color SuccessColor { get; }
    public Color WarningColor { get; }
    public Color DangerColor { get; }
    public Color InfoColor { get; }
    public Color NeutralColor { get; }

    public IBrush Canvas { get; }
    public IBrush SurfaceSunken { get; }
    public IBrush SurfaceBase { get; }
    public IBrush SurfaceRaised { get; }
    public IBrush SurfaceOverlay { get; }
    public IBrush GlassTint { get; }
    public IBrush GlassTintStrong { get; }
    public IBrush GlassRim { get; }
    public IBrush GlassSheen { get; }

    public IBrush BorderSubtle { get; }
    public IBrush BorderDefault { get; }
    public IBrush BorderStrong { get; }
    public IBrush Divider { get; }

    public IBrush ControlBg { get; }
    public IBrush ControlBgHover { get; }
    public IBrush ControlBorder { get; }
    public IBrush InputBg { get; }
    public IBrush InputBorder { get; }
    public IBrush TrackBg { get; }

    public IBrush StateHover { get; }
    public IBrush StateSelected { get; }
    public IBrush StateSelectedBorder { get; }
    public IBrush Scrim { get; }

    public IBrush TextPrimary { get; }
    public IBrush TextSecondary { get; }
    public IBrush TextTertiary { get; }
    public IBrush TextDisabled { get; }
    public IBrush TextInverse { get; }

    public IBrush Accent { get; }
    public IBrush AccentSolid { get; }
    public IBrush AccentOnSolid { get; }
    public IBrush AccentSoft { get; }
    public IBrush AccentSofter { get; }
    public IBrush AccentBorder { get; }

    public IBrush Success { get; }
    public IBrush SuccessSoft { get; }
    public IBrush Warning { get; }
    public IBrush WarningSoft { get; }
    public IBrush Danger { get; }
    public IBrush DangerSoft { get; }
    public IBrush Info { get; }
    public IBrush InfoSoft { get; }
    public IBrush Neutral { get; }

    public IBrush SegmentedThumb { get; }

    public FontFamily FontUi { get; }
    public FontFamily FontMono { get; }

    public PrismPalette(bool isDark, bool isMatte, string accentKey, bool isRtl)
    {
        IsDark = isDark;
        IsMatte = isMatte;
        IsRtl = isRtl;
        AccentSpec = GetAccent(accentKey);

        FontUi = new FontFamily(isRtl
            ? "avares://IranVPN/Assets/Fonts#Vazirmatn"
            : "avares://IranVPN/Assets/Fonts#Inter");
        FontMono = new FontFamily("avares://IranVPN/Assets/Fonts#JetBrains Mono");

        if (isDark)
        {
            var r = AccentSpec.DarkR; var g = AccentSpec.DarkG; var b = AccentSpec.DarkB;
            CanvasColor = Color.Parse("#07080B");
            Ambient1 = Color.FromArgb(isMatte ? (byte)0 : (byte)86, r, g, b);
            Ambient2 = Color.FromArgb(isMatte ? (byte)0 : (byte)42, 47, 203, 230);
            Ambient3 = Color.FromArgb(isMatte ? (byte)0 : (byte)20, 255, 127, 143);

            Canvas = new SolidColorBrush(CanvasColor);
            SurfaceSunken = Solid("#090A0E");
            SurfaceBase = Solid("#0D0E13");
            SurfaceRaised = Solid("#14151C");
            SurfaceOverlay = Solid("#1A1B23");

            GlassTint = isMatte ? Solid("#111319") : new SolidColorBrush(Color.FromArgb(178, 20, 21, 29));
            GlassTintStrong = isMatte ? Solid("#151720") : new SolidColorBrush(Color.FromArgb(236, 22, 23, 32));
            GlassRim = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(72, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(22, 255, 255, 255), 0.30),
                    new GradientStop(Color.FromArgb(10, 255, 255, 255), 0.65),
                    new GradientStop(Color.FromArgb(30, 255, 255, 255), 1)
                }
            };
            GlassSheen = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(16, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(4, 255, 255, 255), 0.4),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                }
            };

            BorderSubtle = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));
            BorderDefault = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            BorderStrong = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
            Divider = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255));

            ControlBg = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));
            ControlBgHover = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            ControlBorder = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
            InputBg = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0));
            InputBorder = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
            TrackBg = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

            StateHover = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255));
            StateSelected = new SolidColorBrush(Color.FromArgb(36, r, g, b));
            StateSelectedBorder = new SolidColorBrush(Color.FromArgb(82, r, g, b));
            Scrim = new SolidColorBrush(Color.FromArgb(168, 3, 4, 8));

            TextPrimary = Solid("#ECEEF4");
            TextSecondary = Solid("#A3A7B5");
            TextTertiary = Solid("#888DA1");
            TextDisabled = Solid("#555A68");
            TextInverse = Solid("#111318");

            AccentColor = Color.Parse(AccentSpec.DarkText);
            AccentSolidColor = Color.Parse(AccentSpec.DarkSolid);
            AccentPartnerColor = Color.Parse(AccentSpec.DarkPartner);
            Accent = new SolidColorBrush(AccentColor);
            AccentSolid = new SolidColorBrush(AccentSolidColor);
            AccentOnSolid = Solid(AccentSpec.DarkOnSolid);
            AccentSoft = new SolidColorBrush(Color.FromArgb(36, r, g, b));
            AccentSofter = new SolidColorBrush(Color.FromArgb(20, r, g, b));
            AccentBorder = new SolidColorBrush(Color.FromArgb(88, r, g, b));

            SuccessColor = Color.Parse("#3DD68C");
            WarningColor = Color.Parse("#F5B544");
            DangerColor = Color.Parse("#FF6B6B");
            InfoColor = Color.Parse("#5CC8F0");
            NeutralColor = Color.Parse("#8A8FA0");

            Success = new SolidColorBrush(SuccessColor);
            SuccessSoft = new SolidColorBrush(Color.FromArgb(32, 61, 214, 140));
            Warning = new SolidColorBrush(WarningColor);
            WarningSoft = new SolidColorBrush(Color.FromArgb(32, 245, 181, 68));
            Danger = new SolidColorBrush(DangerColor);
            DangerSoft = new SolidColorBrush(Color.FromArgb(32, 255, 107, 107));
            Info = new SolidColorBrush(InfoColor);
            InfoSoft = new SolidColorBrush(Color.FromArgb(32, 92, 200, 240));
            Neutral = new SolidColorBrush(NeutralColor);

            SegmentedThumb = Solid("#22242F");
        }
        else
        {
            var r = AccentSpec.LightR; var g = AccentSpec.LightG; var b = AccentSpec.LightB;
            CanvasColor = Color.Parse("#E6E8EE");
            Ambient1 = Color.FromArgb(isMatte ? (byte)0 : (byte)54, r, g, b);
            Ambient2 = Color.FromArgb(isMatte ? (byte)0 : (byte)38, 47, 203, 230);
            Ambient3 = Color.FromArgb(isMatte ? (byte)0 : (byte)24, 255, 127, 143);

            Canvas = new SolidColorBrush(CanvasColor);
            SurfaceSunken = Solid("#F0F1F5");
            SurfaceBase = Solid("#FBFBFD");
            SurfaceRaised = Solid("#FFFFFF");
            SurfaceOverlay = Solid("#FFFFFF");

            GlassTint = isMatte ? Solid("#F4F5F8") : new SolidColorBrush(Color.FromArgb(196, 248, 249, 252));
            GlassTintStrong = isMatte ? Solid("#FAFAFC") : new SolidColorBrush(Color.FromArgb(242, 250, 250, 253));
            GlassRim = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(230, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(120, 255, 255, 255), 0.35),
                    new GradientStop(Color.FromArgb(28, 16, 20, 40), 1)
                }
            };
            GlassSheen = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(135, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(30, 255, 255, 255), 0.45),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                }
            };

            BorderSubtle = new SolidColorBrush(Color.FromArgb(16, 16, 20, 40));
            BorderDefault = new SolidColorBrush(Color.FromArgb(26, 16, 20, 40));
            BorderStrong = new SolidColorBrush(Color.FromArgb(44, 16, 20, 40));
            Divider = new SolidColorBrush(Color.FromArgb(17, 16, 20, 40));

            ControlBg = new SolidColorBrush(Color.FromArgb(12, 16, 20, 40));
            ControlBgHover = new SolidColorBrush(Color.FromArgb(20, 16, 20, 40));
            ControlBorder = new SolidColorBrush(Color.FromArgb(22, 16, 20, 40));
            InputBg = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255));
            InputBorder = new SolidColorBrush(Color.FromArgb(34, 16, 20, 40));
            TrackBg = new SolidColorBrush(Color.FromArgb(20, 16, 20, 40));

            StateHover = new SolidColorBrush(Color.FromArgb(11, 16, 20, 40));
            StateSelected = new SolidColorBrush(Color.FromArgb(26, r, g, b));
            StateSelectedBorder = new SolidColorBrush(Color.FromArgb(72, r, g, b));
            Scrim = new SolidColorBrush(Color.FromArgb(84, 20, 24, 36));

            TextPrimary = Solid("#111318");
            TextSecondary = Solid("#4A4F5C");
            TextTertiary = Solid("#5E6373");
            TextDisabled = Solid("#A4A8B4");
            TextInverse = Solid("#F4F5F8");

            AccentColor = Color.Parse(AccentSpec.LightText);
            AccentSolidColor = Color.Parse(AccentSpec.LightSolid);
            AccentPartnerColor = Color.Parse(AccentSpec.LightPartner);
            Accent = new SolidColorBrush(AccentColor);
            AccentSolid = new SolidColorBrush(AccentSolidColor);
            AccentOnSolid = Solid(AccentSpec.LightOnSolid);
            AccentSoft = new SolidColorBrush(Color.FromArgb(26, r, g, b));
            AccentSofter = new SolidColorBrush(Color.FromArgb(14, r, g, b));
            AccentBorder = new SolidColorBrush(Color.FromArgb(80, r, g, b));

            SuccessColor = Color.Parse("#0A7D50");
            WarningColor = Color.Parse("#9A5800");
            DangerColor = Color.Parse("#C42F35");
            InfoColor = Color.Parse("#0A70A0");
            NeutralColor = Color.Parse("#646979");

            Success = new SolidColorBrush(SuccessColor);
            SuccessSoft = new SolidColorBrush(Color.FromArgb(26, 10, 125, 80));
            Warning = new SolidColorBrush(WarningColor);
            WarningSoft = new SolidColorBrush(Color.FromArgb(26, 154, 88, 0));
            Danger = new SolidColorBrush(DangerColor);
            DangerSoft = new SolidColorBrush(Color.FromArgb(26, 196, 47, 53));
            Info = new SolidColorBrush(InfoColor);
            InfoSoft = new SolidColorBrush(Color.FromArgb(26, 10, 112, 160));
            Neutral = new SolidColorBrush(NeutralColor);

            SegmentedThumb = Solid("#FFFFFF");
        }
    }

    public static SolidColorBrush Solid(string hex) => new(Color.Parse(hex));
    public static SolidColorBrush Alpha(string hex, byte alpha)
    {
        var c = Color.Parse(hex);
        return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }
}
