using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using IranVPN.App.Controls;
using IranVPN.App.Theme;
using IranVPN.Core.Domain;
using IranVPN.Core.Localization;
using IranVPN.Core.Parsing;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Engines.Services;
using IranVPN.Platform;

namespace IranVPN.App;

public sealed class MainWindow : Window
{
    private readonly VaultStore _vault;
    private readonly QuotaTracker _quota;
    private readonly ConnectionSupervisor _supervisor;
    private readonly PingService _ping = new();
    private readonly SpeedTestService _speed = new();
    private readonly PrismUiPrefs _ui;

    private AppStrings S => StringsCatalog.Get(_vault.Data.Preferences.Language);
    private bool IsDark => _vault.Data.Preferences.ThemeMode != "light";
    private bool IsMatte => _vault.Data.Preferences.MatteLowPowerMode;
    private bool IsCompact => _ui.Density == "compact";
    private bool IsAdv => _ui.AdvancedUiMode;

    private PrismPalette P = new(true, false, "emerald", false);

    // Layout state
    private Grid _rootGrid = null!;
    private AmbientCanvasControl _ambientBg = null!;
    private Grid _shellGrid = null!;
    private Border _sidebarBorder = null!;
    private Grid _mainAreaGrid = null!;
    private Border _toolbarBorder = null!;
    private Border _sheetBorder = null!;
    private Border _statusBarBorder = null!;
    private ContentControl _bodyHost = null!;
    private Border _bottomNavBorder = null!;

    private Border _modalOverlay = null!;
    private Border _modalCard = null!;
    private TextBlock _modalTitle = null!;
    private ContentControl _modalBody = null!;
    private Border _toastBanner = null!;
    private TextBlock _toastText = null!;
    private Control? _toastIconHost;
    private Border _splashOverlay = null!;
    private DispatcherTimer _uiTimer = null!;
    private DispatcherTimer? _toastTimer;
    private double _spinAngle;

    private string _activeTab = "home";
    private string _searchQuery = "";
    private bool _searchExpanded;
    private string _sortMode = "recent"; // ping | name | proto | recent
    private string _filterMode = "all";  // all | healthy | fav
    private bool _multiSelectMode;
    private readonly HashSet<string> _selectedIds = [];
    private CancellationTokenSource? _pingAllCts;
    private string _pingAllStatus = "";
    private string _selectedSpeedServer = "auto";
    private bool _speedAdvancedMode;
    private bool _speedDirectRoute;
    private double? _lastMeasuredJitter;
    private double? _lastMeasuredLoss;
    private bool _lastWide = true;

    // Live Home & chrome controls
    private ConnectOrbControl? _connectOrb;
    private TextBlock? _homeStatusText;
    private TextBlock? _homeRouteText;
    private TextBlock? _homeServerNameText;
    private TextBlock? _homeServerMetaText;
    private TextBlock? _homePingText;
    private TextBlock? _homeExitIpText;
    private TextBlock? _homeUsedText;
    private TextBlock? _homeDurationText;
    private TextBlock? _homeEngineAdvText;
    private TextBlock? _homeRxTxAdvText;
    private SparklineControl? _sideSparkline;
    private TextBlock? _sideSpeedValText;
    private TextBlock? _sideSpeedPeakText;
    private TextBlock? _sideActiveBadgeText;
    private Border? _sideStatusDot;
    private TextBlock? _sideStatusText;
    private TextBlock? _statusLeftText;
    private TextBlock? _statusRightText;
    private Border? _statusDot;

    // Live Configs controls
    private StackPanel? _configsListHost;
    private TextBlock? _configsSubtitle;
    private TextBlock? _pingProgressText;
    private TextBox? _globalSearchBox;

    // Live Speed Test controls
    private SpeedGaugeControl? _speedGauge;
    private TextBlock? _speedStageText;
    private TextBlock? _speedRouteText;
    private TextBlock? _speedDlVal;
    private TextBlock? _speedUlVal;
    private TextBlock? _speedPingVal;
    private TextBlock? _speedJitterVal;
    private Button? _speedStartBtn;

    private readonly Bitmap? _logoBitmap;

    public MainWindow()
    {
        _vault = new VaultStore();
        _quota = new QuotaTracker(_vault);
        _supervisor = new ConnectionSupervisor(_vault, _quota);
        _ui = PrismUiPrefs.Load();

        Title = $"{AppMeta.Name} v{AppMeta.Version}";
        Width = 1080;
        Height = 720;
        MinWidth = 430;
        MinHeight = 580;
        Background = PrismPalette.Solid("#07080B");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        try
        {
            using var s = AssetLoader.Open(new Uri("avares://IranVPN/Assets/iran_vpn_square.png"));
            _logoBitmap = new Bitmap(s);
            using var iconStream = AssetLoader.Open(new Uri("avares://IranVPN/Assets/IranVPN.png"));
            Icon = new WindowIcon(iconStream);
        }
        catch { }

        _supervisor.SnapshotChanged += snap => Dispatcher.UIThread.Post(() => UpdateHomeLive(snap));
        _supervisor.ToastRequested += (msg, err) => Dispatcher.UIThread.Post(() => ShowToast(msg, err));
        _speed.Progress += prog => Dispatcher.UIThread.Post(() => UpdateSpeedUi(prog));

        KeyDown += OnWindowKeyDown;
        SizeChanged += (_, _) =>
        {
            var wideNow = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;
            if (wideNow != _lastWide)
            {
                _lastWide = wideNow;
                BuildShell();
            }
            else if (_activeTab == "configs")
            {
                PopulateConfigsList();
            }
        };

        Closing += async (_, _) =>
        {
            _uiTimer.Stop();
            _pingAllCts?.Cancel();
            _speed.Stop();
            await _supervisor.DisposeAsync();
        };

        RefreshPalette();
        BuildRootLayers();
        BuildShell();

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        var tickCount = 0;
        _uiTimer.Tick += (_, _) =>
        {
            var snap = _supervisor.Snapshot;
            if (_connectOrb != null && !_ui.ReduceMotion && !IsMatte &&
                snap.Phase is ConnectionPhase.Preparing or ConnectionPhase.Connecting or ConnectionPhase.VerifyingTunnel or ConnectionPhase.Reconnecting)
            {
                _spinAngle = (_spinAngle + 14) % 360;
                _connectOrb.SpinnerAngle = _spinAngle;
                _connectOrb.InvalidateVisual();
            }
            if (++tickCount % 6 == 0)
            {
                var dur = snap.StartedAtMs > 0 ? Formatters.Duration(snap.StartedAtMs) : "00:00";
                if (_homeDurationText != null) _homeDurationText.Text = dur;
                UpdateStatusBar(snap, dur);
            }
        };
        _uiTimer.Start();

        if (!Program.SplashShownThisProcess && !Program.SkipSplash)
        {
            Program.SplashShownThisProcess = true;
            ShowSplashOnce();
        }
        else
        {
            _splashOverlay.IsVisible = false;
        }

        if (!string.IsNullOrWhiteSpace(Program.InitialImportFile) && File.Exists(Program.InitialImportFile))
        {
            Dispatcher.UIThread.Post(async () =>
            {
                var content = await File.ReadAllTextAsync(Program.InitialImportFile);
                _activeTab = "configs";
                BuildShell();
                HandleBatchImport(content);
            });
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _modalOverlay.IsVisible)
        {
            CloseModal();
            e.Handled = true;
            return;
        }
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (!ctrl) return;

        if (e.Key == Key.K)
        {
            _searchExpanded = true;
            if (_activeTab != "configs") _activeTab = "configs";
            BuildShell();
            Dispatcher.UIThread.Post(() => _globalSearchBox?.Focus());
            e.Handled = true;
        }
        else if (e.Key == Key.N)
        {
            OpenFamilyPickerModal();
            e.Handled = true;
        }
        else if (e.Key == Key.L)
        {
            _vault.Update(v => v.Preferences.ThemeMode = IsDark ? "light" : "dark");
            BuildShell();
            e.Handled = true;
        }
    }

    private void RefreshPalette()
    {
        P = new PrismPalette(IsDark, IsMatte, _ui.Accent, S.IsRtl);
        FontFamily = P.FontUi;
        Background = P.Canvas;
        (Application.Current as App)?.ApplyThemeVariant(IsDark);
    }

    private void BuildRootLayers()
    {
        _rootGrid = new Grid();
        _ambientBg = new AmbientCanvasControl { Palette = P, IsHitTestVisible = false };
        _shellGrid = new Grid();

        _sidebarBorder = new Border();
        _mainAreaGrid = new Grid();
        _toolbarBorder = new Border();
        _sheetBorder = new Border();
        _statusBarBorder = new Border();
        _bottomNavBorder = new Border();
        _bodyHost = new ContentControl();

        // Modal dialog (PRISM .glass-strong, rounded 16, clean header/divider)
        _modalTitle = new TextBlock { FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _modalBody = new ContentControl();
        var closeBtn = MakeIconButton("x", 16, CloseModal, size: 30, radius: 8);

        var modalHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(18, 14, 14, 12)
        };
        modalHeader.Children.Add(_modalTitle);
        Grid.SetColumn(closeBtn, 1);
        modalHeader.Children.Add(closeBtn);

        var modalDivider = new Border { Height = 1, Background = P.Divider };
        _modalCard = new Border
        {
            MaxWidth = 560, MaxHeight = 620, Margin = new Thickness(22),
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 48, Spread = -8, OffsetY = 20, Color = Color.FromArgb(140, 0, 0, 0) }),
            Child = new DockPanel
            {
                Children =
                {
                    SetDock(modalHeader, Dock.Top),
                    SetDock(modalDivider, Dock.Top),
                    new ScrollViewer
                    {
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Padding = new Thickness(18, 14, 18, 18),
                        Content = _modalBody
                    }
                }
            }
        };
        _modalOverlay = new Border
        {
            IsVisible = false, ZIndex = 40,
            Background = P.Scrim,
            Child = _modalCard
        };
        _modalOverlay.PointerPressed += (_, e) =>
        {
            if (e.Source == _modalOverlay) CloseModal();
        };

        // Toast notification (PRISM floating pill)
        _toastText = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var toastInner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        _toastIconHost = PrismIcons.Make("info", 16, P.Accent);
        toastInner.Children.Add(_toastIconHost);
        toastInner.Children.Add(_toastText);
        _toastBanner = new Border
        {
            IsVisible = false, ZIndex = 60,
            Margin = new Thickness(20, 0, 20, 44),
            Padding = new Thickness(14, 10),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            MaxWidth = 440,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.FromArgb(110, 0, 0, 0) }),
            Child = toastInner
        };

        _splashOverlay = BuildSplashOverlay();

        _rootGrid.Children.Add(_ambientBg);
        _rootGrid.Children.Add(_shellGrid);
        _rootGrid.Children.Add(_modalOverlay);
        _rootGrid.Children.Add(_toastBanner);
        _rootGrid.Children.Add(_splashOverlay);
        Content = _rootGrid;
    }

    private Border BuildSplashOverlay()
    {
        var logoRing = new Border
        {
            Width = 136, Height = 136, CornerRadius = new CornerRadius(34),
            Background = PrismPalette.Alpha("#14151C", 220),
            BorderBrush = P.GlassRim, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _logoBitmap != null
                ? (Control)new Image { Source = _logoBitmap, Width = 108, Height = 108, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : PrismIcons.Make("shield-check", 54, P.Accent)
        };

        var faFont = new FontFamily("avares://IranVPN/Assets/Fonts#Vazirmatn");
        var enFont = new FontFamily("avares://IranVPN/Assets/Fonts#Inter");

        var sp = new StackPanel
        {
            Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            Children =
            {
                logoRing,
                new Border { Height = 6 },
                new TextBlock { Text = S.SplashTitleFa, FontFamily = faFont, FontSize = 23, FontWeight = FontWeight.Bold, Foreground = PrismPalette.Solid("#ECEEF4"), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = S.SplashSubFa, FontFamily = faFont, FontSize = 13.5, Foreground = PrismPalette.Solid("#A3A7B5"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap },
                new Border { Height = 1, Width = 100, Background = PrismPalette.Alpha("#FFFFFF", 28), Margin = new Thickness(0, 6) },
                new TextBlock { Text = S.SplashTitleEn, FontFamily = enFont, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = PrismPalette.Solid("#ECEEF4"), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = S.SplashSubEn, FontFamily = enFont, FontSize = 12.5, Foreground = PrismPalette.Solid("#888DA1"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap }
            }
        };

        var bottomCredit = new TextBlock
        {
            Text = AppMeta.AuthorCredit, FontFamily = enFont, FontSize = 12, Foreground = PrismPalette.Solid("#888DA1"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 28)
        };

        return new Border
        {
            ZIndex = 80,
            Child = new Grid { Children = { new AmbientCanvasControl { Palette = new PrismPalette(true, false, _ui.Accent, false) }, sp, bottomCredit } }
        };
    }

    private void ShowSplashOnce()
    {
        _splashOverlay.IsVisible = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2100) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _splashOverlay.IsVisible = false;
        };
        timer.Start();
    }

    private void BuildShell()
    {
        RefreshPalette();
        FlowDirection = S.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _ambientBg.Palette = P;
        _ambientBg.InvalidateVisual();

        _modalOverlay.Background = P.Scrim;
        _modalCard.Background = P.GlassTintStrong;
        _modalCard.BorderBrush = P.GlassRim;
        _modalTitle.Foreground = P.TextPrimary;
        _modalTitle.FontFamily = P.FontUi;

        var wide = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;
        _lastWide = wide;

        _shellGrid.Children.Clear();
        _shellGrid.RowDefinitions.Clear();
        _shellGrid.ColumnDefinitions.Clear();

        // Build main right-side column: [Toolbar 52px] + [Inset solid sheet *] + [Status bar 30px]
        _mainAreaGrid.Children.Clear();
        _mainAreaGrid.RowDefinitions.Clear();
        _mainAreaGrid.RowDefinitions.Add(new RowDefinition(52, GridUnitType.Pixel));
        _mainAreaGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        _mainAreaGrid.RowDefinitions.Add(new RowDefinition(wide ? 30 : 0, GridUnitType.Pixel));

        _toolbarBorder = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(wide ? 4 : 12, 0, wide ? 12 : 12, 0),
            Child = BuildTopToolbar(wide)
        };
        Grid.SetRow(_toolbarBorder, 0);

        _sheetBorder = new Border
        {
            Background = P.SurfaceBase,
            BorderBrush = P.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(wide ? 0 : 10, 0, wide ? 10 : 10, wide ? 6 : 8),
            ClipToBounds = true,
            BoxShadow = P.IsMatte ? default : new BoxShadows(new BoxShadow { Blur = 26, OffsetY = 8, Color = Color.FromArgb(P.IsDark ? (byte)95 : (byte)28, 0, 0, 0) }),
            Child = _bodyHost
        };
        Grid.SetRow(_sheetBorder, 1);

        _statusBarBorder = new Border
        {
            IsVisible = wide,
            Background = P.GlassTint,
            BorderBrush = P.BorderSubtle,
            BorderThickness = new Thickness(1, 1, 1, 0),
            CornerRadius = new CornerRadius(10, 10, 0, 0),
            Margin = new Thickness(0, 0, 10, 0),
            Padding = new Thickness(14, 0),
            Child = BuildStatusBar()
        };
        Grid.SetRow(_statusBarBorder, 2);

        _mainAreaGrid.Children.Add(_toolbarBorder);
        _mainAreaGrid.Children.Add(_sheetBorder);
        _mainAreaGrid.Children.Add(_statusBarBorder);

        if (wide)
        {
            // PRISM signature: floating glass sidebar (inset 8px, r=14, specular rim) + 8px gutter + solid sheet
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition(244, GridUnitType.Pixel));
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            _shellGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));

            _sidebarBorder = new Border
            {
                Margin = new Thickness(10, 10, 10, 10),
                CornerRadius = new CornerRadius(14),
                Background = P.GlassTint,
                BorderBrush = P.GlassRim,
                BorderThickness = new Thickness(1),
                BoxShadow = P.IsMatte ? default : new BoxShadows(new BoxShadow { Blur = 32, OffsetY = 10, Color = Color.FromArgb(P.IsDark ? (byte)110 : (byte)32, 0, 0, 0) }),
                Child = BuildSidebar()
            };
            Grid.SetColumn(_sidebarBorder, 0);
            Grid.SetColumn(_mainAreaGrid, 1);
            _shellGrid.Children.Add(_sidebarBorder);
            _shellGrid.Children.Add(_mainAreaGrid);
        }
        else
        {
            _shellGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
            _shellGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            _bottomNavBorder = new Border
            {
                Margin = new Thickness(10, 0, 10, 10),
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(16),
                Background = P.GlassTintStrong,
                BorderBrush = P.GlassRim,
                BorderThickness = new Thickness(1),
                Child = BuildBottomNav()
            };
            Grid.SetRow(_mainAreaGrid, 0);
            Grid.SetRow(_bottomNavBorder, 1);
            _shellGrid.Children.Add(_mainAreaGrid);
            _shellGrid.Children.Add(_bottomNavBorder);
        }

        RenderActiveTab();
        UpdateHomeLive(_supervisor.Snapshot);
    }

    // ------------------------------------------------------------------
    // FLOATING GLASS SIDEBAR (PRISM signature)
    // ------------------------------------------------------------------
    private Control BuildSidebar()
    {
        var dp = new DockPanel { Margin = new Thickness(10, 12, 10, 10) };

        // Top: Brand header
        var brand = BuildBrandHeader(compact: false);
        brand.Margin = new Thickness(4, 2, 4, 14);
        dp.Children.Add(SetDock(brand, Dock.Top));

        // Bottom: Utility row (Status dot + Theme toggle + Settings shortcut)
        var footRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(4, 8, 2, 2) };
        _sideStatusDot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = P.Neutral, VerticalAlignment = VerticalAlignment.Center };
        _sideStatusText = new TextBlock { Text = S.Disconnected, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var stStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Children = { _sideStatusDot, _sideStatusText } };
        var themeBtn = MakeIconButton(IsDark ? "sun" : "moon", 15, () =>
        {
            _vault.Update(v => v.Preferences.ThemeMode = IsDark ? "light" : "dark");
            BuildShell();
        }, size: 28, radius: 7, tooltip: IsDark ? S.LightMode : S.DarkOled);
        var advBtn = MakeIconButton("sliders", 15, () =>
        {
            _ui.AdvancedUiMode = !_ui.AdvancedUiMode;
            _ui.Save();
            ShowToast(_ui.AdvancedUiMode
                ? (S.IsRtl ? "حالت پیشرفته فعال شد" : "Advanced Mode enabled")
                : (S.IsRtl ? "حالت ساده و مینیمال فعال شد" : "Simple minimal mode enabled"));
            BuildShell();
        }, size: 28, radius: 7, active: IsAdv, tooltip: S.AdvancedMode);
        footRow.Children.Add(stStack);
        SetCol(themeBtn, 1); footRow.Children.Add(themeBtn);
        SetCol(advBtn, 2); footRow.Children.Add(advBtn);
        dp.Children.Add(SetDock(footRow, Dock.Bottom));

        // Bottom speed mini-card (direct PRISM inspiration!)
        _sideSpeedValText = new TextBlock { Text = "0 B/s", FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary };
        _sideActiveBadgeText = new TextBlock { Text = S.IsRtl ? "آماده" : "Idle", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = P.TextTertiary };
        var activePill = new Border
        {
            Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(6),
            Background = P.ControlBg, BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _sideActiveBadgeText
        };
        var speedHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        speedHead.Children.Add(new TextBlock { Text = S.IsRtl ? "سرعت لحظه‌ای" : "LIVE SPEED", FontSize = 10, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.7, Foreground = P.TextTertiary, VerticalAlignment = VerticalAlignment.Center });
        SetCol(activePill, 1); speedHead.Children.Add(activePill);

        _sideSparkline = new SparklineControl { Height = 44, Compact = true, IsDark = IsDark, PrimaryColor = P.AccentColor, SecondaryColor = P.InfoColor, Margin = new Thickness(0, 6, 0, 4) };
        _sideSpeedPeakText = new TextBlock { Text = S.IsRtl ? "آپلود: 0 B/s" : "Up: 0 B/s", FontSize = 10.5, Foreground = P.TextTertiary };

        var speedCard = new Border
        {
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(11),
            Background = P.IsDark ? PrismPalette.Alpha("#090A0E", 160) : PrismPalette.Alpha("#FFFFFF", 180),
            BorderBrush = P.BorderSubtle,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new StackPanel
            {
                Spacing = 2,
                Children = { speedHead, _sideSpeedValText, _sideSparkline, _sideSpeedPeakText }
            }
        };
        dp.Children.Add(SetDock(speedCard, Dock.Bottom));

        // Nav stack
        var nav = new StackPanel { Spacing = 2 };
        nav.Children.Add(MakeSideNavItem("home", "home", S.TabHome));
        nav.Children.Add(MakeSideNavItem("configs", "servers", S.TabConfigs, count: _vault.Data.Profiles.Count));
        nav.Children.Add(MakeSideNavItem("speed", "speed", S.TabSpeed));

        nav.Children.Add(new Border { Height = 1, Background = P.Divider, Margin = new Thickness(6, 12, 6, 10) });
        nav.Children.Add(new TextBlock
        {
            Text = S.IsRtl ? "پیکربندی" : "WORKSPACE",
            FontSize = 10, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.8,
            Foreground = P.TextTertiary, Margin = new Thickness(10, 0, 10, 4)
        });
        nav.Children.Add(MakeSideNavItem("settings", "settings", S.TabSettings));

        dp.Children.Add(nav);
        return dp;
    }

    private Control BuildBottomNav()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        var items = new (string id, string icon, string label)[]
        {
            ("home", "home", S.TabHome),
            ("configs", "servers", S.TabConfigs),
            ("speed", "speed", S.TabSpeed),
            ("settings", "settings", S.TabSettings)
        };
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var active = _activeTab == item.id;
            var btn = new Button
            {
                Background = active ? P.StateSelected : Brushes.Transparent,
                BorderBrush = active ? P.StateSelectedBorder : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(4, 7),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new StackPanel
                {
                    Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        PrismIcons.Make(item.icon, 16, active ? P.Accent : P.TextTertiary),
                        new TextBlock { Text = item.label, FontSize = 10.5, FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium, Foreground = active ? P.TextPrimary : P.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center }
                    }
                }
            };
            btn.Click += (_, _) => { _activeTab = item.id; BuildShell(); };
            SetCol(btn, i);
            g.Children.Add(btn);
        }
        return g;
    }

    private Control MakeSideNavItem(string id, string icon, string label, int? count = null)
    {
        var active = _activeTab == id;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var ic = PrismIcons.Make(icon, 16, active ? P.Accent : P.TextTertiary);
        var tb = new TextBlock
        {
            Text = label, FontSize = 13, FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium,
            Foreground = active ? P.TextPrimary : P.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 6, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        row.Children.Add(ic);
        SetCol(tb, 1); row.Children.Add(tb);

        if (count.HasValue)
        {
            var badge = new TextBlock
            {
                Text = count.Value.ToString(), FontSize = 11, FontWeight = FontWeight.Medium,
                Foreground = active ? P.TextSecondary : P.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 2, 0)
            };
            SetCol(badge, 2); row.Children.Add(badge);
        }

        var btn = new Button
        {
            Height = 34, CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 0),
            Background = active ? P.StateSelected : Brushes.Transparent,
            BorderBrush = active ? P.StateSelectedBorder : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = row
        };
        btn.PointerEntered += (_, _) => { if (!active) btn.Background = P.StateHover; };
        btn.PointerExited += (_, _) => { if (!active) btn.Background = Brushes.Transparent; };
        btn.Click += (_, _) => { _activeTab = id; BuildShell(); };
        return btn;
    }

    private StackPanel BuildBrandHeader(bool compact)
    {
        var logo = new Border
        {
            Width = compact ? 32 : 34, Height = compact ? 32 : 34,
            CornerRadius = new CornerRadius(9),
            Background = P.IsDark ? PrismPalette.Solid("#14151C") : PrismPalette.Solid("#FFFFFF"),
            BorderBrush = P.BorderDefault, BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = _logoBitmap != null
                ? (Control)new Image { Source = _logoBitmap, Width = compact ? 28 : 30, Height = compact ? 28 : 30 }
                : PrismIcons.Make("shield", 18, P.Accent)
        };

        var credit = new TextBlock
        {
            Text = AppMeta.AuthorCredit, FontSize = 10.5, Foreground = P.TextTertiary,
            TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        credit.PointerEntered += (_, _) => credit.Foreground = P.Accent;
        credit.PointerExited += (_, _) => credit.Foreground = P.TextTertiary;
        credit.PointerPressed += (_, _) => ProcessRunner.OpenUrlInBrowser(AppMeta.AuthorGitHubUrl);

        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                logo,
                new StackPanel
                {
                    Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = S.AppName, FontSize = compact ? 14 : 15, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                        credit
                    }
                }
            }
        };
    }

    // ------------------------------------------------------------------
    // MINIMAL TOP TOOLBAR (PRISM rhythm: calm chrome, search icon in Configs)
    // ------------------------------------------------------------------
    private Control BuildTopToolbar(bool wide)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

        if (wide)
        {
            var titleLbl = new TextBlock
            {
                Text = _activeTab switch { "configs" => S.TabConfigs, "speed" => S.TabSpeed, "settings" => S.TabSettings, _ => S.AppName },
                FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = P.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            g.Children.Add(titleLbl);
        }
        else
        {
            g.Children.Add(BuildBrandHeader(compact: true));
        }

        var rightCluster = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center
        };
        if (wide)
        {
            rightCluster.Children.Add(MakeIconButton("search", 15, () =>
            {
                _searchExpanded = true;
                if (_activeTab != "configs") _activeTab = "configs";
                BuildShell();
                Dispatcher.UIThread.Post(() => _globalSearchBox?.Focus());
            }, size: 30, radius: 8, tooltip: S.SearchPlaceholder + " (Ctrl+K)"));

            rightCluster.Children.Add(MakePillToggle(S.IsRtl ? "پیشرفته" : "Advanced", IsAdv, () =>
            {
                _ui.AdvancedUiMode = !_ui.AdvancedUiMode;
                _ui.Save();
                BuildShell();
            }));
            rightCluster.Children.Add(MakePrimaryButton(S.AddConfig, "plus", OpenFamilyPickerModal, height: 30));
        }
        else
        {
            if (_activeTab == "configs")
            {
                rightCluster.Children.Add(MakeIconButton("search", 15, () =>
                {
                    _searchExpanded = !_searchExpanded;
                    if (!_searchExpanded) _searchQuery = "";
                    RenderActiveTab();
                    if (_searchExpanded) Dispatcher.UIThread.Post(() => _globalSearchBox?.Focus());
                }, size: 32, radius: 8, tooltip: S.SearchPlaceholder));
            }
            rightCluster.Children.Add(MakeIconButton("plus", 16, OpenFamilyPickerModal, size: 32, radius: 8, primaryAccent: true));
        }

        SetCol(rightCluster, 2);
        g.Children.Add(rightCluster);
        return g;
    }

    // ------------------------------------------------------------------
    // BOTTOM 30px GLASS STATUS BAR
    // ------------------------------------------------------------------
    private Control BuildStatusBar()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _statusDot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = P.Neutral, VerticalAlignment = VerticalAlignment.Center };
        _statusLeftText = new TextBlock { Text = S.Disconnected, FontSize = 11, FontFamily = P.FontMono, Foreground = P.TextTertiary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        g.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { _statusDot, _statusLeftText } });

        _statusRightText = new TextBlock { Text = $"v{AppMeta.Version}", FontSize = 11, Foreground = P.TextTertiary, VerticalAlignment = VerticalAlignment.Center };
        SetCol(_statusRightText, 1);
        g.Children.Add(_statusRightText);
        return g;
    }

    private void UpdateStatusBar(ConnectionSnapshot snap, string duration)
    {
        if (_statusLeftText == null || _statusRightText == null || _statusDot == null) return;
        var dotCol = snap.Phase switch
        {
            ConnectionPhase.Connected => P.Success,
            ConnectionPhase.Preparing or ConnectionPhase.Connecting or ConnectionPhase.VerifyingTunnel or ConnectionPhase.Reconnecting => P.Info,
            ConnectionPhase.KillSwitchHold or ConnectionPhase.Error => P.Danger,
            _ => P.Neutral
        };
        _statusDot.Background = dotCol;
        if (_sideStatusDot != null) _sideStatusDot.Background = dotCol;

        var modeTag = _vault.Data.Preferences.FullTunnelMode ? S.FullTunnel : S.ProxyOnly;
        var ksTag = _vault.Data.Preferences.KillSwitchHold ? (S.IsRtl ? " · Kill Switch" : " · Kill Switch") : "";
        _statusLeftText.Text = snap.Phase == ConnectionPhase.Connected
            ? $"↓ {Formatters.Rate(snap.DownBps)}  ↑ {Formatters.Rate(snap.UpBps)}  ·  {snap.ActiveProfileName}  ·  {duration}"
            : $"{modeTag}{ksTag}  ·  {_vault.Data.Profiles.Count} {(S.IsRtl ? "کانفیگ" : "configs")}";
        _statusRightText.Text = $"Iran VPN v{AppMeta.Version}" + (IsAdv ? " · ADV" : "");
    }

    private void RenderActiveTab()
    {
        _bodyHost.Content = _activeTab switch
        {
            "home" => BuildHomeView(),
            "configs" => BuildConfigsView(),
            "speed" => BuildSpeedView(),
            _ => BuildSettingsView()
        };
    }

    // ------------------------------------------------------------------
    // TAB 1: HOME — Calm, Minimal, Zero-Scroll Single Screen!
    // ------------------------------------------------------------------
    private Control BuildHomeView()
    {
        var prefs = _vault.Data.Preferences;
        var sel = _vault.Data.Profiles.FirstOrDefault(x => x.Id == prefs.SelectedProfileId);
        var wide = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;

        // Calm page header
        var head = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = S.TabHome, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                new TextBlock { Text = S.IsRtl ? "کنترل سریع و خلوت اتصال" : "One-click secure tunnel control", FontSize = 12, Foreground = P.TextTertiary }
            }
        };

        // Tactile Connect Orb wrapped in clean invisible interactive surface
        _connectOrb = new ConnectOrbControl { Palette = P, Width = wide ? 176 : 152, Height = wide ? 176 : 152, HorizontalAlignment = HorizontalAlignment.Center };
        var orbHost = new Border
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = _connectOrb
        };
        orbHost.PointerEntered += (_, _) => { _connectOrb.IsHovered = true; _connectOrb.InvalidateVisual(); };
        orbHost.PointerExited += (_, _) => { _connectOrb.IsHovered = false; _connectOrb.IsPressed = false; _connectOrb.InvalidateVisual(); };
        orbHost.PointerPressed += (_, _) => { _connectOrb.IsPressed = true; _connectOrb.InvalidateVisual(); };
        orbHost.PointerReleased += async (_, _) =>
        {
            _connectOrb.IsPressed = false;
            _connectOrb.InvalidateVisual();
            await ToggleConnectAsync();
        };

        _homeStatusText = new TextBlock { Text = S.Disconnected, FontSize = 21, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary, HorizontalAlignment = HorizontalAlignment.Center };
        _homeRouteText = new TextBlock { Text = S.IsRtl ? "مستقیم · متصل نیست" : "Direct · Not connected", FontSize = 12.5, Foreground = P.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        var heroCol = new StackPanel
        {
            Spacing = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { orbHost, _homeStatusText, _homeRouteText }
        };

        // Right calm control stack: Active Server Card + Full Tunnel Toggle + 3-Stat Strip (+ Advanced Telemetry only when Advanced Mode ON)
        var serverFam = sel != null ? ProtocolCatalog.ForProtocol(sel.Protocol) : null;
        _homeServerNameText = new TextBlock
        {
            Text = sel?.Name ?? (S.IsRtl ? "کانفیگی انتخاب نشده" : "No server selected"),
            FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _homeServerMetaText = new TextBlock
        {
            Text = sel != null ? $"{sel.Protocol} · {sel.Server}:{sel.Port}" : (S.IsRtl ? "برای افزودن یا انتخاب کلیک کنید" : "Click to choose or add a config"),
            FontSize = 11.5, FontFamily = sel != null ? P.FontMono : P.FontUi, Foreground = P.TextTertiary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        serverRow.Children.Add(MakeProtocolTile(serverFam?.ColorHex ?? "#646979", serverFam?.ShortCode ?? "—", size: 34));
        serverRow.Children.Add(SetCol(new StackPanel { Spacing = 2, Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _homeServerNameText, _homeServerMetaText } }, 1));
        serverRow.Children.Add(SetCol(PrismIcons.Make(S.IsRtl ? "chevron-left" : "chevron-right", 16, P.TextTertiary), 2));

        var serverCard = MakeRaisedCard(serverRow, padding: new Thickness(14, 12), radius: 12);
        serverCard.Cursor = new Cursor(StandardCursorType.Hand);
        serverCard.PointerEntered += (_, _) => serverCard.BorderBrush = P.BorderStrong;
        serverCard.PointerExited += (_, _) => serverCard.BorderBrush = P.BorderDefault;
        serverCard.PointerPressed += (_, _) => OpenQuickServerPicker();

        // Single clean Full Tunnel switch card
        var ftSwitch = MakePrismSwitch(prefs.FullTunnelMode, val =>
        {
            _vault.Update(v => v.Preferences.FullTunnelMode = val);
            UpdateHomeLive(_supervisor.Snapshot);
        });
        var ftGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        ftGrid.Children.Add(MakeIconTile("shield-check", P.Accent, P.AccentSoft, 30));
        ftGrid.Children.Add(SetCol(new StackPanel
        {
            Spacing = 1, Margin = new Thickness(11, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = S.FullTunnel, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                new TextBlock { Text = prefs.FullTunnelMode ? (S.IsRtl ? "عبور کل ترافیک دستگاه از تونل" : "Route all device traffic through VPN") : (S.IsRtl ? "فقط حالت پروکسی سیستم" : "Proxy-only mode for compatible apps"), FontSize = 11.5, Foreground = P.TextTertiary }
            }
        }, 1));
        ftGrid.Children.Add(SetCol(ftSwitch, 2));
        var ftCard = MakeRaisedCard(ftGrid, padding: new Thickness(14, 10), radius: 12);

        // Clean 3-stat horizontal strip (PRISM details-window card rhythm!)
        _homePingText = StatValue("—");
        _homeExitIpText = StatValue("—", mono: true);
        _homeUsedText = StatValue("0 B", mono: true);
        _homeDurationText = StatValue("00:00", mono: true);

        var statsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        statsGrid.Children.Add(SetCol(WithMargin(MakeStatTile(S.Ping, _homePingText), 0, 0, 4, 0), 0));
        statsGrid.Children.Add(SetCol(WithMargin(MakeStatTile(S.ExitIp, _homeExitIpText), 4, 0, 4, 0), 1));
        statsGrid.Children.Add(SetCol(WithMargin(MakeStatTile(S.TotalUsed, _homeUsedText), 4, 0, 0, 0), 2));

        var rightStack = new StackPanel
        {
            Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 440,
            Children = { serverCard, ftCard, statsGrid }
        };

        // ONLY revealed in Advanced Mode (keeps default Home ultra-clean!)
        if (IsAdv)
        {
            _homeEngineAdvText = new TextBlock { Text = "—", FontSize = 11.5, FontFamily = P.FontMono, Foreground = P.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis };
            _homeRxTxAdvText = new TextBlock { Text = "↓ 0 B · ↑ 0 B", FontSize = 11.5, FontFamily = P.FontMono, Foreground = P.TextSecondary };
            var leakBtn = MakeSubtleButton(S.IsRtl ? "تست نشت" : "Leak Check", "shield", async () =>
            {
                var res = await _supervisor.RunLeakCheckAsync();
                ShowModal(S.LeakCheck, new TextBlock
                {
                    Text = $"Active Tunnel: {(res.VpnActive ? "YES" : "NO (Direct)")}\nIPv4 Observed: {res.DirectOrActiveIpv4}\nIPv6 Observed: {res.Ipv6Observed}\n\n{res.Note}",
                    Foreground = P.TextPrimary, FontFamily = P.FontMono, FontSize = 12, TextWrapping = TextWrapping.Wrap
                });
            });
            leakBtn.Margin = new Thickness(14, 0, 0, 0);
            leakBtn.VerticalAlignment = VerticalAlignment.Center;
            _homeRxTxAdvText.TextWrapping = TextWrapping.Wrap;
            var advGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            advGrid.Children.Add(new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = S.IsRtl ? "جزئیات پیشرفته" : "ADVANCED TELEMETRY", FontSize = 10, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.7, Foreground = P.TextTertiary }, _homeEngineAdvText, _homeRxTxAdvText } });
            advGrid.Children.Add(SetCol(leakBtn, 1));
            rightStack.Children.Add(MakeRaisedCard(advGrid, padding: new Thickness(14, 10), radius: 12));
        }

        // Main responsive grid (centered, spacious, zero scrolling!)
        var mainGrid = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (wide)
        {
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition(1.18, GridUnitType.Star));
            heroCol.Margin = new Thickness(0, 0, 18, 0);
            rightStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            rightStack.Margin = new Thickness(12, 0, 0, 0);
            mainGrid.Children.Add(heroCol);
            mainGrid.Children.Add(SetCol(rightStack, 1));
        }
        else
        {
            mainGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            mainGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            heroCol.Margin = new Thickness(0, 8, 0, 18);
            rightStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            mainGrid.Children.Add(heroCol);
            mainGrid.Children.Add(SetRow(rightStack, 1));
        }

        return new DockPanel
        {
            Margin = new Thickness(wide ? 28 : 16, wide ? 22 : 16, wide ? 28 : 16, 18),
            Children =
            {
                SetDock(head, Dock.Top),
                new Border { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = mainGrid }
            }
        };
    }

    private void UpdateHomeLive(ConnectionSnapshot snap)
    {
        var dur = snap.StartedAtMs > 0 ? Formatters.Duration(snap.StartedAtMs) : "00:00";
        UpdateStatusBar(snap, dur);

        // Update sidebar mini speed card
        if (_sideSpeedValText != null) _sideSpeedValText.Text = Formatters.Rate(snap.DownBps);
        if (_sideSpeedPeakText != null) _sideSpeedPeakText.Text = $"{(S.IsRtl ? "آپلود" : "Up")}: {Formatters.Rate(snap.UpBps)} · {Formatters.Bytes(snap.SessionRxBytes + snap.SessionTxBytes)}";
        if (_sideActiveBadgeText != null)
        {
            _sideActiveBadgeText.Text = snap.Phase == ConnectionPhase.Connected ? (S.IsRtl ? "متصل" : "Live") : (S.IsRtl ? "آماده" : "Idle");
            _sideActiveBadgeText.Foreground = snap.Phase == ConnectionPhase.Connected ? P.Success : P.TextTertiary;
        }
        if (_sideStatusText != null)
        {
            _sideStatusText.Text = snap.Phase switch
            {
                ConnectionPhase.Connected => S.Connected,
                ConnectionPhase.Connecting or ConnectionPhase.Preparing or ConnectionPhase.VerifyingTunnel => S.Connecting,
                ConnectionPhase.Reconnecting => S.Reconnecting,
                ConnectionPhase.KillSwitchHold => S.KillSwitchHold,
                ConnectionPhase.Error => S.ErrorState,
                _ => S.Disconnected
            };
        }
        if (_sideSparkline != null)
        {
            _sideSparkline.IsDark = IsDark;
            _sideSparkline.PrimaryColor = snap.Phase == ConnectionPhase.Connected ? P.SuccessColor : P.AccentColor;
            _sideSparkline.PrimarySeries = _supervisor.DownHistory.ToList();
            _sideSparkline.SecondarySeries = _supervisor.UpHistory.ToList();
            _sideSparkline.InvalidateVisual();
        }

        if (_connectOrb == null || _homeStatusText == null) return;

        var (label, stateKey) = snap.Phase switch
        {
            ConnectionPhase.Connected => (S.Connected, "connected"),
            ConnectionPhase.Preparing => (S.Preparing, "connecting"),
            ConnectionPhase.Connecting => (S.Connecting, "connecting"),
            ConnectionPhase.VerifyingTunnel => (S.Verifying, "connecting"),
            ConnectionPhase.Reconnecting => (S.Reconnecting, "connecting"),
            ConnectionPhase.KillSwitchHold => (S.KillSwitchHold, "hold"),
            ConnectionPhase.Error => (S.ErrorState, "error"),
            _ => (S.Disconnected, "disconnected")
        };

        _connectOrb.Palette = P;
        _connectOrb.State = stateKey;
        _connectOrb.InvalidateVisual();

        _homeStatusText.Text = label;
        _homeStatusText.Foreground = stateKey switch
        {
            "connected" => P.Success,
            "connecting" => P.Info,
            "hold" or "error" => P.Danger,
            _ => P.TextPrimary
        };
        if (_homeRouteText != null)
        {
            var rawDetail = string.IsNullOrWhiteSpace(snap.StatusDetail) ? snap.RouteLabel : snap.StatusDetail;
            _homeRouteText.Text = snap.Phase == ConnectionPhase.Disconnected && (rawDetail == "Disconnected" || rawDetail == S.Disconnected)
                ? (S.IsRtl ? "مستقیم · بدون محافظت VPN" : "Direct · Not protected")
                : rawDetail;
        }

        var sel = _vault.Data.Profiles.FirstOrDefault(x => x.Id == _vault.Data.Preferences.SelectedProfileId);
        if (_homeServerNameText != null)
            _homeServerNameText.Text = !string.IsNullOrEmpty(snap.ActiveProfileName) ? snap.ActiveProfileName : (sel?.Name ?? (S.IsRtl ? "کانفیگی انتخاب نشده" : "No server selected"));
        if (_homeServerMetaText != null && sel != null)
            _homeServerMetaText.Text = $"{sel.Protocol} · {sel.Server}:{sel.Port}";
        if (_homePingText != null)
            _homePingText.Text = snap.LatencyMs.HasValue ? $"{snap.LatencyMs} ms" : (sel?.LastLatencyMs.HasValue == true ? $"{sel.LastLatencyMs} ms" : "—");
        if (_homeExitIpText != null)
            _homeExitIpText.Text = string.IsNullOrEmpty(snap.ExitIp) ? "—" : snap.ExitIp;
        if (_homeUsedText != null)
            _homeUsedText.Text = Formatters.Bytes(snap.SessionRxBytes + snap.SessionTxBytes);
        if (_homeDurationText != null)
            _homeDurationText.Text = dur;
        if (_homeEngineAdvText != null)
            _homeEngineAdvText.Text = sel != null ? $"Engine: {(string.IsNullOrEmpty(snap.ActiveEngine) ? ProtocolCatalog.ResolveEffectiveEngine(sel) : snap.ActiveEngine)} · Probe: {(string.IsNullOrEmpty(snap.ProbeType) ? "—" : snap.ProbeType)}" : "—";
        if (_homeRxTxAdvText != null)
            _homeRxTxAdvText.Text = $"↓ {Formatters.Bytes(snap.SessionRxBytes)}  ·  ↑ {Formatters.Bytes(snap.SessionTxBytes)}  ·  Duration {dur}";
    }

    private void OpenQuickServerPicker()
    {
        var sp = new StackPanel { Spacing = 6 };
        if (_vault.Data.Profiles.Count == 0)
        {
            sp.Children.Add(new TextBlock { Text = S.NoConfigSelected, Foreground = P.TextSecondary, Margin = new Thickness(0, 6, 0, 10) });
            sp.Children.Add(MakePrimaryButton(S.AddConfig, "plus", () => { CloseModal(); OpenFamilyPickerModal(); }));
        }
        else
        {
            foreach (var prof in _vault.Data.Profiles)
            {
                var captured = prof;
                var selected = prof.Id == _vault.Data.Preferences.SelectedProfileId;
                var fam = ProtocolCatalog.ForProtocol(prof.Protocol);
                var pingText = prof.LastTestFailed ? "Timeout" : prof.LastLatencyMs.HasValue ? $"{prof.LastLatencyMs} ms" : "—";
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                row.Children.Add(MakeProtocolTile(fam.ColorHex, fam.ShortCode, 28));
                row.Children.Add(SetCol(new StackPanel
                {
                    Spacing = 1, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = prof.Name, FontSize = 13, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = prof.Protocol, FontSize = 11, Foreground = P.TextTertiary }
                    }
                }, 1));
                row.Children.Add(SetCol(new TextBlock { Text = pingText, FontSize = 11.5, FontFamily = P.FontMono, Foreground = prof.LastTestFailed ? P.Danger : prof.LastLatencyMs < 180 ? P.Success : P.TextTertiary, VerticalAlignment = VerticalAlignment.Center }, 2));

                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(9),
                    Background = selected ? P.StateSelected : P.ControlBg,
                    BorderBrush = selected ? P.StateSelectedBorder : P.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Content = row
                };
                btn.Click += (_, _) =>
                {
                    _vault.Update(v => v.Preferences.SelectedProfileId = captured.Id);
                    CloseModal();
                    RenderActiveTab();
                    UpdateHomeLive(_supervisor.Snapshot);
                };
                sp.Children.Add(btn);
            }
        }
        ShowModal(S.ActiveServer, sp);
    }

    // ------------------------------------------------------------------
    // TAB 2: CONFIGS — PRISM-Style Calm Inset Sheet + Segmented Filter
    // ------------------------------------------------------------------
    private Control BuildConfigsView()
    {
        var wide = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;

        _configsSubtitle = new TextBlock { Text = ConfigsSummaryText(), FontSize = 12, Foreground = P.TextTertiary };
        var titleStack = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = S.TabConfigs, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                _configsSubtitle
            }
        };

        var filters = MakeSegmented(
            [("all", S.FilterAll), ("healthy", S.FilterHealthy), ("fav", S.FilterFavorites)],
            _filterMode,
            k => { _filterMode = k; RenderActiveTab(); });

        var densityBtn = MakeIconButton(IsCompact ? "grid" : "list", 15, () =>
        {
            _ui.Density = IsCompact ? "comfortable" : "compact";
            _ui.Save();
            RenderActiveTab();
        }, size: 30, radius: 8, tooltip: IsCompact ? "Comfortable" : "Compact");

        var searchToggleBtn = MakeIconButton("search", 15, () =>
        {
            _searchExpanded = !_searchExpanded;
            if (!_searchExpanded && !string.IsNullOrEmpty(_searchQuery)) _searchQuery = "";
            RenderActiveTab();
            if (_searchExpanded) Dispatcher.UIThread.Post(() => _globalSearchBox?.Focus());
        }, size: 30, radius: 8, tooltip: S.SearchPlaceholder);

        var pingBtn = MakeSubtleButton(S.PingAll, "bolt", StartPingAll);
        var manageBtn = MakeIconButton("menu", 16, OpenManageAllModal, size: 30, radius: 8, tooltip: S.MenuTitle);
        var addBtn = MakePrimaryButton(S.IsRtl ? "افزودن" : "Add", "plus", OpenFamilyPickerModal, height: 30);

        var controlsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (wide)
        {
            controlsRow.Children.Add(filters);
            controlsRow.Children.Add(densityBtn);
            controlsRow.Children.Add(pingBtn);
            controlsRow.Children.Add(manageBtn);
            controlsRow.Children.Add(searchToggleBtn);
            controlsRow.Children.Add(addBtn);
        }
        else
        {
            controlsRow.Children.Add(manageBtn);
            controlsRow.Children.Add(searchToggleBtn);
            controlsRow.Children.Add(addBtn);
        }

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        topRow.Children.Add(titleStack);
        topRow.Children.Add(SetCol(controlsRow, 1));

        var headerStack = new StackPanel { Spacing = 8, Margin = new Thickness(wide ? 22 : 14, 18, wide ? 22 : 14, 10), Children = { topRow } };
        if (!wide)
        {
            var subBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            subBar.Children.Add(filters);
            subBar.Children.Add(SetCol(pingBtn, 1));
            headerStack.Children.Add(subBar);
        }

        if (_searchExpanded || !string.IsNullOrEmpty(_searchQuery))
        {
            _globalSearchBox = new TextBox
            {
                Text = _searchQuery,
                Watermark = S.IsRtl ? "جست‌وجو نام، پروتکل یا سرور..." : "Search name, protocol, or server...",
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = P.TextPrimary,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0)
            };
            _globalSearchBox.TextChanged += (_, _) =>
            {
                _searchQuery = _globalSearchBox.Text ?? "";
                PopulateConfigsList();
            };
            var clearBtn = MakeIconButton("x", 13, () =>
            {
                _searchQuery = "";
                _searchExpanded = false;
                RenderActiveTab();
            }, size: 24, radius: 6);
            headerStack.Children.Add(new Border
            {
                Height = 34, CornerRadius = new CornerRadius(9),
                Background = P.InputBg, BorderBrush = P.InputBorder, BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 6, 0),
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                    Children =
                    {
                        PrismIcons.Make("search", 14, P.TextTertiary),
                        SetCol(new Border { Margin = new Thickness(8, 0, 6, 0), Child = _globalSearchBox }, 1),
                        SetCol(clearBtn, 2)
                    }
                }
            });
        }

        _pingProgressText = new TextBlock { Text = _pingAllStatus, FontSize = 11.5, Foreground = P.Info, IsVisible = !string.IsNullOrEmpty(_pingAllStatus) };
        headerStack.Children.Add(_pingProgressText);

        if (_multiSelectMode)
        {
            var bulkRow = new WrapPanel { Orientation = Orientation.Horizontal, ItemHeight = 30 };
            void AddBulk(Control c) { c.Margin = new Thickness(0, 0, 6, 4); bulkRow.Children.Add(c); }
            AddBulk(new Border
            {
                Padding = new Thickness(9, 4), CornerRadius = new CornerRadius(7), Background = P.AccentSoft,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = S.IsRtl ? $"انتخاب شده: {_selectedIds.Count}" : $"Selected: {_selectedIds.Count}", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = P.Accent }
            });
            AddBulk(MakeSubtleButton(S.IsRtl ? "انتخاب همه" : "Select All", "check-circle", () =>
            {
                foreach (var p in _vault.Data.Profiles) _selectedIds.Add(p.Id);
                RenderActiveTab();
            }));
            AddBulk(MakeSubtleButton(S.IsRtl ? "پاک‌کردن انتخاب" : "Clear", "x", () =>
            {
                _selectedIds.Clear();
                RenderActiveTab();
            }));
            AddBulk(MakeSubtleButton(S.IsRtl ? "پینگ انتخابی‌ها" : "Ping Selected", "bolt", () =>
            {
                var targets = _vault.Data.Profiles.Where(p => _selectedIds.Contains(p.Id)).ToList();
                if (targets.Count == 0) { ShowToast(S.IsRtl ? "کانفیگی انتخاب نشده است." : "No configs selected.", true); return; }
                StartPingTargets(targets);
            }));
            AddBulk(MakeSubtleButton(S.RemoveDuplicates, "copy", OpenRemoveDuplicatesModal));
            AddBulk(MakeDangerButton(S.IsRtl ? $"حذف ({_selectedIds.Count})" : $"Delete ({_selectedIds.Count})", () =>
            {
                if (_selectedIds.Count == 0) { ShowToast(S.IsRtl ? "کانفیگی انتخاب نشده است." : "No configs selected.", true); return; }
                var count = _selectedIds.Count;
                var body = new StackPanel { Spacing = 10 };
                body.Children.Add(new TextBlock
                {
                    Text = S.IsRtl ? $"آیا از حذف {count} کانفیگ انتخاب‌شده مطمئن هستید؟" : $"Delete {count} selected config(s)? This cannot be undone.",
                    Foreground = P.TextPrimary, TextWrapping = TextWrapping.Wrap
                });
                body.Children.Add(MakeDangerButton(S.IsRtl ? "تأیید حذف" : "Confirm Delete", () =>
                {
                    var ids = _selectedIds.ToHashSet();
                    _vault.Update(v =>
                    {
                        v.Profiles.RemoveAll(x => ids.Contains(x.Id));
                        if (ids.Contains(v.Preferences.SelectedProfileId))
                            v.Preferences.SelectedProfileId = v.Profiles.FirstOrDefault()?.Id ?? "";
                    });
                    _selectedIds.Clear();
                    _multiSelectMode = false;
                    CloseModal();
                    BuildShell();
                    ShowToast(S.IsRtl ? $"{count} کانفیگ حذف شد." : $"Deleted {count} config(s).");
                }));
                ShowModal(S.IsRtl ? "حذف گروهی" : "Delete Selected", body);
            }));
            AddBulk(MakeSubtleButton(S.Cancel, "x", () => { _selectedIds.Clear(); _multiSelectMode = false; RenderActiveTab(); }));
            headerStack.Children.Add(bulkRow);
        }

        headerStack.Children.Add(new Border { Height = 1, Background = P.Divider });

        _configsListHost = new StackPanel { Spacing = IsCompact ? 2 : 6, Margin = new Thickness(wide ? 18 : 12, 0, wide ? 18 : 12, 16) };
        PopulateConfigsList();

        return new DockPanel
        {
            Children =
            {
                SetDock(headerStack, Dock.Top),
                new ScrollViewer { Content = _configsListHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            }
        };
    }

    private string ConfigsSummaryText()
    {
        var total = _vault.Data.Profiles.Count;
        var healthy = _vault.Data.Profiles.Count(p => p.LastLatencyMs.HasValue && !p.LastTestFailed);
        return S.IsRtl ? $"{total} کانفیگ ذخیره شده · {healthy} سالم" : $"{total} saved · {healthy} healthy";
    }

    private void PopulateConfigsList()
    {
        if (_configsListHost == null) return;
        _configsListHost.Children.Clear();
        if (_configsSubtitle != null) _configsSubtitle.Text = ConfigsSummaryText();

        var q = _vault.Data.Profiles.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(_searchQuery))
            q = q.Where(p => p.Name.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) || p.Protocol.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) || p.Server.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase));
        if (_filterMode == "healthy") q = q.Where(p => p.LastLatencyMs.HasValue && !p.LastTestFailed);
        if (_filterMode == "fav") q = q.Where(p => p.IsFavorite);

        q = _sortMode switch
        {
            "ping" => q.OrderBy(p => p.LastTestFailed || !p.LastLatencyMs.HasValue ? long.MaxValue : p.LastLatencyMs.Value),
            "name" => q.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "proto" => q.OrderBy(p => p.Protocol),
            _ => q.OrderByDescending(p => p.IsFavorite).ThenByDescending(p => p.LastUsedAt).ThenByDescending(p => p.UpdatedAt)
        };

        var items = q.ToList();
        if (items.Count == 0)
        {
            var empty = new StackPanel
            {
                Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 48, 0, 0),
                Children =
                {
                    MakeIconTile("servers", P.TextTertiary, P.ControlBg, 44),
                    new TextBlock { Text = S.NoConfigSelected, FontSize = 13.5, Foreground = P.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center },
                    MakePrimaryButton(S.AddConfig, "plus", OpenFamilyPickerModal)
                }
            };
            empty.Children[0].HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children[2].HorizontalAlignment = HorizontalAlignment.Center;
            _configsListHost.Children.Add(empty);
            return;
        }

        var selectedId = _vault.Data.Preferences.SelectedProfileId;
        var activeConnId = _supervisor.Snapshot.Phase == ConnectionPhase.Connected ? _supervisor.Snapshot.ActiveProfileId : "";

        foreach (var prof in items)
            _configsListHost.Children.Add(BuildPrismConfigRow(prof, prof.Id == selectedId, prof.Id == activeConnId));
    }

    private Control BuildPrismConfigRow(VpnProfile prof, bool isSelected, bool isLiveConnected)
    {
        var fam = ProtocolCatalog.ForProtocol(prof.Protocol);
        var effEng = ProtocolCatalog.ResolveEffectiveEngine(prof);
        var pingBrush = prof.LastTestFailed ? P.Danger : !prof.LastLatencyMs.HasValue ? P.TextTertiary : prof.LastLatencyMs < 150 ? P.Success : prof.LastLatencyMs < 350 ? P.Warning : P.Danger;
        var pingText = prof.LastTestFailed ? "Timeout" : prof.LastLatencyMs.HasValue ? $"{prof.LastLatencyMs} ms" : "—";

        Control lead = MakeProtocolTile(fam.ColorHex, fam.ShortCode, size: IsCompact ? 24 : 30);
        if (_multiSelectMode)
        {
            var cb = new CheckBox { IsChecked = _selectedIds.Contains(prof.Id), VerticalAlignment = VerticalAlignment.Center };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (cb.IsChecked == true) _selectedIds.Add(prof.Id);
                else _selectedIds.Remove(prof.Id);
                RenderActiveTab();
            };
            lead = cb;
        }

        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (isLiveConnected)
            titleLine.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = P.Success, VerticalAlignment = VerticalAlignment.Center });
        titleLine.Children.Add(new TextBlock { Text = prof.Name, FontSize = IsCompact ? 12.5 : 13, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis });
        if (prof.IsFavorite)
            titleLine.Children.Add(PrismIcons.Make("star", 11, P.Warning, strokeWidth: 2, filled: true));

        var metaText = IsAdv
            ? $"{prof.Protocol} · {effEng} · {prof.Server}:{prof.Port}" + (prof.Quota.Enabled ? $" · {Formatters.Bytes(prof.Quota.UsedTotalBytes)}/{prof.Quota.LimitValue:0.#}{prof.Quota.Unit}" : "")
            : $"{prof.Protocol} · {prof.Server}";

        Control info = IsCompact
            ? titleLine
            : new StackPanel
            {
                Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    titleLine,
                    new TextBlock { Text = metaText, FontSize = 11, FontFamily = IsAdv ? P.FontMono : P.FontUi, Foreground = P.TextTertiary, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            };

        var pingPill = new Border
        {
            Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(5),
            Background = prof.LastTestFailed ? P.DangerSoft : prof.LastLatencyMs.HasValue ? (prof.LastLatencyMs < 150 ? P.SuccessSoft : prof.LastLatencyMs < 350 ? P.WarningSoft : P.DangerSoft) : P.ControlBg,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = pingText, FontSize = 11, FontFamily = P.FontMono, FontWeight = FontWeight.Medium, Foreground = pingBrush }
        };

        var menuBtn = MakeIconButton("more-v", 15, () => OpenProfileActionsModal(prof), size: 28, radius: 7);

        var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        rowGrid.Children.Add(lead);
        rowGrid.Children.Add(SetCol(new Border { Margin = new Thickness(11, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Child = info }, 1));
        rowGrid.Children.Add(SetCol(pingPill, 2));
        rowGrid.Children.Add(SetCol(new Border { Margin = new Thickness(6, 0, 0, 0), Child = menuBtn }, 3));

        var card = new Border
        {
            MinHeight = IsCompact ? 34 : 50,
            Padding = new Thickness(IsCompact ? 10 : 12, IsCompact ? 4 : 8),
            CornerRadius = new CornerRadius(8),
            Background = (_multiSelectMode ? _selectedIds.Contains(prof.Id) : isSelected) ? P.StateSelected : (IsCompact ? Brushes.Transparent : P.SurfaceRaised),
            BorderBrush = (_multiSelectMode ? _selectedIds.Contains(prof.Id) : isSelected) ? P.StateSelectedBorder : (IsCompact ? Brushes.Transparent : P.BorderSubtle),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = rowGrid
        };
        card.PointerEntered += (_, _) => { if (!isSelected && !(_multiSelectMode && _selectedIds.Contains(prof.Id))) card.Background = P.StateHover; };
        card.PointerExited += (_, _) => { if (!isSelected && !(_multiSelectMode && _selectedIds.Contains(prof.Id))) card.Background = IsCompact ? Brushes.Transparent : P.SurfaceRaised; };
        card.PointerPressed += (_, e) =>
        {
            if (e.Source == menuBtn) return;
            if (_multiSelectMode)
            {
                if (!_selectedIds.Add(prof.Id)) _selectedIds.Remove(prof.Id);
                RenderActiveTab();
                return;
            }
            _vault.Update(v => v.Preferences.SelectedProfileId = prof.Id);
            PopulateConfigsList();
            UpdateHomeLive(_supervisor.Snapshot);
        };
        return card;
    }

    private void OpenRemoveDuplicatesModal()
    {
        var dups = ConfigParser.FindDuplicates(_vault.Data.Profiles);
        if (dups.Count == 0) { ShowToast(S.IsRtl ? "کانفیگ تکراری پیدا نشد." : "No duplicate configs found."); return; }
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = S.IsRtl ? $"{dups.Count} کانفیگ تکراری شناسایی شد:" : $"Found {dups.Count} duplicate config(s):",
            Foreground = P.TextPrimary
        });
        body.Children.Add(new TextBlock
        {
            Text = string.Join("\n", dups.Take(10).Select(d => $"• {d.Name} ({d.Protocol})")),
            Foreground = P.TextSecondary, FontSize = 12, FontFamily = P.FontMono
        });
        body.Children.Add(MakeDangerButton(S.IsRtl ? "تأیید حذف تکراری‌ها" : "Confirm Delete Duplicates", () =>
        {
            var ids = dups.Select(x => x.Id).ToHashSet();
            _vault.Update(v =>
            {
                v.Profiles.RemoveAll(x => ids.Contains(x.Id));
                if (ids.Contains(v.Preferences.SelectedProfileId))
                    v.Preferences.SelectedProfileId = v.Profiles.FirstOrDefault()?.Id ?? "";
            });
            _selectedIds.ExceptWith(ids);
            CloseModal();
            RenderActiveTab();
            ShowToast(S.IsRtl ? $"{dups.Count} مورد تکراری حذف شد." : $"Removed {dups.Count} duplicate(s).");
        }));
        ShowModal(S.RemoveDuplicates, body);
    }

    private void OpenManageAllModal()
    {
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(MakeMenuRow(S.PingAll, "bolt", () => { CloseModal(); StartPingAll(); }, highlight: true));
        if (_pingAllCts != null) sp.Children.Add(MakeMenuRow(S.StopPing, "x", () => { _pingAllCts?.Cancel(); CloseModal(); }, danger: true));
        sp.Children.Add(MakeMenuRow(S.SelectFastest, "check-circle", () =>
        {
            var best = _vault.Data.Profiles.Where(p => p.LastLatencyMs.HasValue && !p.LastTestFailed && !p.Quota.IsExhausted).OrderBy(p => p.LastLatencyMs!.Value).FirstOrDefault();
            CloseModal();
            if (best == null) ShowToast("No healthy pinged server found. Run Ping All first.", true);
            else { _vault.Update(v => v.Preferences.SelectedProfileId = best.Id); PopulateConfigsList(); ShowToast($"Selected {best.Name} ({best.LastLatencyMs} ms)"); }
        }));
        sp.Children.Add(MakeMenuRow($"Sort: {_sortMode} (cycle)", "sliders", () =>
        {
            _sortMode = _sortMode switch { "recent" => "ping", "ping" => "name", "name" => "proto", _ => "recent" };
            CloseModal(); PopulateConfigsList(); ShowToast($"Sort: {_sortMode}");
        }));
        sp.Children.Add(MakeMenuRow(S.IsRtl ? "انتخاب گروهی" : "Multi-Select / Bulk Actions", "list", () => { _multiSelectMode = !_multiSelectMode; _selectedIds.Clear(); CloseModal(); RenderActiveTab(); }));
        sp.Children.Add(new Border { Height = 1, Background = P.Divider, Margin = new Thickness(0, 4) });
        sp.Children.Add(MakeMenuRow(S.IsRtl ? $"مدیریت اشتراک‌ها ({_vault.Data.Subscriptions.Count})" : $"Manage Subscriptions ({_vault.Data.Subscriptions.Count})", "link", OpenSubscriptionsModal));
        sp.Children.Add(MakeMenuRow(S.RefreshSubs, "refresh", async () => { CloseModal(); await RefreshSubscriptionsAsync(); }));
        sp.Children.Add(MakeMenuRow(S.BackupExport, "download", async () => { CloseModal(); await ExportBackupAsync(); }));
        sp.Children.Add(MakeMenuRow(S.RestoreImport, "upload", async () => { CloseModal(); await RestoreBackupAsync(); }));
        sp.Children.Add(MakeMenuRow(S.RemoveDuplicates, "trash", OpenRemoveDuplicatesModal));
        ShowModal(S.MenuTitle, sp);
    }

    private void StartPingAll() => StartPingTargets(_vault.Data.Profiles.ToList());

    private void StartPingTargets(List<VpnProfile> list)
    {
        _pingAllCts?.Cancel();
        _pingAllCts = new CancellationTokenSource();
        var ct = _pingAllCts.Token;
        if (list.Count == 0) return;

        _ = Task.Run(async () =>
        {
            await _ping.PingAllAsync(list, (res, done, total) =>
            {
                _vault.Update(v =>
                {
                    var t = v.Profiles.FirstOrDefault(x => x.Id == res.ProfileId);
                    if (t == null) return;
                    t.LastLatencyMs = res.Ok ? res.LatencyMs : null;
                    t.LastTestFailed = !res.Ok;
                    t.LastProbeType = res.ProbeType;
                    t.LastTestDetail = res.Detail;
                    t.LastTestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                });
                Dispatcher.UIThread.Post(() =>
                {
                    _pingAllStatus = $"Testing servers: {done}/{total}...";
                    if (_pingProgressText != null) { _pingProgressText.Text = _pingAllStatus; _pingProgressText.IsVisible = true; }
                    PopulateConfigsList();
                });
            }, ct);

            Dispatcher.UIThread.Post(() =>
            {
                _pingAllStatus = "";
                if (_pingProgressText != null) _pingProgressText.IsVisible = false;
                _pingAllCts = null;
                ShowToast($"Ping finished ({list.Count} server(s)).");
            });
        }, ct);
    }

    private void OpenFamilyPickerModal()
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var fam in ProtocolCatalog.Families)
        {
            var captured = fam;
            var btn = new Button
            {
                Width = 240, Margin = new Thickness(3), Padding = new Thickness(10, 9),
                CornerRadius = new CornerRadius(10),
                Background = P.ControlBg, BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children =
                    {
                        MakeProtocolTile(fam.ColorHex, fam.ShortCode, 28),
                        new TextBlock { Text = S.IsRtl ? fam.NameFa : fam.NameEn, FontSize = 12.5, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            btn.Click += (_, _) => OpenImportMethodsModal(captured);
            wrap.Children.Add(btn);
        }
        ShowModal(S.AddConfig, wrap);
    }

    private void OpenImportMethodsModal(FamilyDescriptor fam)
    {
        var sp = new StackPanel { Spacing = 7 };
        var note = S.IsRtl ? fam.NoteFa : fam.NoteEn;
        if (!string.IsNullOrEmpty(note))
        {
            sp.Children.Add(new Border
            {
                Background = fam.IsLegacyWarning ? P.DangerSoft : P.InfoSoft,
                BorderBrush = fam.IsLegacyWarning ? P.Danger : P.BorderDefault,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9),
                Child = new TextBlock { Text = note, FontSize = 11.5, Foreground = P.TextPrimary, TextWrapping = TextWrapping.Wrap }
            });
        }

        foreach (var method in fam.ImportMethods)
        {
            switch (method)
            {
                case "CLIPBOARD":
                    sp.Children.Add(MakeMenuRow(S.ImportClipboard, "clipboard", async () =>
                    {
                        var text = await (Clipboard?.GetTextAsync() ?? Task.FromResult<string?>(null));
                        if (string.IsNullOrWhiteSpace(text)) { ShowToast("Clipboard is empty.", true); return; }
                        CloseModal();
                        HandleBatchImport(text);
                    }, highlight: true));
                    break;
                case "QR":
                    sp.Children.Add(MakeMenuRow(S.ImportQrImage, "qr", async () =>
                    {
                        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.ImportQrImage, AllowMultiple = false });
                        if (files.Count == 0) return;
                        var decoded = QrCodeCodec.DecodeFromFile(files[0].Path.LocalPath);
                        if (string.IsNullOrWhiteSpace(decoded)) { ShowToast("No readable QR code found in image.", true); return; }
                        CloseModal();
                        HandleBatchImport(decoded);
                    }));
                    sp.Children.Add(MakeMenuRow(S.ImportQr, "edit", () => OpenPasteImportModal(S.ImportQr)));
                    break;
                case "FILE":
                    sp.Children.Add(MakeMenuRow(S.ImportFile, "file", async () =>
                    {
                        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.ImportFile, AllowMultiple = false });
                        if (files.Count == 0) return;
                        var content = await File.ReadAllTextAsync(files[0].Path.LocalPath);
                        CloseModal();
                        HandleBatchImport(content);
                    }));
                    break;
                case "SUBSCRIPTION":
                    sp.Children.Add(MakeMenuRow(S.ImportSubscription, "link", OpenSubscriptionModal));
                    break;
                case "MANUAL":
                    sp.Children.Add(MakeMenuRow(S.AddManual, "sliders", () =>
                    {
                        var draft = ProtocolSpecs.CreateManualDraft(fam.Protocols[0], $"{fam.NameEn} New");
                        OpenEditProfileModal(draft, isNew: true, startAdvanced: true, familyProtocols: fam.Protocols);
                    }));
                    break;
            }
        }
        ShowModal(S.IsRtl ? fam.NameFa : fam.NameEn, sp);
    }

    private void OpenPasteImportModal(string title)
    {
        var box = new TextBox
        {
            AcceptsReturn = true, Height = 136, Watermark = "Paste URI, Base64, JSON, .ovpn, or WireGuard .conf...",
            Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder,
            FontFamily = P.FontMono, FontSize = 12, CornerRadius = new CornerRadius(8)
        };
        ShowModal(title, new StackPanel { Spacing = 12, Children = { box, MakePrimaryButton(S.Save, "check", () => { CloseModal(); HandleBatchImport(box.Text ?? ""); }) } });
    }

    private void OpenSubscriptionModal()
    {
        var nameBox = new TextBox { Text = "Subscription", Watermark = "Subscription name", Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder, CornerRadius = new CornerRadius(8) };
        var urlBox = new TextBox { Watermark = "https://...", Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder, FontFamily = P.FontMono, CornerRadius = new CornerRadius(8) };
        ShowModal(S.ImportSubscription, new StackPanel
        {
            Spacing = 10,
            Children =
            {
                nameBox, urlBox,
                MakePrimaryButton(S.Save, "check", async () =>
                {
                    try
                    {
                        var meta = await ConfigParser.FetchSubscriptionAsync(urlBox.Text ?? "");
                        var sub = new SubscriptionItem { Name = string.IsNullOrWhiteSpace(nameBox.Text) ? meta.Title : nameBox.Text.Trim(), Url = (urlBox.Text ?? "").Trim(), LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                        CloseModal();
                        var added = HandleBatchImport(meta.Body, sub.Id, meta);
                        sub.LastCount = added;
                        _vault.Update(v => v.Subscriptions.Add(sub));
                    }
                    catch (Exception ex) { ShowToast($"Subscription error: {ex.Message}", true); }
                })
            }
        });
    }

    private int HandleBatchImport(string raw, string subId = "", SubscriptionMeta? meta = null)
    {
        var report = ConfigParser.ParseBatch(raw, _vault.Data.Profiles);
        var added = 0;
        var incomplete = new Queue<ImportItem>();
        var subUrls = string.IsNullOrEmpty(subId)
            ? report.Items.Where(x => x.Status == "SUBSCRIPTION_URL").Select(x => x.RawSnippet.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

        _vault.Update(v =>
        {
            foreach (var it in report.Items)
            {
                if (it.Profile != null && !string.IsNullOrEmpty(subId)) it.Profile.SubscriptionId = subId;
                if (it.Profile != null && meta != null)
                {
                    it.Profile.Quota.ServerQuotaTotalBytes = meta.ServerTotal;
                    it.Profile.Quota.ServerQuotaUsedBytes = meta.ServerUsed;
                    it.Profile.Quota.ServerQuotaExpireAt = meta.ServerExpire;
                }
                if (it.Status == "IMPORTED" && it.Profile != null)
                {
                    v.Profiles.Add(it.Profile);
                    if (string.IsNullOrEmpty(v.Preferences.SelectedProfileId)) v.Preferences.SelectedProfileId = it.Profile.Id;
                    added++;
                }
                else if (it.Status == "INCOMPLETE" && it.Profile != null)
                {
                    incomplete.Enqueue(it);
                }
            }
        });

        PopulateConfigsList();
        UpdateHomeLive(_supervisor.Snapshot);

        if (subUrls.Count > 0)
        {
            _ = FetchAndImportSubscriptionUrlsAsync(subUrls);
            if (added == 0 && incomplete.Count == 0 && report.Invalid == 0 && report.Incompatible == 0 && report.Duplicates == 0)
                return 0;
        }

        if (incomplete.Count > 0)
        {
            PromptNextIncomplete(incomplete, added, report);
            return added;
        }
        var reasonHint = report.Items.FirstOrDefault(x => x.Status is "INVALID" or "INCOMPATIBLE")?.Reason;
        ShowToast($"Imported: {added} · Dup: {report.Duplicates} · Invalid: {report.Invalid + report.Incompatible}" + (reasonHint != null ? $" ({reasonHint})" : ""), added == 0 && (report.Invalid + report.Incompatible > 0));
        return added;
    }

    private async Task FetchAndImportSubscriptionUrlsAsync(List<string> urls)
    {
        foreach (var url in urls)
        {
            Dispatcher.UIThread.Post(() => ShowToast(S.IsRtl ? "در حال دریافت اشتراک از لینک..." : "Fetching subscription URL..."));
            try
            {
                var fetched = await ConfigParser.FetchSubscriptionAsync(url);
                SubscriptionItem? sub = null;
                _vault.Update(v =>
                {
                    sub = v.Subscriptions.FirstOrDefault(s => s.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
                    if (sub == null)
                    {
                        sub = new SubscriptionItem
                        {
                            Name = string.IsNullOrWhiteSpace(fetched.Title) ? "Subscription" : fetched.Title,
                            Url = url,
                            LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                        };
                        v.Subscriptions.Add(sub);
                    }
                    else
                    {
                        sub.LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        sub.LastError = "";
                    }
                });
                Dispatcher.UIThread.Post(() =>
                {
                    var count = HandleBatchImport(fetched.Body, sub!.Id, fetched);
                    _vault.Update(v =>
                    {
                        var target = v.Subscriptions.FirstOrDefault(s => s.Id == sub.Id);
                        if (target != null) target.LastCount = count;
                    });
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() => ShowToast($"Subscription fetch failed: {ex.Message}", true));
            }
        }
    }

    private void PromptNextIncomplete(Queue<ImportItem> queue, int added, BatchImportReport report)
    {
        if (queue.Count == 0)
        {
            ShowToast($"Imported: {added} · Dup: {report.Duplicates} · Invalid: {report.Invalid + report.Incompatible}");
            return;
        }
        var next = queue.Dequeue();
        var missing = next.MissingFields?.Select(k => ProtocolSpecs.FieldLabel(k, S.IsRtl)).ToArray() ?? [];
        var banner = S.IsRtl
            ? $"فیلدهای ضروری ناقص است ({string.Join("، ", missing)}). همین‌جا کامل کنید:"
            : $"Missing required field(s): {string.Join(", ", missing)}";
        OpenEditProfileModal(next.Profile!, isNew: true, startAdvanced: false, missingBanner: banner, onCompleted: () => PromptNextIncomplete(queue, added + 1, report));
    }

    private void OpenProfileActionsModal(VpnProfile prof)
    {
        var active = _supervisor.Snapshot.ActiveProfileId == prof.Id && _supervisor.Snapshot.Phase == ConnectionPhase.Connected;
        var fam = ProtocolCatalog.ForProtocol(prof.Protocol);
        var sp = new StackPanel { Spacing = 5 };
        sp.Children.Add(MakeMenuRow(active ? S.Disconnect : S.Connect, "power", async () =>
        {
            CloseModal();
            if (active) await _supervisor.DisconnectAsync();
            else { _vault.Update(v => v.Preferences.SelectedProfileId = prof.Id); await _supervisor.ConnectAsync(prof.Id); }
        }, highlight: true));
        sp.Children.Add(MakeMenuRow(S.EditConfig, "edit", () => OpenEditProfileModal(prof.Clone(), isNew: false, startAdvanced: false, familyProtocols: fam.Protocols)));
        sp.Children.Add(MakeMenuRow(S.Ping, "bolt", async () =>
        {
            CloseModal();
            var res = await _ping.ProbeTcpAsync(prof);
            _vault.Update(v =>
            {
                var t = v.Profiles.FirstOrDefault(x => x.Id == prof.Id);
                if (t == null) return;
                t.LastLatencyMs = res.Ok ? res.LatencyMs : null; t.LastTestFailed = !res.Ok; t.LastProbeType = res.ProbeType; t.LastTestDetail = res.Detail; t.LastTestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            });
            PopulateConfigsList();
            ShowToast($"{prof.Name}: {res.Detail}", !res.Ok);
        }));
        if (active)
            sp.Children.Add(MakeMenuRow(S.TunnelHealth, "activity", async () => { CloseModal(); var r = await _ping.ProbeActiveTunnelAsync(_supervisor, prof.Id); ShowToast(r.Detail, !r.Ok); }));
        sp.Children.Add(MakeMenuRow(S.Favorite, "star", () => { _vault.Update(v => { var t = v.Profiles.FirstOrDefault(x => x.Id == prof.Id); if (t != null) t.IsFavorite = !t.IsFavorite; }); PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeMenuRow(S.Duplicate, "copy", () => { var cp = prof.Clone(); cp.Id = Guid.NewGuid().ToString("N")[..16]; cp.Name += " (Copy)"; _vault.Update(v => v.Profiles.Add(cp)); PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeMenuRow(S.ShareLink, "link", async () => { if (Clipboard != null) await Clipboard.SetTextAsync(ConfigParser.ExportShareLink(prof)); CloseModal(); ShowToast("Share link copied."); }));
        sp.Children.Add(MakeMenuRow(S.ShareQr, "qr", () => OpenQrShareModal(prof)));
        if (prof.Protocol is ProtocolId.L2TP_IPSEC or ProtocolId.IKEV2)
            sp.Children.Add(MakeMenuRow(S.ExportMobileConfig, "file", async () => { CloseModal(); await ExportMobileConfigAsync(prof); }));
        sp.Children.Add(MakeMenuRow(S.Info, "info", () => ShowModal(prof.Name, new TextBlock
        {
            Text = $"Protocol: {prof.Protocol}\nEngine: {ProtocolCatalog.ResolveEffectiveEngine(prof)}\nServer: {prof.Server}:{prof.Port}\nSource: {prof.SourceFormat}\nQuota: {Formatters.Bytes(prof.Quota.UsedTotalBytes)} / {(prof.Quota.Enabled ? prof.Quota.LimitValue + " " + prof.Quota.Unit : "Unlimited")}\nLast Test: {prof.LastTestDetail}",
            Foreground = P.TextPrimary, FontFamily = P.FontMono, FontSize = 12, TextWrapping = TextWrapping.Wrap
        })));
        sp.Children.Add(new Border { Height = 1, Background = P.Divider, Margin = new Thickness(0, 4) });
        sp.Children.Add(MakeMenuRow(S.Delete, "trash", async () =>
        {
            if (_supervisor.Snapshot.ActiveProfileId == prof.Id) await _supervisor.DisconnectAsync();
            _vault.Update(v => v.Profiles.RemoveAll(x => x.Id == prof.Id));
            CloseModal(); BuildShell();
        }, danger: true));
        ShowModal(prof.Name, sp);
    }

    private void OpenQrShareModal(VpnProfile prof)
    {
        var link = ConfigParser.ExportShareLink(prof);
        var png = QrCodeCodec.EncodeToPng(link, 300);
        using var ms = new MemoryStream(png);
        var bmp = new Bitmap(ms);
        ShowModal($"QR · {prof.Name}", new StackPanel
        {
            Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Border { Background = Brushes.White, Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Child = new Image { Source = bmp, Width = 248, Height = 248 } },
                new TextBlock { Text = S.IsRtl ? "با نسخه موبایل Iran VPN اسکن کنید." : "Scan with Iran VPN mobile or compatible client.", FontSize = 12, Foreground = P.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center }
            }
        });
    }

    private void OpenEditProfileModal(VpnProfile draft, bool isNew, bool startAdvanced, string[]? familyProtocols = null, string? missingBanner = null, Action? onCompleted = null)
    {
        var original = draft.Clone();
        var advanced = startAdvanced;
        var container = new StackPanel { Spacing = 10 };

        if (!string.IsNullOrWhiteSpace(missingBanner))
        {
            container.Children.Add(new Border
            {
                Background = P.WarningSoft, BorderBrush = P.Warning, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9),
                Child = new TextBlock { Text = missingBanner, FontSize = 12, Foreground = P.TextPrimary, TextWrapping = TextWrapping.Wrap }
            });
        }

        var variantRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (familyProtocols != null && familyProtocols.Length > 1) container.Children.Add(variantRow);

        var fields = new StackPanel { Spacing = 8 };
        var advSwitch = MakePrismSwitch(advanced, val => { advanced = val; RebuildFields(); });
        var advRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        advRow.Children.Add(new StackPanel
        {
            Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = S.AdvancedMode, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                new TextBlock { Text = S.IsRtl ? "پورت، TLS، SNI، DNS، MTU و محدودیت حجم" : "Port, TLS, SNI, DNS, MTU & data quota", FontSize = 11, Foreground = P.TextTertiary }
            }
        });
        advRow.Children.Add(SetCol(advSwitch, 1));
        container.Children.Add(MakeRaisedCard(advRow, padding: new Thickness(12, 8), radius: 10));
        container.Children.Add(fields);

        void RebuildVariants()
        {
            if (familyProtocols == null || familyProtocols.Length <= 1) return;
            variantRow.Children.Clear();
            foreach (var vp in familyProtocols)
            {
                var captured = vp;
                variantRow.Children.Add(MakeChip(vp, draft.Protocol == vp, () =>
                {
                    draft.Protocol = captured;
                    draft.Port = ProtocolSpecs.DefaultPort(captured);
                    draft.Transport = ProtocolSpecs.DefaultTransport(captured);
                    draft.Tls = ProtocolSpecs.DefaultTls(captured);
                    if (string.IsNullOrEmpty(draft.Method)) draft.Method = ProtocolSpecs.DefaultMethod(captured);
                    RebuildVariants(); RebuildFields();
                }));
            }
        }

        void RebuildFields()
        {
            fields.Children.Clear();
            var pr = draft.Protocol;

            fields.Children.Add(LabeledInput(S.IsRtl ? "نام نمایشی" : "Display Name", draft.Name, v => draft.Name = v));
            fields.Children.Add(LabeledInput((S.IsRtl ? "آدرس سرور" : "Server Host / IP") + " *", draft.Server, v => draft.Server = v, mono: true));

            if (ProtocolSpecs.UsesUsernamePassword(pr))
            {
                var req = ProtocolSpecs.RequiresUsernamePassword(pr, draft);
                fields.Children.Add(LabeledInput((S.IsRtl ? "نام کاربری" : "Username") + (req || pr == ProtocolId.SSH ? " *" : " (opt)"), draft.Username, v => draft.Username = v));
                fields.Children.Add(LabeledInput((S.IsRtl ? "رمز عبور" : "Password") + (req ? " *" : " (opt)"), draft.Password, v => draft.Password = v, isPass: true));
            }
            if (pr == ProtocolId.L2TP_IPSEC) fields.Children.Add(LabeledInput("IPsec PSK *", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true, mono: true));
            if (pr is ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TUIC) fields.Children.Add(LabeledInput("UUID *", draft.Uuid, v => draft.Uuid = v, mono: true));
            if (pr is ProtocolId.TROJAN or ProtocolId.SHADOWSOCKS or ProtocolId.SSR or ProtocolId.HYSTERIA2 or ProtocolId.TUIC) fields.Children.Add(LabeledInput("Password *", draft.Password, v => draft.Password = v, isPass: true, mono: true));
            if (pr == ProtocolId.HYSTERIA) fields.Children.Add(LabeledInput("Auth String *", string.IsNullOrEmpty(draft.AuthStr) ? draft.Password : draft.AuthStr, v => { draft.AuthStr = v; draft.Password = v; }, isPass: true, mono: true));
            if (pr is ProtocolId.SHADOWSOCKS or ProtocolId.SSR) fields.Children.Add(LabeledInput("Cipher / Method *", string.IsNullOrEmpty(draft.Method) ? "aes-256-gcm" : draft.Method, v => draft.Method = v, mono: true));
            if (pr == ProtocolId.WIREGUARD)
            {
                fields.Children.Add(LabeledInput("Private Key *", draft.PrivateKey, v => draft.PrivateKey = v, isPass: true, mono: true));
                fields.Children.Add(LabeledInput("Peer Public Key *", draft.PublicKey, v => draft.PublicKey = v, mono: true));
            }
            if (pr == ProtocolId.MTPROTO) fields.Children.Add(LabeledInput("MTProto Secret *", draft.Secret, v => draft.Secret = v, mono: true));

            if (!advanced)
            {
                fields.Children.Add(new Border
                {
                    Padding = new Thickness(11, 8), CornerRadius = new CornerRadius(8),
                    Background = P.ControlBg, BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = ProtocolSpecs.DefaultsSummary(draft, S.IsRtl), FontSize = 11.5, Foreground = P.TextTertiary, TextWrapping = TextWrapping.Wrap }
                });
                return;
            }

            var engines = ProtocolCatalog.AvailableEnginesFor(pr);
            if (engines.Length > 1)
            {
                var engRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var ek in engines)
                {
                    var cap = ek;
                    engRow.Children.Add(MakeChip(ek, draft.PreferredEngine == ek, () => { draft.PreferredEngine = cap; RebuildFields(); }));
                }
                fields.Children.Add(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = S.Engine, FontSize = 11.5, Foreground = P.TextSecondary }, engRow } });
            }

            fields.Children.Add(LabeledInput("Port", draft.Port.ToString(), v => { if (int.TryParse(v, out var pt)) draft.Port = pt; }, mono: true));
            if (pr is ProtocolId.OPENVPN or ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN)
                fields.Children.Add(LabeledInput("Transport (tcp/udp/ws/grpc/httpupgrade/xhttp)", draft.Transport, v => draft.Transport = v, mono: true));
            if (pr == ProtocolId.OPENCONNECT)
            {
                fields.Children.Add(LabeledInput("Flavor (anyconnect/gp/fortinet/f5/pulse/nc)", draft.OpenConnectFlavor, v => draft.OpenConnectFlavor = v, mono: true));
                fields.Children.Add(LabeledInput("Auth Group (optional)", draft.AuthGroup, v => draft.AuthGroup = v));
                fields.Children.Add(LabeledInput("Session Cookie (optional)", draft.Cookie, v => draft.Cookie = v, isPass: true, mono: true));
            }
            if (pr == ProtocolId.VLESS)
            {
                fields.Children.Add(LabeledInput("Flow (xtls-rprx-vision)", draft.Flow, v => draft.Flow = v, mono: true));
                fields.Children.Add(LabeledInput("REALITY Public Key (pbk)", draft.PublicKey, v => draft.PublicKey = v, mono: true));
                fields.Children.Add(LabeledInput("REALITY Short ID (sid)", draft.ShortId, v => draft.ShortId = v, mono: true));
            }
            if (pr is ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2 or ProtocolId.TUIC or ProtocolId.HTTP_PROXY)
            {
                fields.Children.Add(MakeToggleRow("TLS", draft.Tls, v => draft.Tls = v));
                fields.Children.Add(LabeledInput("SNI", draft.Sni, v => draft.Sni = v, mono: true));
                fields.Children.Add(LabeledInput("Host", draft.Host, v => draft.Host = v, mono: true));
                fields.Children.Add(LabeledInput("Path / ServiceName", draft.Path, v => draft.Path = v, mono: true));
                fields.Children.Add(LabeledInput("Fingerprint (chrome/firefox)", draft.Fingerprint, v => draft.Fingerprint = v, mono: true));
                fields.Children.Add(MakeToggleRow("Allow Insecure TLS (not recommended)", draft.AllowInsecure, v => draft.AllowInsecure = v));
            }
            if (pr == ProtocolId.WIREGUARD)
            {
                fields.Children.Add(LabeledInput("Preshared Key (optional)", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true, mono: true));
                fields.Children.Add(LabeledInput("Address CIDR", draft.Address, v => draft.Address = v, mono: true));
            }
            if (pr == ProtocolId.SSH) fields.Children.Add(LabeledInput("SSH Private Key (PEM optional)", draft.PrivateKey, v => draft.PrivateKey = v, multiline: true, mono: true));
            if (pr is ProtocolId.OPENVPN or ProtocolId.WIREGUARD or ProtocolId.IKEV2 or ProtocolId.OPENCONNECT)
                fields.Children.Add(LabeledInput("Raw Config / CA PEM", draft.RawConfig, v => draft.RawConfig = v, multiline: true, mono: true));
            if (pr != ProtocolId.MTPROTO)
            {
                fields.Children.Add(LabeledInput("DNS (optional)", draft.Dns, v => draft.Dns = v, mono: true));
                fields.Children.Add(LabeledInput("MTU", draft.Mtu.ToString(), v => { if (int.TryParse(v, out var m)) draft.Mtu = m; }, mono: true));
            }

            // Data Usage Limit card
            var qPanel = new StackPanel { Spacing = 7 };
            qPanel.Children.Add(new TextBlock { Text = S.DataQuotaTitle, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary });
            qPanel.Children.Add(MakeToggleRow(S.QuotaEnabled, draft.Quota.Enabled, v => draft.Quota.Enabled = v));
            qPanel.Children.Add(LabeledInput("Limit (e.g. 50)", draft.Quota.LimitValue.ToString("0.#"), v => { if (double.TryParse(v, out var lv)) draft.Quota.LimitValue = lv; }, mono: true));
            var units = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            units.Children.Add(MakeChip("GB", draft.Quota.Unit == "GB", () => { draft.Quota.Unit = "GB"; RebuildFields(); }));
            units.Children.Add(MakeChip("GiB", draft.Quota.Unit == "GiB", () => { draft.Quota.Unit = "GiB"; RebuildFields(); }));
            qPanel.Children.Add(units);
            qPanel.Children.Add(new TextBlock { Text = $"Local: ↓ {Formatters.Bytes(draft.Quota.UsedRxBytes)} · ↑ {Formatters.Bytes(draft.Quota.UsedTxBytes)} · Remaining: {Formatters.Bytes(Math.Max(0, draft.Quota.LimitBytes - draft.Quota.UsedTotalBytes))}", FontSize = 11, FontFamily = P.FontMono, Foreground = P.TextTertiary });
            if (draft.Quota.ServerQuotaTotalBytes.HasValue)
                qPanel.Children.Add(new TextBlock { Text = $"Server Quota: {Formatters.Bytes(draft.Quota.ServerQuotaUsedBytes ?? 0)} / {Formatters.Bytes(draft.Quota.ServerQuotaTotalBytes.Value)}", FontSize = 11, FontFamily = P.FontMono, Foreground = P.Accent });
            qPanel.Children.Add(MakeSubtleButton(S.QuotaReset, "refresh", () => { draft.Quota.UsedRxBytes = 0; draft.Quota.UsedTxBytes = 0; draft.Quota.LimitReached = false; draft.Quota.WarnedThisCycle = false; RebuildFields(); }));
            fields.Children.Add(MakeRaisedCard(qPanel, padding: new Thickness(12, 10), radius: 10));
        }

        // advSwitch callback wired inline via MakePrismSwitch
        RebuildVariants(); RebuildFields();

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(MakePrimaryButton(S.Save, "check", () =>
        {
            if (draft.Port <= 0 || draft.Port > 65535) draft.Port = ProtocolSpecs.DefaultPort(draft.Protocol);
            var missing = ProtocolSpecs.GetMissingRequiredFields(draft);
            if (missing.Count > 0)
            {
                ShowToast($"Required: {string.Join(", ", missing.Select(m => ProtocolSpecs.FieldLabel(m, S.IsRtl)))}", true);
                return;
            }
            if (string.IsNullOrWhiteSpace(draft.Name)) draft.Name = $"{draft.Protocol} {draft.Server.Trim()}";
            draft.Server = draft.Server.Trim();
            draft.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _vault.Update(v =>
            {
                if (isNew) { v.Profiles.Add(draft); v.Preferences.SelectedProfileId = draft.Id; }
                else { var idx = v.Profiles.FindIndex(x => x.Id == draft.Id); if (idx >= 0) v.Profiles[idx] = draft; }
            });
            CloseModal(); PopulateConfigsList(); UpdateHomeLive(_supervisor.Snapshot); ShowToast($"Saved {draft.Name}");
            onCompleted?.Invoke();
        }));
        btns.Children.Add(MakeSubtleButton(S.Revert, "refresh", () => OpenEditProfileModal(original.Clone(), isNew, advanced, familyProtocols, missingBanner, onCompleted)));
        btns.Children.Add(MakeSubtleButton(S.Cancel, "x", () => { CloseModal(); onCompleted?.Invoke(); }));
        container.Children.Add(btns);

        ShowModal(isNew ? $"Add {draft.Protocol}" : $"{S.EditConfig} · {draft.Protocol}", container);
    }

    // ------------------------------------------------------------------
    // TAB 3: SPEED TEST — Minimal Speedtest.net-inspired + Advanced Mode
    // ------------------------------------------------------------------
    private Control BuildSpeedView()
    {
        var wide = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;
        var tunnelUp = _supervisor.Snapshot.Phase == ConnectionPhase.Connected;
        var isFullTun = tunnelUp && _supervisor.Snapshot.IsFullTunnelActive;
        var showDirect = _speedDirectRoute && tunnelUp && !isFullTun;

        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        titleRow.Children.Add(new TextBlock { Text = S.TabSpeed, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
        titleRow.Children.Add(SetCol(MakePillToggle(S.IsRtl ? "حالت پیشرفته" : "Advanced Mode", _speedAdvancedMode, () =>
        {
            _speedAdvancedMode = !_speedAdvancedMode;
            RenderActiveTab();
        }), 1));

        _speedGauge = new SpeedGaugeControl
        {
            Width = 236, Height = 236,
            IsDark = IsDark, AccentStart = P.AccentSolidColor, AccentEnd = P.AccentPartnerColor,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _speedStageText = new TextBlock { Text = S.IsRtl ? "آماده تست واقعی (M-Lab / Cloudflare HTTPS)" : "Ready · Legal Open Engines (M-Lab / Cloudflare HTTPS)", FontSize = 12, Foreground = P.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _speedRouteText = new TextBlock
        {
            Text = showDirect
                ? (S.IsRtl ? "مسیر: مستقیم (IP واقعی شما نمایش داده می‌شود!)" : "Route: Direct (Real IP Exposed!)")
                : tunnelUp
                    ? $"{S.Route}: VPN ({_supervisor.Snapshot.ActiveProfileName})"
                    : (S.IsRtl ? "مسیر: اینترنت مستقیم (VPN خاموش)" : "Route: Direct Internet (VPN Off)"),
            FontSize = 11.5, FontWeight = FontWeight.Medium,
            Foreground = showDirect ? P.Warning : (tunnelUp ? P.Success : P.TextSecondary)
        };
        var routePill = new Border
        {
            Padding = new Thickness(11, 4), CornerRadius = new CornerRadius(999),
            Background = showDirect ? P.WarningSoft : (tunnelUp ? P.SuccessSoft : P.ControlBg),
            BorderBrush = showDirect ? P.Warning : P.BorderSubtle, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _speedRouteText
        };

        _speedDlVal = StatValue("— Mbps", mono: true);
        _speedUlVal = StatValue("— Mbps", mono: true);
        _speedPingVal = StatValue("— ms", mono: true);
        _speedJitterVal = StatValue(
            (_lastMeasuredJitter.HasValue || _lastMeasuredLoss.HasValue)
                ? $"{_lastMeasuredJitter?.ToString("0.#") ?? "—"} ms / {_lastMeasuredLoss?.ToString("0") ?? "—"}%"
                : "—",
            mono: true);

        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        stats.Children.Add(SetCol(WithMargin(MakeStatTile(S.Download, _speedDlVal), 0, 0, 4, 0), 0));
        stats.Children.Add(SetCol(WithMargin(MakeStatTile(S.Upload, _speedUlVal), 4, 0, 4, 0), 1));
        stats.Children.Add(SetCol(WithMargin(MakeStatTile(S.Ping, _speedPingVal), 4, 0, 0, 0), 2));

        _speedStartBtn = MakePrimaryButton(_speed.IsRunning ? S.StopTest : S.StartTest, _speed.IsRunning ? "x" : "bolt", async () =>
        {
            if (_speed.IsRunning) { _speed.Stop(); return; }
            _speedStartBtn!.Content = S.StopTest;
            var res = await _speed.RunAsync(
                _supervisor, _vault, _quota,
                _selectedSpeedServer,
                forceDirect: _speedDirectRoute,
                customUrl: _vault.Data.Preferences.SpeedTestCustomUrl);
            if (res != null)
            {
                _lastMeasuredJitter = res.JitterMs;
                _lastMeasuredLoss = res.PacketLossPercent;
            }
            RenderActiveTab();
        }, height: 40);
        _speedStartBtn.HorizontalAlignment = HorizontalAlignment.Center;
        _speedStartBtn.Padding = new Thickness(32, 0);

        var contentStack = new StackPanel
        {
            Spacing = 14, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(wide ? 26 : 14, 20, wide ? 26 : 14, 22),
            Children = { titleRow, routePill, _speedGauge, _speedStageText, _speedStartBtn, stats }
        };

        if (_speedAdvancedMode)
        {
            contentStack.Children.Add(new Border { Height = 1, Background = P.Divider, Margin = new Thickness(0, 4) });

            // Route selector (default VPN active; Direct shows explicit real-IP exposure warning)
            var routeRow = new WrapPanel { Orientation = Orientation.Horizontal };
            var vpnChip = MakeChip(S.IsRtl ? "از طریق VPN (پیش‌فرض)" : "Through VPN (Default)", !_speedDirectRoute, () => { _speedDirectRoute = false; RenderActiveTab(); });
            vpnChip.Margin = new Thickness(0, 0, 6, 4);
            var dirChip = MakeChip(S.IsRtl ? "مستقیم (هشدار افشای IP)" : "Direct (Exposes Real IP)", _speedDirectRoute, () => { _speedDirectRoute = true; RenderActiveTab(); });
            dirChip.Margin = new Thickness(0, 0, 6, 4);
            routeRow.Children.Add(vpnChip);
            routeRow.Children.Add(dirChip);
            contentStack.Children.Add(MakeSectionLabel(S.IsRtl ? "مسیر تست سرعت" : "TEST ROUTE"));
            contentStack.Children.Add(routeRow);

            if (_speedDirectRoute)
            {
                var warnMsg = isFullTun
                    ? (S.IsRtl ? "حالت Full Tunnel (TUN) فعال است؛ سیستم‌عامل تمام ترافیک را از تونل عبور می‌دهد. برای تست واقعی مستقیم، VPN را قطع کنید." : "Full Tunnel (TUN) is active at OS routing level; disconnect VPN for a true Direct test.")
                    : (S.IsRtl ? "هشدار: مسیر Direct پراکسی VPN را دور می‌زند و IP واقعی شما برای سرور تست آشکار می‌شود." : "Warning: Direct route bypasses the VPN proxy and exposes your real IP address to the test server.");
                contentStack.Children.Add(new Border
                {
                    Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(9),
                    Background = P.WarningSoft, BorderBrush = P.Warning, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = warnMsg, FontSize = 11.5, Foreground = P.TextPrimary, TextWrapping = TextWrapping.Wrap }
                });
            }

            // Server selector + custom HTTPS server URL
            contentStack.Children.Add(MakeSectionLabel(S.IsRtl ? "سرور تست سرعت (رسمی / باز)" : "SPEED TEST SERVER"));
            var serverWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var opt in SpeedTestService.Servers)
            {
                var cap = opt.Id;
                var ch = MakeChip(opt.Label, _selectedSpeedServer == opt.Id, () => { _selectedSpeedServer = cap; RenderActiveTab(); });
                ch.Margin = new Thickness(0, 0, 6, 6);
                serverWrap.Children.Add(ch);
            }
            contentStack.Children.Add(serverWrap);

            if (_selectedSpeedServer == "custom")
            {
                var customBox = new TextBox
                {
                    Text = _vault.Data.Preferences.SpeedTestCustomUrl,
                    Watermark = "https://example.com/10mb.bin",
                    Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder,
                    FontFamily = P.FontMono, FontSize = 12, CornerRadius = new CornerRadius(8)
                };
                customBox.TextChanged += (_, _) => _vault.Update(v => v.Preferences.SpeedTestCustomUrl = customBox.Text ?? "");
                contentStack.Children.Add(customBox);
            }

            // Jitter & Packet Loss ONLY when actually measured
            if (_lastMeasuredJitter.HasValue || _lastMeasuredLoss.HasValue)
            {
                contentStack.Children.Add(MakeStatTile($"{S.Jitter} / {S.PacketLoss} (HTTP Probes)", _speedJitterVal));
            }
            else
            {
                contentStack.Children.Add(new TextBlock
                {
                    Text = S.IsRtl ? "جیتر و افت بسته فقط پس از اندازه‌گیری واقعی نمایش داده می‌شوند." : "Jitter & HTTP probe loss appear only after real measurement.",
                    FontSize = 11.5, Foreground = P.TextTertiary
                });
            }

            // History
            var histPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
            histPanel.Children.Add(new TextBlock { Text = S.History, FontSize = 11, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.7, Foreground = P.TextTertiary, Margin = new Thickness(2, 0, 2, 4) });
            if (_vault.Data.Preferences.SpeedTestHistory.Count == 0)
            {
                histPanel.Children.Add(new TextBlock { Text = S.IsRtl ? "هنوز نتیجه‌ای ثبت نشده است." : "No speed tests recorded yet.", FontSize = 12, Foreground = P.TextTertiary, Margin = new Thickness(2, 2) });
            }
            else
            {
                foreach (var h in _vault.Data.Preferences.SpeedTestHistory.Take(8))
                {
                    var ts = DateTimeOffset.FromUnixTimeMilliseconds(h.TimestampMs).ToLocalTime().ToString("MM-dd HH:mm");
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                    row.Children.Add(new Border
                    {
                        Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(5),
                        Background = h.VpnActive ? P.SuccessSoft : P.ControlBg,
                        Child = new TextBlock { Text = h.VpnActive ? "VPN" : "Direct", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = h.VpnActive ? P.Success : P.TextTertiary }
                    });
                    row.Children.Add(SetCol(new TextBlock
                    {
                        Text = $"↓ {h.DownloadMbps:0.0}  ↑ {h.UploadMbps:0.0} Mbps  ·  {h.PingMs?.ToString("0.#") ?? "—"} ms",
                        FontSize = 12, FontFamily = P.FontMono, Foreground = P.TextPrimary, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center
                    }, 1));
                    row.Children.Add(SetCol(new TextBlock { Text = $"{h.ServerName} · {ts}", FontSize = 11, Foreground = P.TextTertiary, VerticalAlignment = VerticalAlignment.Center }, 2));
                    histPanel.Children.Add(MakeRaisedCard(row, padding: new Thickness(12, 8), radius: 9));
                }
            }
            contentStack.Children.Add(histPanel);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = contentStack
        };
    }

    private void UpdateSpeedUi(SpeedProgress p)
    {
        if (_speedGauge != null) { _speedGauge.Mbps = p.LiveMbps; _speedGauge.Caption = p.Stage.Contains("Up") ? "Upload Mbps" : "Mbps"; }
        if (_speedStageText != null) _speedStageText.Text = $"{p.Stage} · {p.EngineName}" + (string.IsNullOrEmpty(p.ExitIp) ? "" : $" · IP {p.ExitIp}");
        if (_speedDlVal != null) _speedDlVal.Text = $"{p.DownloadMbps:0.0} Mbps";
        if (_speedUlVal != null) _speedUlVal.Text = $"{p.UploadMbps:0.0} Mbps";
        if (_speedPingVal != null) _speedPingVal.Text = $"{p.PingMs?.ToString("0.#") ?? "—"} ms";
        if (_speedJitterVal != null && (p.JitterMs.HasValue || p.PacketLossPercent.HasValue))
            _speedJitterVal.Text = $"{p.JitterMs?.ToString("0.#") ?? "—"} ms / {p.PacketLossPercent?.ToString("0") ?? "—"}%";
        if (_speedRouteText != null) _speedRouteText.Text = $"{S.Route}: {p.RouteLabel}";
    }

    // ------------------------------------------------------------------
    // TAB 4: SETTINGS — Minimal Essentials + Explicit Advanced Mode Gate
    // ------------------------------------------------------------------
    private Control BuildSettingsView()
    {
        var pref = _vault.Data.Preferences;
        var wide = (Bounds.Width > 0 ? Bounds.Width : Width) >= 820;
        var sp = new StackPanel { Spacing = 14, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(wide ? 26 : 14, 20, wide ? 26 : 14, 28) };

        sp.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = S.TabSettings, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                new TextBlock { Text = S.IsRtl ? "تنظیمات اصلی به صورت خلوت؛ گزینه‌های تخصصی در Advanced Mode." : "Calm defaults — toggle Advanced Mode below for technical tuning.", FontSize = 12, Foreground = P.TextTertiary }
            }
        });

        // PRISM Appearance: 3 Visual Theme Cards
        var themeCards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        themeCards.Children.Add(SetCol(WithMargin(MakeThemePreviewCard("light", S.LightMode, !IsDark), 0, 0, 5, 0), 0));
        themeCards.Children.Add(SetCol(WithMargin(MakeThemePreviewCard("dark", S.DarkOled, IsDark && !IsMatte), 5, 0, 5, 0), 1));
        themeCards.Children.Add(SetCol(WithMargin(MakeThemePreviewCard("matte", S.MatteMode, IsDark && IsMatte), 5, 0, 0, 0), 2));

        // PRISM 6 Accent Swatches
        var swatchRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var ac in PrismPalette.Accents)
        {
            var cap = ac;
            var active = _ui.Accent == ac.Key;
            var dotColor = Color.Parse(IsDark ? ac.DarkSolid : ac.LightSolid);
            var dot = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(dotColor),
                BorderBrush = active ? P.TextPrimary : PrismPalette.Alpha("#FFFFFF", 40),
                BorderThickness = new Thickness(active ? 2 : 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = active ? PrismIcons.Make("check", 13, PrismPalette.Solid(IsDark ? ac.DarkOnSolid : ac.LightOnSolid), strokeWidth: 2.5) : null
            };
            var swBtn = new Button
            {
                Background = Brushes.Transparent, Padding = new Thickness(6, 4), CornerRadius = new CornerRadius(8),
                Cursor = new Cursor(StandardCursorType.Hand),
                Margin = new Thickness(0, 0, 6, 0),
                Content = new StackPanel
                {
                    Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { dot, new TextBlock { Text = S.IsRtl ? ac.LabelFa : ac.LabelEn, FontSize = 10.5, Foreground = active ? P.TextPrimary : P.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center } }
                }
            };
            swBtn.Click += (_, _) => { _ui.Accent = cap.Key; _ui.Save(); BuildShell(); };
            swatchRow.Children.Add(swBtn);
        }

        // Language & Density segmented row
        var langSeg = MakeSegmented([("en", "English"), ("fa", "فارسی (RTL)")], pref.Language, v =>
        {
            _vault.Update(x => x.Preferences.Language = v);
            BuildShell();
        });
        var densSeg = MakeSegmented([("comfortable", S.IsRtl ? "راحت" : "Comfortable"), ("compact", S.IsRtl ? "فشرده" : "Compact")], _ui.Density, v =>
        {
            _ui.Density = v; _ui.Save(); RenderActiveTab();
        });

        var prefsRow = new Grid { ColumnDefinitions = new ColumnDefinitions(wide ? "*,*" : "*"), RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto") };
        var langBox = new StackPanel { Spacing = 5, Margin = wide ? new Thickness(0, 0, 7, 0) : new Thickness(0, 0, 0, 8), Children = { new TextBlock { Text = S.Language, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary }, langSeg } };
        var densBox = new StackPanel { Spacing = 5, Margin = wide ? new Thickness(7, 0, 0, 0) : new Thickness(0), Children = { new TextBlock { Text = S.IsRtl ? "تراکم فهرست" : "Row Density", FontSize = 12, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary }, densSeg } };
        prefsRow.Children.Add(langBox);
        if (wide) prefsRow.Children.Add(SetCol(densBox, 1)); else prefsRow.Children.Add(SetRow(densBox, 1));

        sp.Children.Add(SectionLabel(S.Theme));
        sp.Children.Add(MakeRaisedCard(new StackPanel
        {
            Spacing = 14,
            Children =
            {
                themeCards,
                new Border { Height = 1, Background = P.Divider },
                new StackPanel { Spacing = 6, Children = { new TextBlock { Text = S.IsRtl ? "رنگ تاکیدی (Accent)" : "Accent Colour", FontSize = 12, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary }, swatchRow } },
                new Border { Height = 1, Background = P.Divider },
                prefsRow,
                MakeInlineToggleRow(S.IsRtl ? "کاهش انیمیشن (Reduce Motion)" : "Reduce Motion", _ui.ReduceMotion, v => { _ui.ReduceMotion = v; _ui.Save(); BuildShell(); })
            }
        }, padding: new Thickness(16), radius: 12));

        // Essential Protection (calm, only 3 everyday toggles!)
        sp.Children.Add(SectionLabel(S.IsRtl ? "امنیت پایه" : "Protection"));
        sp.Children.Add(MakeRaisedCard(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                MakeInlineToggleRow(S.KillSwitchSetting, pref.KillSwitchHold, v => _vault.Update(x => x.Preferences.KillSwitchHold = v)),
                new Border { Height = 1, Background = P.Divider },
                MakeInlineToggleRow(S.AutoReconnect, pref.AutoReconnect, v => _vault.Update(x => x.Preferences.AutoReconnect = v)),
                new Border { Height = 1, Background = P.Divider },
                MakeInlineToggleRow(S.MlabConsent, pref.MlabConsentGiven, v => _vault.Update(x => x.Preferences.MlabConsentGiven = v))
            }
        }, padding: new Thickness(16, 12), radius: 12));

        // Explicit Advanced Mode Gate Card
        var advSwitch = MakePrismSwitch(IsAdv, val => { _ui.AdvancedUiMode = val; _ui.Save(); BuildShell(); });
        var advGateRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        advGateRow.Children.Add(MakeIconTile("sliders", P.Accent, P.AccentSoft, 32));
        advGateRow.Children.Add(SetCol(new StackPanel
        {
            Spacing = 2, Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = S.AdvancedMode, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary },
                new TextBlock { Text = S.IsRtl ? "نمایش DNS، MTU، شبکه محلی، سلامت موتورها، تست نشت، لاگ‌ها و حذف دیتابیس" : "Show DNS, MTU, LAN bypass, engine diagnostics, driver repair, leak check & logs", FontSize = 11.5, Foreground = P.TextTertiary, TextWrapping = TextWrapping.Wrap }
            }
        }, 1));
        advGateRow.Children.Add(SetCol(advSwitch, 2));
        var advCard = MakeRaisedCard(advGateRow, padding: new Thickness(16, 12), radius: 12);
        advCard.BorderBrush = IsAdv ? P.AccentBorder : P.BorderDefault;
        sp.Children.Add(advCard);

        // ADVANCED SECTION (completely hidden when Advanced Mode is OFF!)
        if (IsAdv)
        {
            sp.Children.Add(SectionLabel(S.IsRtl ? "تنظیمات تخصصی شبکه" : "Network Tuning (Advanced)"));
            var dnsBox = new TextBox { Text = pref.GlobalDns, Watermark = "1.1.1.1,9.9.9.9", Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder, FontFamily = P.FontMono, CornerRadius = new CornerRadius(8) };
            dnsBox.LostFocus += (_, _) => _vault.Update(v => v.Preferences.GlobalDns = dnsBox.Text?.Trim() ?? "1.1.1.1");
            var mtuBox = new TextBox { Text = pref.GlobalMtu.ToString(), Watermark = "1420", Background = P.InputBg, Foreground = P.TextPrimary, BorderBrush = P.InputBorder, FontFamily = P.FontMono, CornerRadius = new CornerRadius(8) };
            mtuBox.LostFocus += (_, _) => { if (int.TryParse(mtuBox.Text, out var m)) _vault.Update(v => v.Preferences.GlobalMtu = Math.Clamp(m, 1280, 9000)); };
            var netGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            netGrid.Children.Add(new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 6, 0), Children = { new TextBlock { Text = S.GlobalDns, FontSize = 12, Foreground = P.TextSecondary }, dnsBox } });
            netGrid.Children.Add(SetCol(new StackPanel { Spacing = 4, Margin = new Thickness(6, 0, 0, 0), Children = { new TextBlock { Text = S.GlobalMtu, FontSize = 12, Foreground = P.TextSecondary }, mtuBox } }, 1));

            sp.Children.Add(MakeRaisedCard(new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    netGrid,
                    new Border { Height = 1, Background = P.Divider },
                    MakeInlineToggleRow(S.BypassLan, pref.BypassLan, v => _vault.Update(x => x.Preferences.BypassLan = v))
                }
            }, padding: new Thickness(16, 12), radius: 12));

            // Engines & Drivers
            sp.Children.Add(SectionLabel(S.EnginesTitle));
            var engPanel = new StackPanel { Spacing = 7 };
            foreach (var item in DependencyVerifier.InspectAll())
            {
                var dotC = item.Status == "OK" ? P.Success : item.Status == "WARN" ? P.Warning : P.Danger;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
                row.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = dotC, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                row.Children.Add(SetCol(new TextBlock { Text = $"{item.Name}", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = P.TextPrimary, Margin = new Thickness(0, 0, 8, 0) }, 1));
                row.Children.Add(SetCol(new TextBlock { Text = item.Detail, FontSize = 11.5, FontFamily = P.FontMono, Foreground = P.TextTertiary, TextWrapping = TextWrapping.Wrap }, 2));
                engPanel.Children.Add(row);
            }
            var engActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            engActions.Children.Add(MakeSubtleButton(S.RepairDrivers, "wrench", async () =>
            {
                var (_, msg) = await DependencyVerifier.RepairWindowsDriversAsync();
                ShowToast(msg);
                RenderActiveTab();
            }));
            engActions.Children.Add(MakePrimaryButton(S.LeakCheck, "shield-check", async () =>
            {
                var res = await _supervisor.RunLeakCheckAsync();
                ShowModal(S.LeakCheck, new TextBlock
                {
                    Text = $"Active Tunnel: {(res.VpnActive ? "YES" : "NO (Direct)")}\nIPv4 Observed: {res.DirectOrActiveIpv4}\nIPv6 Observed: {res.Ipv6Observed}\n\n{res.Note}",
                    Foreground = P.TextPrimary, FontFamily = P.FontMono, FontSize = 12, TextWrapping = TextWrapping.Wrap
                });
            }, height: 30));
            engPanel.Children.Add(engActions);
            sp.Children.Add(MakeRaisedCard(engPanel, padding: new Thickness(16, 12), radius: 12));

            // Storage & Redacted Logs
            sp.Children.Add(SectionLabel(S.Diagnostics));
            sp.Children.Add(MakeRaisedCard(new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = $"{S.StorageLocation}: {_vault.DataDir} ({_vault.LastLoadStatus} · {AppPaths.StorageNote})", FontSize = 11.5, FontFamily = P.FontMono, Foreground = P.Accent, TextWrapping = TextWrapping.Wrap },
                    new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                        Children =
                        {
                            new TextBlock { Text = S.Diagnostics, FontSize = 12.5, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary, VerticalAlignment = VerticalAlignment.Center },
                            SetCol(MakeSubtleButton(S.ClearLogs, "trash", () => { _supervisor.ClearLogs(); RenderActiveTab(); }), 1)
                        }
                    },
                    new TextBox
                    {
                        Text = string.Join("\n", _supervisor.GetLogs().TakeLast(40).Select(l => l.ToString())) is { Length: > 0 } lt ? lt : "No logs yet.",
                        IsReadOnly = true, AcceptsReturn = true, Height = 126, FontSize = 11, FontFamily = P.FontMono,
                        Background = P.InputBg, Foreground = P.TextSecondary, BorderBrush = P.InputBorder, CornerRadius = new CornerRadius(8)
                    },
                    new TextBlock { Text = $"{S.PrivacyNote}\n{KillSwitchGuard.PlatformNote()}", FontSize = 11, Foreground = P.TextTertiary, TextWrapping = TextWrapping.Wrap }
                }
            }, padding: new Thickness(16, 12), radius: 12));

            // Danger Zone
            var wipeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            wipeRow.Children.Add(new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = S.WipeVault, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = P.Danger }, new TextBlock { Text = S.IsRtl ? "حذف دائمی تمامی کانفیگ‌ها و تنظیمات محلی" : "Permanently remove all saved profiles and local state", FontSize = 11, Foreground = P.TextTertiary } } });
            wipeRow.Children.Add(SetCol(MakeDangerButton(S.WipeVault, async () => { await _supervisor.DisconnectAsync(); _vault.WipeAll(); ShowToast("Local vault wiped."); BuildShell(); }), 1));
            sp.Children.Add(MakeRaisedCard(wipeRow, padding: new Thickness(16, 12), radius: 12));
        }

        // Honest compact footer notice
        sp.Children.Add(new TextBlock
        {
            Text = $"{S.PreReleaseBanner} · {AppMeta.RepoUrl}",
            FontSize = 11, Foreground = P.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0)
        });

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }

    private Control MakeThemePreviewCard(string mode, string label, bool active)
    {
        var bg = mode == "light" ? "#ECEEF4" : mode == "matte" ? "#111319" : "#07080B";
        var sb = mode == "light" ? "#FFFFFF" : mode == "matte" ? "#161822" : "#14151C";
        var sheet = mode == "light" ? "#FBFBFD" : "#0D0E13";
        var bar = mode == "light" ? "#CBD5E1" : "#262836";

        var mock = new Border
        {
            Height = 62, CornerRadius = new CornerRadius(8), Background = PrismPalette.Solid(bg),
            Padding = new Thickness(5), BorderBrush = PrismPalette.Alpha(mode == "light" ? "#101428" : "#FFFFFF", 24), BorderThickness = new Thickness(1),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*"),
                Children =
                {
                    new Border { CornerRadius = new CornerRadius(4), Background = PrismPalette.Solid(sb), Margin = new Thickness(0, 0, 2, 0) },
                    SetCol(new Border
                    {
                        CornerRadius = new CornerRadius(4), Background = PrismPalette.Solid(sheet), Padding = new Thickness(6), Margin = new Thickness(2, 0, 0, 0),
                        Child = new StackPanel
                        {
                            Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new Border { Height = 5, Width = 38, CornerRadius = new CornerRadius(2), Background = P.AccentSolid, HorizontalAlignment = HorizontalAlignment.Left },
                                new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = PrismPalette.Solid(bar) },
                                new Border { Height = 4, Width = 48, CornerRadius = new CornerRadius(2), Background = PrismPalette.Solid(bar), HorizontalAlignment = HorizontalAlignment.Left }
                            }
                        }
                    }, 1)
                }
            }
        };

        var card = new Border
        {
            Padding = new Thickness(6), CornerRadius = new CornerRadius(11),
            Background = active ? P.AccentSofter : P.ControlBg,
            BorderBrush = active ? P.AccentBorder : P.BorderSubtle,
            BorderThickness = new Thickness(active ? 1.5 : 1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    mock,
                    new TextBlock { Text = label, FontSize = 11.5, FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium, Foreground = active ? P.TextPrimary : P.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center }
                }
            }
        };
        card.PointerPressed += (_, _) =>
        {
            _vault.Update(v =>
            {
                v.Preferences.ThemeMode = mode == "light" ? "light" : "dark";
                v.Preferences.MatteLowPowerMode = mode == "matte";
            });
            BuildShell();
        };
        return card;
    }

    // ------------------------------------------------------------------
    // ACTIONS & SHARED PRISM COMPONENT BUILDERS
    // ------------------------------------------------------------------
    private async Task ToggleConnectAsync()
    {
        var snap = _supervisor.Snapshot;
        if (snap.Phase is ConnectionPhase.Connected or ConnectionPhase.Connecting or ConnectionPhase.Preparing or ConnectionPhase.VerifyingTunnel or ConnectionPhase.KillSwitchHold or ConnectionPhase.Reconnecting)
        {
            await _supervisor.DisconnectAsync();
            return;
        }
        var selId = _vault.Data.Preferences.SelectedProfileId;
        if (string.IsNullOrEmpty(selId))
        {
            _activeTab = "configs"; BuildShell(); ShowToast(S.NoConfigSelected, true); return;
        }
        await _supervisor.ConnectAsync(selId);
    }

    private Control MakeSectionLabel(string text) => new TextBlock
    {
        Text = text, FontSize = 10.5, FontWeight = FontWeight.SemiBold,
        LetterSpacing = 0.7, Foreground = P.TextTertiary, Margin = new Thickness(2, 4, 2, 0)
    };

    private void OpenSubscriptionsModal()
    {
        var subs = _vault.Data.Subscriptions.ToList();
        var sp = new StackPanel { Spacing = 8 };
        if (subs.Count == 0)
        {
            sp.Children.Add(new TextBlock
            {
                Text = S.IsRtl ? "هیچ اشتراکی ذخیره نشده است." : "No subscriptions saved yet. Paste a subscription URL via Clipboard or Add → Subscription.",
                FontSize = 12.5, Foreground = P.TextSecondary, TextWrapping = TextWrapping.Wrap
            });
            sp.Children.Add(MakePrimaryButton(S.ImportSubscription, "link", OpenSubscriptionModal));
            ShowModal(S.IsRtl ? "مدیریت اشتراک‌ها" : "Manage Subscriptions", sp);
            return;
        }

        foreach (var sub in subs)
        {
            var captured = sub;
            var exclusiveCount = _vault.Data.Profiles.Count(p => p.SubscriptionId == sub.Id);
            var keptCount = _vault.Data.Profiles.Count - exclusiveCount;

            var info = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = sub.Name, FontSize = 13, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary },
                    new TextBlock { Text = sub.Url, FontSize = 11, FontFamily = P.FontMono, Foreground = P.TextTertiary, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340 },
                    new TextBlock
                    {
                        Text = S.IsRtl ? $"{exclusiveCount} کانفیگ اختصاصی" : $"{exclusiveCount} exclusive config(s)",
                        FontSize = 11, Foreground = P.TextSecondary
                    }
                }
            };

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    MakeIconButton("refresh", 14, async () =>
                    {
                        CloseModal();
                        await FetchAndImportSubscriptionUrlsAsync([captured.Url]);
                    }, size: 28, radius: 7, tooltip: "Refresh"),
                    MakeIconButton("trash", 14, () =>
                    {
                        var confirmBody = new StackPanel { Spacing = 10 };
                        confirmBody.Children.Add(new TextBlock
                        {
                            Text = S.IsRtl
                                ? $"حذف اشتراک «{captured.Name}»؟\n• {exclusiveCount} کانفیگ متعلق به این اشتراک حذف می‌شود.\n• {keptCount} کانفیگ مستقل/اشتراک‌های دیگر حفظ می‌شود."
                                : $"Delete subscription '{captured.Name}'?\n• {exclusiveCount} config(s) exclusively owned by this subscription will be removed.\n• {keptCount} standalone / other-subscription config(s) will be preserved.",
                            Foreground = P.TextPrimary, TextWrapping = TextWrapping.Wrap, FontSize = 12.5
                        });
                        confirmBody.Children.Add(MakeDangerButton(S.IsRtl ? "تأیید حذف اشتراک" : "Confirm Delete Subscription", () =>
                        {
                            _vault.Update(v =>
                            {
                                var removedIds = v.Profiles.Where(p => p.SubscriptionId == captured.Id).Select(p => p.Id).ToHashSet();
                                v.Profiles.RemoveAll(p => removedIds.Contains(p.Id));
                                v.Subscriptions.RemoveAll(s => s.Id == captured.Id);
                                _selectedIds.ExceptWith(removedIds);
                                if (removedIds.Contains(v.Preferences.SelectedProfileId))
                                    v.Preferences.SelectedProfileId = v.Profiles.FirstOrDefault()?.Id ?? "";
                            });
                            CloseModal();
                            BuildShell();
                            ShowToast(S.IsRtl
                                ? $"اشتراک حذف شد ({exclusiveCount} کانفیگ حذف و {keptCount} حفظ شد)."
                                : $"Subscription removed ({exclusiveCount} deleted, {keptCount} kept).");
                        }));
                        ShowModal(S.IsRtl ? "تأیید حذف اشتراک" : "Delete Subscription", confirmBody);
                    }, size: 28, radius: 7, tooltip: S.Delete)
                }
            };

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(info);
            row.Children.Add(SetCol(actions, 1));
            sp.Children.Add(MakeRaisedCard(row, padding: new Thickness(12, 9), radius: 10));
        }

        sp.Children.Add(MakeSubtleButton(S.ImportSubscription, "plus", OpenSubscriptionModal));
        ShowModal(S.IsRtl ? "مدیریت اشتراک‌ها" : "Manage Subscriptions", sp);
    }

    private async Task RefreshSubscriptionsAsync()
    {
        var subs = _vault.Data.Subscriptions.ToList();
        if (subs.Count == 0) { ShowToast("No subscriptions saved."); return; }
        foreach (var sub in subs)
        {
            try
            {
                var meta = await ConfigParser.FetchSubscriptionAsync(sub.Url);
                var count = HandleBatchImport(meta.Body, sub.Id, meta);
                _vault.Update(v => { var s = v.Subscriptions.FirstOrDefault(x => x.Id == sub.Id); if (s != null) { s.LastCount = count; s.LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); s.LastError = ""; } });
            }
            catch (Exception ex) { ShowToast($"{sub.Name}: {ex.Message}", true); }
        }
    }

    private async Task ExportBackupAsync()
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = S.BackupExport, SuggestedFileName = "iranvpn-backup.json" });
        if (f != null) { await File.WriteAllTextAsync(f.Path.LocalPath, _vault.ExportBackupJson()); ShowToast("Backup saved."); }
    }

    private async Task RestoreBackupAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.RestoreImport, AllowMultiple = false });
        if (files.Count == 0) return;
        try { var c = _vault.ImportBackupJson(await File.ReadAllTextAsync(files[0].Path.LocalPath)); BuildShell(); ShowToast($"Restored {c} config(s)."); }
        catch (Exception ex) { ShowToast($"Restore failed: {ex.Message}", true); }
    }

    private async Task ExportMobileConfigAsync(VpnProfile p)
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = S.ExportMobileConfig, SuggestedFileName = $"{p.Protocol}-{p.Server}.mobileconfig" });
        if (f != null) { await File.WriteAllTextAsync(f.Path.LocalPath, OsVpnBuilder.BuildMacMobileConfig(p)); ShowToast("Saved macOS .mobileconfig profile."); }
    }

    private void ShowModal(string title, Control body)
    {
        _modalTitle.Text = title;
        _modalBody.Content = body;
        _modalOverlay.IsVisible = true;
    }

    private void CloseModal() => _modalOverlay.IsVisible = false;

    private void ShowToast(string msg, bool error = false)
    {
        _toastText.Text = msg;
        _toastText.Foreground = P.TextPrimary;
        _toastBanner.Background = error ? (IsDark ? PrismPalette.Solid("#2C1418") : PrismPalette.Solid("#FEECEC")) : P.GlassTintStrong;
        _toastBanner.BorderBrush = error ? P.Danger : P.GlassRim;
        if (_toastBanner.Child is StackPanel sp && sp.Children.Count > 0)
            sp.Children[0] = PrismIcons.Make(error ? "alert-circle" : "check-circle", 16, error ? P.Danger : P.Success);
        _toastBanner.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBanner.IsVisible = false; };
        _toastTimer.Start();
    }

    private TextBlock SectionLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 10.5, FontWeight = FontWeight.SemiBold, LetterSpacing = 0.8,
        Foreground = P.TextTertiary, Margin = new Thickness(2, 4, 2, -6)
    };

    private Border MakeRaisedCard(Control child, Thickness padding, double radius = 12) => new()
    {
        Padding = padding, CornerRadius = new CornerRadius(radius),
        Background = P.SurfaceRaised, BorderBrush = P.BorderDefault, BorderThickness = new Thickness(1),
        Child = child
    };

    private Border MakeStatTile(string label, TextBlock valueTb) => new()
    {
        Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(10),
        Background = P.SurfaceRaised, BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
        Child = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = label, FontSize = 11, Foreground = P.TextTertiary },
                valueTb
            }
        }
    };

    private TextBlock StatValue(string text, bool mono = false) => new()
    {
        Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold,
        FontFamily = mono ? P.FontMono : P.FontUi, Foreground = P.TextPrimary,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    private Border MakeProtocolTile(string colorHex, string shortCode, double size = 30)
    {
        var bg = PrismPalette.Alpha(colorHex, IsDark ? (byte)38 : (byte)28);
        var ring = PrismPalette.Alpha(colorHex, IsDark ? (byte)70 : (byte)64);
        var fg = IsDark ? PrismPalette.Solid(colorHex) : PrismPalette.Solid(colorHex);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28),
            Background = bg, BorderBrush = ring, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = shortCode, FontSize = size >= 32 ? 10.5 : 9.5, FontWeight = FontWeight.Bold, FontFamily = P.FontUi, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
    }

    private Border MakeIconTile(string iconName, IBrush fg, IBrush bg, double size = 30) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28),
        Background = bg, BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
        Child = PrismIcons.Make(iconName, size * 0.54, fg)
    };

    private Control MakeSegmented((string key, string label)[] items, string activeKey, Action<string> onSelect)
    {
        var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (key, label) in items)
        {
            var cap = key;
            var active = key == activeKey;
            var b = new Button
            {
                Height = 26, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(6),
                Background = active ? P.SegmentedThumb : Brushes.Transparent,
                BorderBrush = active ? P.BorderSubtle : Brushes.Transparent,
                BorderThickness = new Thickness(active ? 1 : 0),
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = active ? P.TextPrimary : P.TextSecondary, VerticalAlignment = VerticalAlignment.Center }
            };
            b.Click += (_, _) => onSelect(cap);
            inner.Children.Add(b);
        }
        return new Border
        {
            Padding = new Thickness(2), CornerRadius = new CornerRadius(8),
            Background = P.ControlBg, BorderBrush = P.ControlBorder, BorderThickness = new Thickness(1),
            Child = inner
        };
    }

    private Button MakePillToggle(string text, bool active, Action onClick)
    {
        var b = new Button
        {
            Height = 30, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(8),
            Background = active ? P.AccentSoft : P.ControlBg,
            BorderBrush = active ? P.AccentBorder : P.ControlBorder,
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    PrismIcons.Make("sliders", 13, active ? P.Accent : P.TextSecondary),
                    new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = active ? P.Accent : P.TextSecondary }
                }
            }
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeIconButton(string icon, double iconSize, Action onClick, double size = 30, double radius = 8, bool active = false, bool primaryAccent = false, string? tooltip = null)
    {
        var b = new Button
        {
            Width = size, Height = size, Padding = new Thickness(0), CornerRadius = new CornerRadius(radius),
            Background = primaryAccent ? P.AccentSolid : active ? P.AccentSoft : Brushes.Transparent,
            BorderBrush = active ? P.AccentBorder : Brushes.Transparent,
            BorderThickness = new Thickness(active ? 1 : 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = PrismIcons.Make(icon, iconSize, primaryAccent ? P.AccentOnSolid : active ? P.Accent : P.TextSecondary)
        };
        if (tooltip != null) ToolTip.SetTip(b, tooltip);
        b.PointerEntered += (_, _) => { if (!primaryAccent && !active) b.Background = P.StateHover; };
        b.PointerExited += (_, _) => { if (!primaryAccent && !active) b.Background = Brushes.Transparent; };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakePrimaryButton(string text, string icon, Action onClick, double height = 32)
    {
        var b = new Button
        {
            Height = height, Padding = new Thickness(13, 0), CornerRadius = new CornerRadius(8),
            Background = P.AccentSolid, BorderBrush = PrismPalette.Alpha("#FFFFFF", 42), BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    PrismIcons.Make(icon, 14, P.AccentOnSolid, strokeWidth: 2),
                    new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = P.AccentOnSolid, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeSubtleButton(string text, string icon, Action onClick)
    {
        var b = new Button
        {
            Height = 30, Padding = new Thickness(11, 0), CornerRadius = new CornerRadius(8),
            Background = P.ControlBg, BorderBrush = P.ControlBorder, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    PrismIcons.Make(icon, 13, P.TextSecondary),
                    new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        b.PointerEntered += (_, _) => b.Background = P.ControlBgHover;
        b.PointerExited += (_, _) => b.Background = P.ControlBg;
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeMenuRow(string text, string icon, Action onClick, bool highlight = false, bool danger = false)
    {
        var fg = danger ? P.Danger : highlight ? P.AccentOnSolid : P.TextPrimary;
        var icFg = danger ? P.Danger : highlight ? P.AccentOnSolid : P.TextSecondary;
        var b = new Button
        {
            Height = 36, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(8),
            Background = danger ? P.DangerSoft : highlight ? P.AccentSolid : Brushes.Transparent,
            BorderBrush = danger ? PrismPalette.Alpha("#FF6B6B", 64) : Brushes.Transparent,
            BorderThickness = new Thickness(danger ? 1 : 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    PrismIcons.Make(icon, 15, icFg),
                    new TextBlock { Text = text, FontSize = 12.5, FontWeight = highlight ? FontWeight.SemiBold : FontWeight.Medium, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        b.PointerEntered += (_, _) => { if (!highlight && !danger) b.Background = P.StateHover; };
        b.PointerExited += (_, _) => { if (!highlight && !danger) b.Background = Brushes.Transparent; };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeChip(string text, bool active, Action onClick)
    {
        var b = new Button
        {
            Height = 28, Padding = new Thickness(11, 0), CornerRadius = new CornerRadius(7),
            Background = active ? P.AccentSoft : P.ControlBg,
            BorderBrush = active ? P.AccentBorder : P.ControlBorder, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = active ? P.Accent : P.TextSecondary, VerticalAlignment = VerticalAlignment.Center }
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeDangerButton(string text, Action onClick)
    {
        var b = new Button
        {
            Height = 30, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(8),
            Background = P.DangerSoft, BorderBrush = P.Danger, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = P.Danger, VerticalAlignment = VerticalAlignment.Center }
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Control LabeledInput(string label, string value, Action<string> onChanged, bool isPass = false, bool multiline = false, bool mono = false)
    {
        var tb = new TextBox
        {
            Text = value ?? "", AcceptsReturn = multiline, Height = multiline ? 88 : 32,
            PasswordChar = isPass ? '•' : '\0', Background = P.InputBg, Foreground = P.TextPrimary,
            BorderBrush = P.InputBorder, FontFamily = mono ? P.FontMono : P.FontUi,
            FontSize = 12.5, CornerRadius = new CornerRadius(8), VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        tb.TextChanged += (_, _) => onChanged(tb.Text ?? "");
        Control inputRow = tb;
        if (isPass)
        {
            var eye = MakeIconButton("eye", 15, () => tb.PasswordChar = tb.PasswordChar == '•' ? '\0' : '•', size: 32, radius: 8);
            eye.Margin = new Thickness(5, 0, 0, 0);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(tb); SetCol(eye, 1); g.Children.Add(eye);
            inputRow = g;
        }
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = P.TextSecondary }, inputRow } };
    }

    private Control MakeToggleRow(string label, bool initial, Action<bool> onChanged) =>
        MakeRaisedCard(MakeInlineToggleRow(label, initial, onChanged), padding: new Thickness(12, 8), radius: 9);

    private Control MakePrismSwitch(bool initial, Action<bool> onChanged)
    {
        var isOn = initial;
        var knob = new Border
        {
            Width = 13, Height = 13, CornerRadius = new CornerRadius(7),
            Background = Brushes.White,
            HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 4, OffsetY = 1, Color = Color.FromArgb(80, 0, 0, 0) })
        };
        var track = new Border
        {
            Width = 34, Height = 19, CornerRadius = new CornerRadius(10),
            Background = isOn ? P.AccentSolid : (IsDark ? PrismPalette.Alpha("#FFFFFF", 44) : PrismPalette.Alpha("#101428", 46)),
            BorderBrush = P.BorderSubtle, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = knob
        };
        track.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            isOn = !isOn;
            track.Background = isOn ? P.AccentSolid : (IsDark ? PrismPalette.Alpha("#FFFFFF", 44) : PrismPalette.Alpha("#101428", 46));
            knob.HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            onChanged(isOn);
        };
        return track;
    }

    private Control MakeInlineToggleRow(string label, bool initial, Action<bool> onChanged)
    {
        var sw = MakePrismSwitch(initial, onChanged);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeight.Medium, Foreground = P.TextPrimary, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) });
        g.Children.Add(SetCol(sw, 1));
        return g;
    }

    private static Control SetDock(Control c, Dock d) { DockPanel.SetDock(c, d); return c; }
    private static Control SetCol(Control c, int col) { Grid.SetColumn(c, col); return c; }
    private static Control SetRow(Control c, int row) { Grid.SetRow(c, row); return c; }
    private static Control WithMargin(Control c, double l, double t, double r, double b) { c.Margin = new Thickness(l, t, r, b); return c; }
}
