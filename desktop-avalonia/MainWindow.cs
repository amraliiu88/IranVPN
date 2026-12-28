using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace IranVPN;

public sealed class MainWindow : Window
{
    private readonly VaultStore _vault = new();
    private readonly SingBoxEngine _engine;
    private readonly SpeedTestService _speedTest = new();

    private AppStrings S => StringsCatalog.Get(_vault.Data.Preferences.Language);
    private bool IsDark => _vault.Data.Preferences.ThemeMode != "light";
    private bool IsMatte => _vault.Data.Preferences.MatteLowPowerMode;

    // Palette tokens (frosted-matte opaque bases so overlapping text never bleeds through!)
    private IBrush BgBrush => BrushOf(IsDark ? "#000000" : "#F2F2F7");
    private IBrush CardBrush => BrushOf(IsDark ? (IsMatte ? "#141418" : "#16161E") : "#FFFFFF");
    private IBrush CardAltBrush => BrushOf(IsDark ? "#1F1F29" : "#ECECF3");
    private IBrush BorderBrushCard => BrushOf(IsDark ? "#2E2E3C" : "#D6D6E2");
    private IBrush FgBrush => BrushOf(IsDark ? "#F5F6FA" : "#111118");
    private IBrush MutedBrush => BrushOf(IsDark ? "#9EA3B5" : "#626678");
    private IBrush AccentBrush => BrushOf("#3186FF");
    private IBrush GreenBrush => BrushOf("#00C864");
    private IBrush RedBrush => BrushOf("#FC413D");
    private IBrush AmberBrush => BrushOf("#FFB300");
    private IBrush LinkBrush => BrushOf(IsDark ? "#8AB4F8" : "#1A66DB");

    private string _activeTab = "home";
    private string _configSearch = "";
    private string _sortMode = "name";
    private readonly Bitmap? _iconBitmap;

    // Root layers
    private readonly Grid _rootGrid = new();
    private readonly Border _mainShell = new();
    private readonly ContentControl _pageHost = new();
    private readonly Grid _tabBarHost = new();
    private readonly Border _modalOverlay = new() { IsVisible = false, ZIndex = 40 };
    private readonly Border _toastBanner = new() { IsVisible = false, ZIndex = 60, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 14, 18, 0), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 9) };
    private readonly TextBlock _toastText = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
    private Border? _splashOverlay;

    // Live Home references
    private Button? _homePowerBtn;
    private Border? _homePowerHalo;
    private TextBlock? _homeStatusText;
    private TextBlock? _homeRouteBadge;
    private TextBlock? _homeActiveName;
    private TextBlock? _homeActiveProto;
    private TextBlock? _homeActivePing;
    private TextBlock? _homeDlText;
    private TextBlock? _homeUlText;
    private TextBlock? _homeTotalText;
    private TextBlock? _homeDurText;
    private TextBlock? _homeExitIpText;
    private SparklineControl? _homeSparkline;
    private ToggleSwitch? _homeFullTunnelSwitch;
    private TextBlock? _homeRouteHint;

    // Live layout breakpoint tracking ("compact" < 720, "wide" 720..1219, "ultrawide" >= 1220)
    private string _layoutMode = "wide";
    private bool IsWide => _layoutMode != "compact";
    private bool IsUltraWide => _layoutMode == "ultrawide";

    // Live Configs references
    private Panel? _configsListPanel;
    private Border? _batchBar;
    private TextBlock? _batchText;
    private TextBlock? _configsCountBadge;

    // Live Sidebar references
    private TextBlock? _sidebarStatusText;
    private TextBlock? _sidebarRouteText;

    // Live Speed Test references
    private SpeedGaugeControl? _speedGauge;
    private TextBlock? _speedDlText;
    private TextBlock? _speedUlText;
    private TextBlock? _speedPingText;
    private TextBlock? _speedLossText;
    private TextBlock? _speedMetaText;
    private Button? _speedActionBtn;
    private TextBlock? _speedRoutePill;
    private StackPanel? _speedHistoryPanel;
    private string _selectedSpeedServer = "auto";
    private string _customSpeedUrl = "";

    private readonly DispatcherTimer _uiTimer;
    private DispatcherTimer? _toastTimer;

    private static readonly (string id, string iconPath)[] TabDefs =
    [
        ("home", "M10 20v-6h4v6h5v-8h3L12 3 2 12h3v8z"),
        ("configs", "M4 6h16v2H4zm0 5h16v2H4zm0 5h16v2H4z"),
        ("speed", "M12 4a9 9 0 0 0-9 9h2a7 7 0 0 1 14 0h2a9 9 0 0 0-9-9zm0 5a1.5 1.5 0 0 0-1.06 2.56l3.54 3.54 1.42-1.42-3.54-3.54A1.5 1.5 0 0 0 12 9z"),
        ("settings", "M19.14 12.94a7.43 7.43 0 0 0 .05-.94 7.43 7.43 0 0 0-.05-.94l2.03-1.58a.5.5 0 0 0 .12-.61l-1.92-3.32a.5.5 0 0 0-.59-.22l-2.39.96a7.04 7.04 0 0 0-1.62-.94l-.36-2.54a.48.48 0 0 0-.48-.41h-3.84a.48.48 0 0 0-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96a.5.5 0 0 0-.59.22L2.74 8.87a.5.5 0 0 0 .12.61l2.03 1.58a7.43 7.43 0 0 0-.05.94c0 .32.02.64.05.94l-2.03 1.58a.5.5 0 0 0-.12.61l1.92 3.32c.12.22.37.3.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32a.5.5 0 0 0-.12-.61l-2.01-1.58zM12 15.6A3.6 3.6 0 1 1 15.6 12 3.61 3.61 0 0 1 12 15.6z")
    ];

    public MainWindow()
    {
        Title = AppMeta.Name;
        Width = Program.WidthOverride ?? 1040;
        Height = Program.HeightOverride ?? 680;
        MinWidth = 420;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = true;
        _layoutMode = ComputeLayoutMode(Width);

        try
        {
            using var s = AssetLoader.Open(new Uri("avares://IranVPN/Assets/IranVPN.png"));
            _iconBitmap = new Bitmap(s);
            Icon = new WindowIcon(_iconBitmap);
        }
        catch { }

        _engine = new SingBoxEngine(_vault);
        _engine.OnAlert += msg => Dispatcher.UIThread.Post(() => ShowToast(msg, true));
        _engine.OnStateChanged += () => Dispatcher.UIThread.Post(RefreshLiveUi);
        _speedTest.OnProgress += p => Dispatcher.UIThread.Post(() => UpdateSpeedUi(p));

        if (!string.IsNullOrEmpty(Program.InitialTabOverride))
            _activeTab = Program.InitialTabOverride;

        _toastBanner.Child = _toastText;
        _rootGrid.Children.Add(_mainShell);
        _rootGrid.Children.Add(_modalOverlay);
        _rootGrid.Children.Add(_toastBanner);
        Content = _rootGrid;

        BuildShell();

        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && Bounds.Width > 100)
            {
                var nextMode = ComputeLayoutMode(Bounds.Width);
                if (nextMode != _layoutMode)
                {
                    _layoutMode = nextMode;
                    BuildShell();
                }
            }
        };

        if (!Program.SplashShownThisProcess && !Program.SkipSplash)
        {
            Program.SplashShownThisProcess = true;
            ShowMemorialSplash();
        }

        if (!string.IsNullOrEmpty(Program.EditProtoOverride))
        {
            var pr = Program.EditProtoOverride.ToUpperInvariant();
            var fam = ProtocolCatalog.ForProtocol(pr);
            var draft = ProtocolSpecs.CreateManualDraft(pr, "");
            OpenEditProfileModal(draft, isNew: true, startAdvanced: false, familyProtocols: fam.Protocols);
        }

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer.Tick += (_, _) => RefreshLiveUi();
        _uiTimer.Start();

        Closing += (_, _) =>
        {
            _uiTimer.Stop();
            _speedTest.Stop();
            _engine.Disconnect();
        };
    }

    private static string ComputeLayoutMode(double width) =>
        width >= 1220 ? "ultrawide" : (width >= 720 ? "wide" : "compact");

    private string TabLabel(string id) => id switch
    {
        "configs" => S.TabConfigs,
        "speed" => S.TabSpeed,
        "settings" => S.TabSettings,
        _ => S.TabHome
    };

    private void BuildShell()
    {
        Application.Current!.RequestedThemeVariant = IsDark
            ? Avalonia.Styling.ThemeVariant.Dark
            : Avalonia.Styling.ThemeVariant.Light;

        FlowDirection = S.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Background = BgBrush;
        _mainShell.Background = BgBrush;

        if (_pageHost.Parent is Panel oldParent) oldParent.Children.Remove(_pageHost);
        if (_tabBarHost.Parent is Panel oldTabParent) oldTabParent.Children.Remove(_tabBarHost);

        if (IsWide)
        {
            // Full-width responsive desktop shell: Left frosted-matte Sidebar Rail + flexible full-bleed workspace!
            var layout = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("228,*"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            BuildSidebarRail();
            Grid.SetColumn(_tabBarHost, 0);
            layout.Children.Add(_tabBarHost);

            Grid.SetColumn(_pageHost, 1);
            layout.Children.Add(_pageHost);

            _mainShell.Child = layout;
        }
        else
        {
            // Compact phone/narrow window shell: full-bleed content + floating bottom pill tab bar
            var layout = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            Grid.SetRow(_pageHost, 0);
            layout.Children.Add(_pageHost);

            BuildTabBar();
            Grid.SetRow(_tabBarHost, 1);
            layout.Children.Add(_tabBarHost);

            _mainShell.Child = layout;
        }

        RenderActiveTab();
    }

    private void BuildSidebarRail()
    {
        _tabBarHost.Children.Clear();
        var sidebar = new Border
        {
            Background = CardBrush,
            BorderBrush = BorderBrushCard,
            BorderThickness = S.IsRtl ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0),
            Padding = new Thickness(14, 18, 14, 16)
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        // Top Brand Mark
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 0, 2, 22) };
        brand.Children.Add(new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(12),
            Background = Brushes.White, Padding = new Thickness(4),
            Child = _iconBitmap != null ? new Image { Source = _iconBitmap, Stretch = Stretch.Uniform } : null
        });
        brand.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 1,
            Children =
            {
                new TextBlock { Text = S.AppName, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                MakeLinkButton(AppMeta.AuthorCredit, 10.5, LinkBrush)
            }
        });
        Grid.SetRow(brand, 0);
        root.Children.Add(brand);

        // Middle Navigation Items
        var navStack = new StackPanel { Spacing = 6 };
        foreach (var (id, iconPath) in TabDefs)
        {
            var isAct = _activeTab == id;
            var labelText = id == "configs" ? $"{TabLabel(id)}  ({_vault.Data.Profiles.Count})" : TabLabel(id);
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = isAct ? BrushOf(IsDark ? "#1E3354" : "#E3EEFF") : Brushes.Transparent,
                BorderBrush = isAct ? BrushOf(IsDark ? "#315D9B" : "#B5D2FF") : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 11),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 11,
                    Children =
                    {
                        new PathIcon { Data = Geometry.Parse(iconPath), Width = 18, Height = 18, Foreground = isAct ? AccentBrush : MutedBrush },
                        new TextBlock
                        {
                            Text = labelText,
                            FontSize = 13.5,
                            FontWeight = isAct ? FontWeight.SemiBold : FontWeight.Normal,
                            Foreground = isAct ? (IsDark ? Brushes.White : AccentBrush) : MutedBrush,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                }
            };
            var cap = id;
            btn.Click += (_, _) =>
            {
                if (_activeTab == cap) return;
                _activeTab = cap;
                BuildSidebarRail();
                RenderActiveTab();
            };
            navStack.Children.Add(btn);
        }
        Grid.SetRow(navStack, 1);
        root.Children.Add(navStack);

        // Bottom Live Status Card
        _sidebarStatusText = new TextBlock { Text = S.Disconnected, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush };
        _sidebarRouteText = new TextBlock { Text = "Direct", FontSize = 11, Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        var statusCard = new Border
        {
            Background = CardAltBrush,
            BorderBrush = BorderBrushCard,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 10),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    _sidebarStatusText,
                    _sidebarRouteText,
                    new TextBlock { Text = $"v{AppMeta.Version} · sing-box {AppMeta.SingBoxVersion}", FontSize = 10, Foreground = MutedBrush, Margin = new Thickness(0, 4, 0, 0) }
                }
            }
        };
        Grid.SetRow(statusCard, 2);
        root.Children.Add(statusCard);

        sidebar.Child = root;
        _tabBarHost.Children.Add(sidebar);
    }

    private void BuildTabBar()
    {
        _tabBarHost.Children.Clear();
        _sidebarStatusText = null;
        _sidebarRouteText = null;
        var pill = new Border
        {
            Margin = new Thickness(14, 6, 14, 14),
            CornerRadius = new CornerRadius(26),
            Background = CardBrush,
            BorderBrush = BorderBrushCard,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 5),
            FlowDirection = S.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        for (int i = 0; i < TabDefs.Length; i++)
        {
            var (id, iconPath) = TabDefs[i];
            var isAct = _activeTab == id;
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = isAct ? BrushOf(IsDark ? "#1E3354" : "#E3EEFF") : Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(4, 7),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = new StackPanel
                {
                    Spacing = 2,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new PathIcon
                        {
                            Data = Geometry.Parse(iconPath),
                            Width = 18, Height = 18,
                            Foreground = isAct ? AccentBrush : MutedBrush
                        },
                        new TextBlock
                        {
                            Text = TabLabel(id),
                            FontSize = 10.5,
                            FontWeight = isAct ? FontWeight.SemiBold : FontWeight.Normal,
                            Foreground = isAct ? (IsDark ? Brushes.White : AccentBrush) : MutedBrush,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                }
            };
            var cap = id;
            btn.Click += (_, _) =>
            {
                if (_activeTab == cap) return;
                _activeTab = cap;
                BuildTabBar();
                RenderActiveTab();
            };
            Grid.SetColumn(btn, i);
            row.Children.Add(btn);
        }

        pill.Child = row;
        _tabBarHost.Children.Add(pill);
    }

    private void RenderActiveTab()
    {
        _pageHost.Content = _activeTab switch
        {
            "configs" => BuildConfigsPage(),
            "speed" => BuildSpeedPage(),
            "settings" => BuildSettingsPage(),
            _ => BuildHomePage()
        };
        RefreshLiveUi();
    }

    // ------------------------------------------------------------------
    // COLD-LAUNCH MEMORIAL SPLASH (Shown ONCE per process start!)
    // ------------------------------------------------------------------
    private void ShowMemorialSplash()
    {
        var overlay = new Border
        {
            Background = BrushOf("#000000"),
            ZIndex = 100,
            Opacity = 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(28, 36, 28, 32)
        };

        var center = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 14,
            MaxWidth = 360
        };

        // White rounded-square badge with Iran map gradient icon
        var badge = new Border
        {
            Width = 128, Height = 128,
            CornerRadius = new CornerRadius(32),
            Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = _iconBitmap != null
                ? new Image { Source = _iconBitmap, Stretch = Stretch.Uniform }
                : new TextBlock { Text = "IR", FontSize = 40, FontWeight = FontWeight.Bold, Foreground = BrushOf("#3186FF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        center.Children.Add(badge);

        center.Children.Add(new TextBlock
        {
            Text = S.SplashTitleFa,
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        center.Children.Add(new TextBlock
        {
            Text = S.SplashSubFa,
            FontSize = 13,
            Foreground = BrushOf("#C6CAD8"),
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        center.Children.Add(new Border
        {
            Height = 1, Width = 140,
            Background = BrushOf("#2B2B38"),
            Margin = new Thickness(0, 6),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        center.Children.Add(new TextBlock
        {
            Text = S.SplashTitleEn,
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        center.Children.Add(new TextBlock
        {
            Text = S.SplashSubEn,
            FontSize = 12.5,
            Foreground = BrushOf("#9EA3B5"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        Grid.SetRow(center, 0);
        root.Children.Add(center);

        var creditBtn = MakeLinkButton(AppMeta.AuthorCredit, 13, BrushOf("#8AB4F8"));
        creditBtn.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetRow(creditBtn, 1);
        root.Children.Add(creditBtn);

        overlay.Child = root;
        overlay.PointerPressed += (_, _) => DismissSplash();
        _splashOverlay = overlay;
        _rootGrid.Children.Add(overlay);

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        t.Tick += (_, _) => { t.Stop(); DismissSplash(); };
        t.Start();
    }

    private void DismissSplash()
    {
        if (_splashOverlay == null) return;
        var sp = _splashOverlay;
        _splashOverlay = null;
        _rootGrid.Children.Remove(sp);
    }

    // ------------------------------------------------------------------
    // TAB 1: HOME (STRICTLY FIXED SINGLE PAGE — NO SCROLLBAR!)
    // ------------------------------------------------------------------
    private Control BuildHomePage()
    {
        // Shared live widgets
        _homeRouteBadge = new TextBlock { Text = "Direct", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = MutedBrush };
        var routePill = new Border
        {
            Background = CardBrush, BorderBrush = BorderBrushCard, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 5), VerticalAlignment = VerticalAlignment.Center,
            Child = _homeRouteBadge
        };

        _homePowerBtn = new Button
        {
            Width = IsWide ? 168 : 140, Height = IsWide ? 168 : 140,
            CornerRadius = new CornerRadius(IsWide ? 84 : 70),
            Background = BrushOf("#2D2F3A"), BorderBrush = BrushOf("#4B4F61"), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new PathIcon
            {
                Data = Geometry.Parse("M13 3h-2v10h2V3zm4.83 2.17l-1.42 1.42A6.92 6.92 0 0 1 19 12c0 3.87-3.13 7-7 7s-7-3.13-7-7c0-2.16.98-4.09 2.58-5.41L6.17 5.17A8.93 8.93 0 0 0 3 12a9 9 0 0 0 18 0c0-2.74-1.23-5.18-3.17-6.83z"),
                Width = IsWide ? 56 : 48, Height = IsWide ? 56 : 48, Foreground = Brushes.White
            }
        };
        _homePowerBtn.Click += async (_, _) => await ToggleConnectAsync();

        _homePowerHalo = new Border
        {
            Width = IsWide ? 200 : 166, Height = IsWide ? 200 : 166,
            CornerRadius = new CornerRadius(IsWide ? 100 : 83),
            Background = BrushOf("#1A3A3A48"), BorderBrush = BrushOf("#33555868"), BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Center, Child = _homePowerBtn
        };

        _homeStatusText = new TextBlock { Text = S.Disconnected, FontSize = IsWide ? 22 : 18, FontWeight = FontWeight.Bold, Foreground = FgBrush, HorizontalAlignment = HorizontalAlignment.Center };

        _homeActiveName = new TextBlock { Text = S.NoConfigSelected, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _homeActiveProto = new TextBlock { Text = "—", FontSize = 11.5, Foreground = MutedBrush };
        _homeActivePing = new TextBlock { Text = "—", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        var activeCard = MakeCard(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { new StackPanel { Spacing = 2, Children = { _homeActiveName, _homeActiveProto } } }
        }, padding: new Thickness(14, 12));
        var ag = (Grid)activeCard.Child!;
        Grid.SetColumn(_homeActivePing, 1);
        ag.Children.Add(_homeActivePing);
        activeCard.Cursor = new Cursor(StandardCursorType.Hand);
        activeCard.PointerPressed += (_, _) =>
        {
            _activeTab = "configs";
            if (IsWide) BuildSidebarRail(); else BuildTabBar();
            RenderActiveTab();
        };

        _homeRouteHint = new TextBlock { Text = "TUN / System Proxy", FontSize = 11, Foreground = MutedBrush };
        _homeFullTunnelSwitch = new ToggleSwitch { IsChecked = _vault.Data.Preferences.FullTunnelMode, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        _homeFullTunnelSwitch.IsCheckedChanged += (_, _) =>
        {
            _vault.Update(v => v.Preferences.FullTunnelMode = _homeFullTunnelSwitch.IsChecked == true);
            RefreshLiveUi();
        };
        var ftGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        ftGrid.Children.Add(new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = S.FullTunnel, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush }, _homeRouteHint } });
        Grid.SetColumn(_homeFullTunnelSwitch, 1);
        ftGrid.Children.Add(_homeFullTunnelSwitch);
        var ftCard = MakeCard(ftGrid, padding: new Thickness(14, 10));

        _homeDlText = new TextBlock { Text = "0 B/s", FontSize = IsWide ? 20 : 14.5, FontWeight = FontWeight.Bold, Foreground = AccentBrush };
        _homeUlText = new TextBlock { Text = "0 B/s", FontSize = IsWide ? 20 : 14.5, FontWeight = FontWeight.Bold, Foreground = GreenBrush };
        _homeTotalText = new TextBlock { Text = "0 B", FontSize = IsWide ? 18 : 14, FontWeight = FontWeight.SemiBold, Foreground = FgBrush };
        _homeDurText = new TextBlock { Text = "00:00", FontSize = IsWide ? 18 : 14, FontWeight = FontWeight.SemiBold, Foreground = FgBrush };
        var statsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        AddMetricCell(statsGrid, 0, 0, S.Download, _homeDlText, new Thickness(0, 0, 5, 8));
        AddMetricCell(statsGrid, 0, 1, S.Upload, _homeUlText, new Thickness(5, 0, 0, 8));
        AddMetricCell(statsGrid, 1, 0, S.TotalUsed, _homeTotalText, new Thickness(0, 0, 5, 0));
        AddMetricCell(statsGrid, 1, 1, S.Duration, _homeDurText, new Thickness(5, 0, 0, 0));

        _homeExitIpText = new TextBlock { Text = $"{S.ExitIp}: —", FontSize = IsWide ? 12.5 : 11.5, Foreground = MutedBrush };
        _homeSparkline = new SparklineControl { Height = IsWide ? 120 : 36, Margin = new Thickness(0, 8, 0, 0) };
        var sparkCard = MakeCard(new StackPanel { Spacing = 4, Children = { _homeExitIpText, _homeSparkline } }, padding: new Thickness(14, 12));

        if (IsWide)
        {
            // Full-bleed responsive 2-column desktop/tablet dashboard!
            var root = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                Margin = new Thickness(24, 20, 24, 20)
            };

            var topHdr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 18) };
            topHdr.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = S.TabHome, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                    new TextBlock { Text = $"{AppMeta.Name} · {AppMeta.AuthorCredit}", FontSize = 12, Foreground = MutedBrush }
                }
            });
            Grid.SetColumn(routePill, 1);
            topHdr.Children.Add(routePill);
            Grid.SetRow(topHdr, 0);
            root.Children.Add(topHdr);

            var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,1.25*") };

            // Left column: Connect Orb hero card + Status
            var leftHero = MakeCard(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 18,
                Children = { _homePowerHalo, _homeStatusText }
            }, padding: new Thickness(20, 28));
            leftHero.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(leftHero, 0);
            cols.Children.Add(leftHero);

            // Right column: Controls + Telemetry + Large Sparkline filling the full monitor width!
            var rightGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
            activeCard.Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(activeCard, 0);
            rightGrid.Children.Add(activeCard);

            ftCard.Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(ftCard, 1);
            rightGrid.Children.Add(ftCard);

            statsGrid.Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(statsGrid, 2);
            rightGrid.Children.Add(statsGrid);

            sparkCard.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(sparkCard, 3);
            rightGrid.Children.Add(sparkCard);

            Grid.SetColumn(rightGrid, 2);
            cols.Children.Add(rightGrid);

            Grid.SetRow(cols, 1);
            root.Children.Add(cols);
            return root;
        }

        // Compact single-page fixed portrait layout (< 720px)
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto,Auto"),
            Margin = new Thickness(16, 14, 16, 4),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        var iconBadge = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(12),
            Background = Brushes.White, Padding = new Thickness(4),
            Margin = S.IsRtl ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0),
            Child = _iconBitmap != null ? new Image { Source = _iconBitmap, Stretch = Stretch.Uniform } : null
        };
        Grid.SetColumn(iconBadge, 0);
        header.Children.Add(iconBadge);
        var brandStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        brandStack.Children.Add(new TextBlock { Text = S.AppName, FontSize = 19, FontWeight = FontWeight.Bold, Foreground = FgBrush });
        brandStack.Children.Add(MakeLinkButton(AppMeta.AuthorCredit, 11.5, LinkBrush));
        Grid.SetColumn(brandStack, 1);
        header.Children.Add(brandStack);
        Grid.SetColumn(routePill, 2);
        header.Children.Add(routePill);
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var centerBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 12, Children = { _homePowerHalo, _homeStatusText } };
        Grid.SetRow(centerBox, 1);
        grid.Children.Add(centerBox);

        activeCard.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(activeCard, 2);
        grid.Children.Add(activeCard);

        ftCard.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(ftCard, 3);
        grid.Children.Add(ftCard);

        statsGrid.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(statsGrid, 4);
        grid.Children.Add(statsGrid);

        Grid.SetRow(sparkCard, 5);
        grid.Children.Add(sparkCard);
        return grid;
    }

    private void AddMetricCell(Grid parent, int row, int col, string label, TextBlock valBlock, Thickness margin)
    {
        var c = MakeCard(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, FontSize = 11, Foreground = MutedBrush },
                valBlock
            }
        }, padding: new Thickness(12, 8));
        c.Margin = margin;
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        parent.Children.Add(c);
    }

    // ------------------------------------------------------------------
    // TAB 2: UNIFIED CONFIGS (Physical LEFT ☰, Physical RIGHT +)
    // ------------------------------------------------------------------
    private Control BuildConfigsPage()
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            Margin = new Thickness(14, 14, 14, 4)
        };

        // Top Bar ALWAYS physical LTR so ☰ is physical LEFT and + is physical RIGHT
        var topBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var menuBtn = MakeIconPillButton("☰", 18, () => OpenManageAllModal());
        Grid.SetColumn(menuBtn, 0);
        topBar.Children.Add(menuBtn);

        _configsCountBadge = new TextBlock
        {
            Text = $"{S.TabConfigs} ({_vault.Data.Profiles.Count})",
            FontSize = 16.5,
            FontWeight = FontWeight.Bold,
            Foreground = FgBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_configsCountBadge, 1);
        topBar.Children.Add(_configsCountBadge);

        var addBtn = MakeIconPillButton("+", 22, OpenAddFamilyPickerModal, accent: true);
        Grid.SetColumn(addBtn, 2);
        topBar.Children.Add(addBtn);

        Grid.SetRow(topBar, 0);
        grid.Children.Add(topBar);

        // Search input
        var searchBox = new TextBox
        {
            Watermark = S.SearchPlaceholder,
            Text = _configSearch,
            CornerRadius = new CornerRadius(14),
            Background = CardBrush,
            BorderBrush = BorderBrushCard,
            Padding = new Thickness(12, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        searchBox.TextChanged += (_, _) => { _configSearch = searchBox.Text ?? ""; PopulateConfigsList(); };
        Grid.SetRow(searchBox, 1);
        grid.Children.Add(searchBox);

        // Batch ping status bar
        _batchText = new TextBlock { FontSize = 12, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center };
        var stopBtn = new Button { Content = S.StopPing, FontSize = 11.5, Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(10) };
        stopBtn.Click += (_, _) => { _engine.StopBatchPing(); RefreshLiveUi(); };
        var bg = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bg.Children.Add(_batchText);
        Grid.SetColumn(stopBtn, 1);
        bg.Children.Add(stopBtn);
        _batchBar = MakeCard(bg, padding: new Thickness(12, 6));
        _batchBar.Margin = new Thickness(0, 0, 0, 8);
        _batchBar.IsVisible = false;
        Grid.SetRow(_batchBar, 2);
        grid.Children.Add(_batchBar);

        // Scrollable compact config cards (1 col compact, 2 cols wide, 3 cols ultrawide!)
        var cols = IsUltraWide ? 3 : (IsWide ? 2 : 1);
        _configsListPanel = cols > 1
            ? new UniformGrid { Columns = cols, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Top }
            : new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
        var scroller = new ScrollViewer { Content = _configsListPanel };
        Grid.SetRow(scroller, 3);
        grid.Children.Add(scroller);

        PopulateConfigsList();
        return grid;
    }

    private void PopulateConfigsList()
    {
        if (_configsListPanel == null) return;
        _configsListPanel.Children.Clear();
        if (_configsCountBadge != null)
            _configsCountBadge.Text = $"{S.TabConfigs} ({_vault.Data.Profiles.Count})";

        var q = _configSearch.Trim();
        var items = _vault.Data.Profiles.AsEnumerable();
        if (!string.IsNullOrEmpty(q))
            items = items.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Protocol.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Server.Contains(q, StringComparison.OrdinalIgnoreCase));

        items = _sortMode switch
        {
            "ping" => items.OrderBy(p => p.LastLatencyMs ?? long.MaxValue).ThenBy(p => p.Name),
            "proto" => items.OrderBy(p => p.Protocol).ThenBy(p => p.Name),
            _ => items.OrderByDescending(p => p.IsFavorite).ThenBy(p => p.Name)
        };

        var list = items.ToList();
        if (list.Count == 0)
        {
            var emptyAddBtn = MakeAccentButton(S.AddConfig, OpenAddFamilyPickerModal);
            emptyAddBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _configsListPanel.Children.Add(MakeCard(new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(12, 26),
                Children =
                {
                    new TextBlock { Text = S.NoConfigSelected, FontSize = 13.5, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center },
                    emptyAddBtn
                }
            }));
            return;
        }

        var selectedId = _vault.Data.Preferences.SelectedProfileId;
        var activeId = _engine.GetSnapshot().ActiveProfileId;

        foreach (var p in list)
        {
            var fam = ProtocolCatalog.ForProtocol(p.Protocol);
            var isSel = p.Id == selectedId;
            var isActive = p.Id == activeId && _engine.GetSnapshot().Phase == "CONNECTED";

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };

            // Protocol icon badge
            var pBadge = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(10),
                Background = BrushOf(fam.ColorHex),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = fam.ShortCode, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Grid.SetColumn(pBadge, 0);
            row.Children.Add(pBadge);

            // Title + Protocol line
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Margin = new Thickness(0, 0, 8, 0) };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            if (p.IsFavorite) nameRow.Children.Add(new TextBlock { Text = "★", FontSize = 11.5, Foreground = AmberBrush });
            nameRow.Children.Add(new TextBlock { Text = p.Name, FontSize = 13.5, FontWeight = isSel ? FontWeight.Bold : FontWeight.SemiBold, Foreground = FgBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(nameRow);
            var subText = p.Quota.IsExhausted ? $"{p.Protocol} · QUOTA FULL" : (isActive ? $"{p.Protocol} · ● Active" : p.Protocol);
            info.Children.Add(new TextBlock { Text = subText, FontSize = 11, Foreground = p.Quota.IsExhausted ? RedBrush : (isActive ? GreenBrush : MutedBrush) });
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            // Latency readout
            string pingStr = p.LastLatencyMs.HasValue ? $"{p.LastLatencyMs} ms" : (p.LastTestFailed ? "Timeout" : "—");
            var pingBrush = p.LastLatencyMs.HasValue
                ? (p.LastLatencyMs < 150 ? GreenBrush : (p.LastLatencyMs < 400 ? AmberBrush : RedBrush))
                : (p.LastTestFailed ? RedBrush : MutedBrush);
            var pingTxt = new TextBlock { Text = pingStr, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = pingBrush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pingTxt, 2);
            row.Children.Add(pingTxt);

            // 3-dot overflow button
            var menuBtn = new Button
            {
                Content = "⋮",
                FontSize = 18,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 2),
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            var captured = p;
            menuBtn.Click += (_, e) => { e.Handled = true; OpenProfileActionsModal(captured); };
            Grid.SetColumn(menuBtn, 3);
            row.Children.Add(menuBtn);

            var card = new Border
            {
                Background = isSel ? BrushOf(IsDark ? "#1B2B44" : "#E8F1FF") : CardBrush,
                BorderBrush = isActive ? GreenBrush : (isSel ? AccentBrush : BorderBrushCard),
                BorderThickness = new Thickness(isSel || isActive ? 1.5 : 1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 8),
                Margin = IsWide ? new Thickness(4) : new Thickness(0),
                Child = row
            };
            card.PointerPressed += (_, _) =>
            {
                _vault.Update(v => v.Preferences.SelectedProfileId = captured.Id);
                PopulateConfigsList();
                RefreshLiveUi();
            };
            _configsListPanel.Children.Add(card);
        }
    }

    // ------------------------------------------------------------------
    // TAB 3: SPEED TEST (Real Multi-Provider Resilient Engine)
    // ------------------------------------------------------------------
    private Control BuildSpeedPage()
    {
        _speedRoutePill = new TextBlock { Text = "Direct Internet", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = AccentBrush };
        var routeBadge = new Border
        {
            Background = CardBrush, BorderBrush = BorderBrushCard, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = _speedRoutePill
        };

        _speedGauge = new SpeedGaugeControl { Height = IsWide ? 245 : 195, HorizontalAlignment = HorizontalAlignment.Stretch };
        _speedGauge.UpdateValue(0, "IDLE", IsDark);
        var gaugeCard = MakeCard(_speedGauge, padding: new Thickness(10, 10, 10, 4));

        var srvIds = new[] { "auto", "cloudflare-edge", "cachefly-10mb", "ovh-10mb" };
        var srvLabels = new[] { "Auto (Resilient Cascade)", "Cloudflare Edge HTTPS", "CacheFly CDN (DL)", "OVH Proof (DL)" };
        var srvCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(12),
            ItemsSource = srvLabels, SelectedIndex = 0
        };
        srvCombo.SelectionChanged += (_, _) =>
        {
            if (srvCombo.SelectedIndex >= 0 && srvCombo.SelectedIndex < srvIds.Length)
                _selectedSpeedServer = srvIds[srvCombo.SelectedIndex];
        };

        var customBox = new TextBox { Watermark = "Optional custom NDT7 server URL (wss://...)", Text = _customSpeedUrl, CornerRadius = new CornerRadius(12), Background = CardBrush, BorderBrush = BorderBrushCard };
        customBox.TextChanged += (_, _) => _customSpeedUrl = customBox.Text ?? "";

        _speedActionBtn = MakeAccentButton(S.StartTest, async () =>
        {
            var cur = _speedTest.GetProgress().Stage;
            if (cur is "LOCATING" or "PINGING" or "DOWNLOADING" or "UPLOADING") { _speedTest.Stop(); return; }
            await _speedTest.StartAsync(_engine, _vault, _selectedSpeedServer, _customSpeedUrl, 7);
        });
        _speedActionBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _speedActionBtn.Height = 46;

        _speedDlText = new TextBlock { Text = "— Mbps", FontSize = IsWide ? 18 : 14, FontWeight = FontWeight.Bold, Foreground = AccentBrush };
        _speedUlText = new TextBlock { Text = "— Mbps", FontSize = IsWide ? 18 : 14, FontWeight = FontWeight.Bold, Foreground = BrushOf("#7C4DFF") };
        _speedPingText = new TextBlock { Text = "— ms", FontSize = IsWide ? 17 : 14, FontWeight = FontWeight.Bold, Foreground = GreenBrush };
        _speedLossText = new TextBlock { Text = "—", FontSize = IsWide ? 17 : 14, FontWeight = FontWeight.Bold, Foreground = FgBrush };
        var mg = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        AddMetricCell(mg, 0, 0, S.Download, _speedDlText, new Thickness(0, 0, 5, 8));
        AddMetricCell(mg, 0, 1, S.Upload, _speedUlText, new Thickness(5, 0, 0, 8));
        AddMetricCell(mg, 1, 0, $"{S.Ping} / {S.Jitter}", _speedPingText, new Thickness(0, 0, 5, 0));
        AddMetricCell(mg, 1, 1, S.PacketLoss, _speedLossText, new Thickness(5, 0, 0, 0));

        _speedMetaText = new TextBlock { Text = "", FontSize = 11.5, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap };
        _speedHistoryPanel = new StackPanel { Spacing = 6 };
        RenderSpeedHistory();

        if (IsWide)
        {
            var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(24, 20, 24, 20) };
            var hdr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 16) };
            hdr.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = S.TabSpeed, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                    new TextBlock { Text = S.SpeedSubtitle, FontSize = 12, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap }
                }
            });
            Grid.SetColumn(routeBadge, 1);
            hdr.Children.Add(routeBadge);
            Grid.SetRow(hdr, 0);
            root.Children.Add(hdr);

            var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,1.15*") };
            var left = new StackPanel { Spacing = 12, Children = { gaugeCard, srvCombo, customBox, _speedActionBtn } };
            Grid.SetColumn(left, 0);
            cols.Children.Add(left);

            var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
            Grid.SetRow(mg, 0); right.Children.Add(mg);
            _speedMetaText.Margin = new Thickness(2, 10, 2, 12);
            Grid.SetRow(_speedMetaText, 1); right.Children.Add(_speedMetaText);
            var hTitle = new TextBlock { Text = S.History, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, Margin = new Thickness(0, 0, 0, 8) };
            Grid.SetRow(hTitle, 2); right.Children.Add(hTitle);
            var hScroll = new ScrollViewer { Content = _speedHistoryPanel };
            Grid.SetRow(hScroll, 3); right.Children.Add(hScroll);

            Grid.SetColumn(right, 2);
            cols.Children.Add(right);
            Grid.SetRow(cols, 1);
            root.Children.Add(cols);
            return root;
        }

        var scroller = new ScrollViewer();
        var stack = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(16, 14, 16, 10),
            Children =
            {
                new TextBlock { Text = S.TabSpeed, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                new TextBlock { Text = S.SpeedSubtitle, FontSize = 11.5, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap },
                routeBadge, gaugeCard, srvCombo, customBox, _speedActionBtn, mg, _speedMetaText,
                new TextBlock { Text = S.History, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, Margin = new Thickness(0, 6, 0, 0) },
                _speedHistoryPanel
            }
        };
        scroller.Content = stack;
        return scroller;
    }

    private void UpdateSpeedUi(SpeedTestProgress p)
    {
        _speedGauge?.UpdateValue(p.Stage == "COMPLETED" ? p.DownloadMbps : p.CurrentMbps, p.Stage, IsDark);
        if (_speedDlText != null) _speedDlText.Text = p.DownloadMbps > 0 ? $"{p.DownloadMbps:0.0} Mbps" : "— Mbps";
        if (_speedUlText != null) _speedUlText.Text = p.UploadMbps > 0 ? $"{p.UploadMbps:0.0} Mbps" : "— Mbps";
        if (_speedPingText != null) _speedPingText.Text = p.PingMs.HasValue ? $"{p.PingMs:0} ms / {p.JitterMs ?? 0:0.0}" : "— ms";
        if (_speedLossText != null) _speedLossText.Text = p.PacketLossPercent.HasValue ? $"{p.PacketLossPercent:0.0}%" : "—";
        if (_speedMetaText != null)
            _speedMetaText.Text = p.Stage == "ERROR" ? p.Error : $"{p.EngineLabel} · {p.Server} {(string.IsNullOrEmpty(p.Country) ? "" : $"({p.City}, {p.Country})")} {(string.IsNullOrEmpty(p.ExitIp) ? "" : $"· IP {p.ExitIp}")}";
        var running = p.Stage is "LOCATING" or "PINGING" or "DOWNLOADING" or "UPLOADING";
        if (_speedActionBtn != null) _speedActionBtn.Content = running ? S.StopTest : S.StartTest;
        if (p.Stage == "COMPLETED") RenderSpeedHistory();
    }

    private void RenderSpeedHistory()
    {
        if (_speedHistoryPanel == null) return;
        _speedHistoryPanel.Children.Clear();
        foreach (var h in _vault.Data.Preferences.SpeedTestHistory.Take(8))
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new StackPanel
            {
                Spacing = 1,
                Children =
                {
                    new TextBlock { Text = $"{h.EngineLabel} · {h.RouteLabel}", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = $"{DateTimeOffset.FromUnixTimeMilliseconds(h.TimestampMs).LocalDateTime:g} · IP {(string.IsNullOrEmpty(h.ExitIp) ? "—" : h.ExitIp)}", FontSize = 10.5, Foreground = MutedBrush }
                }
            });
            var rt = new TextBlock { Text = $"↓ {h.DownloadMbps:0.0}  ↑ {h.UploadMbps:0.0}", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(rt, 1);
            g.Children.Add(rt);
            _speedHistoryPanel.Children.Add(MakeCard(g, padding: new Thickness(12, 8)));
        }
    }

    // ------------------------------------------------------------------
    // TAB 4: SETTINGS
    // ------------------------------------------------------------------
    private Control BuildSettingsPage()
    {
        var scroller = new ScrollViewer();
        var prefs = _vault.Data.Preferences;

        var leftCol = new StackPanel { Spacing = 10 };
        leftCol.Children.Add(MakeSettingRow(S.Language, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children =
            {
                MakeChoiceChip("English", prefs.Language == "en", () => { _vault.Update(v => v.Preferences.Language = "en"); BuildShell(); }),
                MakeChoiceChip("فارسی", prefs.Language == "fa", () => { _vault.Update(v => v.Preferences.Language = "fa"); BuildShell(); })
            }
        }));
        leftCol.Children.Add(MakeSettingRow(S.Theme, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children =
            {
                MakeChoiceChip(S.DarkOled, IsDark, () => { _vault.Update(v => v.Preferences.ThemeMode = "dark"); BuildShell(); }),
                MakeChoiceChip(S.LightMode, !IsDark, () => { _vault.Update(v => v.Preferences.ThemeMode = "light"); BuildShell(); })
            }
        }));
        leftCol.Children.Add(MakeToggleSetting(S.MatteMode, prefs.MatteLowPowerMode, v => { _vault.Update(x => x.Preferences.MatteLowPowerMode = v); BuildShell(); }));
        leftCol.Children.Add(MakeToggleSetting(S.KillSwitchSetting, prefs.KillSwitchHold, v => _vault.Update(x => x.Preferences.KillSwitchHold = v)));
        leftCol.Children.Add(MakeToggleSetting(S.AutoReconnect, prefs.AutoReconnect, v => _vault.Update(x => x.Preferences.AutoReconnect = v)));
        leftCol.Children.Add(MakeToggleSetting(S.BypassLan, prefs.BypassLan, v => _vault.Update(x => x.Preferences.BypassLan = v)));
        leftCol.Children.Add(MakeToggleSetting(S.MlabConsent, prefs.MlabConsentGiven, v => _vault.Update(x => x.Preferences.MlabConsentGiven = v)));

        var dnsBox = new TextBox { Text = prefs.GlobalDns, Width = 170, CornerRadius = new CornerRadius(10) };
        dnsBox.LostFocus += (_, _) => _vault.Update(v => v.Preferences.GlobalDns = dnsBox.Text?.Trim() ?? "1.1.1.1");
        leftCol.Children.Add(MakeSettingRow(S.GlobalDns, dnsBox));

        var mtuBox = new TextBox { Text = prefs.GlobalMtu.ToString(), Width = 90, CornerRadius = new CornerRadius(10) };
        mtuBox.LostFocus += (_, _) => { if (int.TryParse(mtuBox.Text, out var m)) _vault.Update(v => v.Preferences.GlobalMtu = Math.Clamp(m, 1280, 9000)); };
        leftCol.Children.Add(MakeSettingRow(S.GlobalMtu, mtuBox));

        var rightCol = new StackPanel { Spacing = 10 };
        rightCol.Children.Add(MakeCard(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = S.StorageLocation, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush },
                new TextBlock { Text = AppPaths.DataDir, FontSize = 11, Foreground = AccentBrush, TextWrapping = TextWrapping.Wrap }
            }
        }));
        rightCol.Children.Add(MakeCard(new TextBlock { Text = S.PrivacyNote, FontSize = 11.5, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap }));

        // Dependencies & Repair card (live engine + driver health + one-click offline repair)
        var depRows = new StackPanel { Spacing = 5 };
        void RenderDeps()
        {
            depRows.Children.Clear();
            foreach (var item in DependencyManager.InspectAll())
            {
                var dotColor = item.Status switch
                {
                    "OK" => Brushes.LimeGreen,
                    "WARN" => Brushes.Goldenrod,
                    _ => Brushes.IndianRed
                };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                var dot = new Border
                {
                    Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                    Background = dotColor, Margin = new Thickness(0, 5, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                Grid.SetColumn(dot, 0);
                row.Children.Add(dot);
                var info = new StackPanel { Spacing = 1 };
                info.Children.Add(new TextBlock { Text = $"{item.Name} — {item.VersionOrDetail}", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, TextWrapping = TextWrapping.Wrap });
                info.Children.Add(new TextBlock { Text = item.PathOrHint, FontSize = 10, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(info, 1);
                row.Children.Add(info);
                var badge = new TextBlock { Text = item.Status, FontSize = 10, FontWeight = FontWeight.Bold, Foreground = dotColor, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(badge, 2);
                row.Children.Add(badge);
                depRows.Children.Add(row);
            }
        }
        RenderDeps();

        var repairStatus = new TextBlock { FontSize = 11, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var depCard = new StackPanel { Spacing = 8 };
        depCard.Children.Add(new TextBlock { Text = "Engines & Dependencies", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush });
        depCard.Children.Add(depRows);
        depCard.Children.Add(repairStatus);
        depCard.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                MakeSecondaryButton("Check Again", () => { DependencyManager.WriteStatusReport(); RenderDeps(); ShowToast("Dependency status refreshed."); }),
                MakeAccentButton("Repair Dependencies", async () =>
                {
                    repairStatus.IsVisible = true;
                    repairStatus.Foreground = MutedBrush;
                    repairStatus.Text = "Running dependency check / official OpenVPN MSI repair...";
                    var (ok, msg) = await DependencyManager.RepairDependenciesAsync();
                    repairStatus.Foreground = ok ? Brushes.LimeGreen : Brushes.IndianRed;
                    repairStatus.Text = msg;
                    RenderDeps();
                    ShowToast(msg, !ok);
                })
            }
        });
        rightCol.Children.Add(MakeCard(depCard));

        var diagPanel = new StackPanel { Spacing = 6 };
        diagPanel.Children.Add(new TextBlock { Text = S.Diagnostics, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush });
        var logBox = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, Height = IsWide ? 190 : 120, FontSize = 10.5,
            FontFamily = new FontFamily("monospace"),
            Text = string.Join("\n", _engine.GetLogs().Select(l => $"[{l.Timestamp}] {l.Level}/{l.Tag}: {l.Message}")),
            Background = CardAltBrush
        };
        diagPanel.Children.Add(logBox);
        diagPanel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                MakeSecondaryButton(S.ClearLogs, () => { _engine.ClearLogs(); logBox.Text = ""; }),
                MakeDangerButton(S.WipeVault, () => { _engine.Disconnect(); _vault.WipeAll(); ShowToast("Vault wiped."); RenderActiveTab(); })
            }
        });
        rightCol.Children.Add(MakeCard(diagPanel));

        var footer = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2, Margin = new Thickness(0, 6) };
        footer.Children.Add(new TextBlock { Text = $"{AppMeta.Name} v{AppMeta.Version} · sing-box {AppMeta.SingBoxVersion} · Xray {AppMeta.XrayVersion} · OpenVPN {AppMeta.OpenVpnVersion}", FontSize = 10.5, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center });
        footer.Children.Add(MakeLinkButton(AppMeta.AuthorCredit, 12, LinkBrush));
        rightCol.Children.Add(footer);

        if (IsWide)
        {
            var outer = new StackPanel { Spacing = 16, Margin = new Thickness(24, 20, 24, 20) };
            outer.Children.Add(new TextBlock { Text = S.TabSettings, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = FgBrush });
            var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,*") };
            Grid.SetColumn(leftCol, 0); cols.Children.Add(leftCol);
            Grid.SetColumn(rightCol, 2); cols.Children.Add(rightCol);
            outer.Children.Add(cols);
            scroller.Content = outer;
            return scroller;
        }

        var stack = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(16, 14, 16, 14),
            Children = { new TextBlock { Text = S.TabSettings, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = FgBrush }, leftCol, rightCol }
        };
        scroller.Content = stack;
        return scroller;
    }

    // ------------------------------------------------------------------
    // MODALS: 16-FAMILY ADD, IMPORT, EDIT (SIMPLE/ADVANCED + QUOTA), MANAGE ALL
    // ------------------------------------------------------------------
    private void ShowModal(string title, Control body)
    {
        var box = new Border
        {
            Background = CardBrush,
            BorderBrush = BorderBrushCard,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(18),
            Margin = new Thickness(20, 24),
            MinWidth = IsWide ? 440 : 0,
            MaxWidth = IsUltraWide ? 720 : (IsWide ? 600 : 460),
            MaxHeight = Math.Max(520, (Bounds.Height > 100 ? Bounds.Height : 680) - 56),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var hdr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        hdr.Children.Add(new TextBlock { Text = title, FontSize = 16.5, FontWeight = FontWeight.Bold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center });
        var closeBtn = new Button { Content = "✕", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = MutedBrush, FontSize = 16 };
        closeBtn.Click += (_, _) => CloseModal();
        Grid.SetColumn(closeBtn, 1);
        hdr.Children.Add(closeBtn);
        Grid.SetRow(hdr, 0);
        g.Children.Add(hdr);

        var sv = new ScrollViewer { Content = body };
        Grid.SetRow(sv, 1);
        g.Children.Add(sv);

        box.Child = g;
        _modalOverlay.Background = BrushOf("#CC000000");
        _modalOverlay.Child = box;
        _modalOverlay.IsVisible = true;
    }

    private void CloseModal()
    {
        _modalOverlay.IsVisible = false;
        _modalOverlay.Child = null;
    }

    private void OpenManageAllModal()
    {
        var sp = new StackPanel { Spacing = 8 };
        sp.Children.Add(MakeFullRowButton(S.PingAll, () =>
        {
            CloseModal();
            var ids = _vault.Data.Profiles.Select(p => p.Id).ToList();
            if (ids.Count == 0) { ShowToast("No configs to ping.", true); return; }
            _engine.StartBatchPing(ids, () => Dispatcher.UIThread.Post(() => { PopulateConfigsList(); RefreshLiveUi(); }));
            ShowToast($"Pinging {ids.Count} configs...");
        }));
        sp.Children.Add(MakeFullRowButton(S.StopPing, () => { _engine.StopBatchPing(); CloseModal(); }));
        sp.Children.Add(MakeFullRowButton(S.SelectFastest, () =>
        {
            var best = _vault.Data.Profiles.Where(p => p.LastLatencyMs.HasValue && !p.LastTestFailed && !p.Quota.IsExhausted).OrderBy(p => p.LastLatencyMs!.Value).FirstOrDefault();
            if (best == null) ShowToast("Run Ping All first to find a healthy server.", true);
            else { _vault.Update(v => v.Preferences.SelectedProfileId = best.Id); ShowToast($"Selected {best.Name} ({best.LastLatencyMs} ms)"); PopulateConfigsList(); }
            CloseModal();
        }));
        sp.Children.Add(MakeFullRowButton(S.SortByPing, () => { _sortMode = "ping"; PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeFullRowButton(S.SortByName, () => { _sortMode = "name"; PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeFullRowButton(S.SortByProto, () => { _sortMode = "proto"; PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeFullRowButton(S.RefreshSubs, async () =>
        {
            CloseModal();
            await RefreshSubscriptionsAsync();
        }));
        sp.Children.Add(MakeFullRowButton(S.RemoveDuplicates, () =>
        {
            int removed = 0;
            _vault.Update(v =>
            {
                var seen = new HashSet<string>();
                var keep = new List<VpnProfile>();
                foreach (var p in v.Profiles)
                {
                    if (seen.Add(ConfigParser.Fingerprint(p))) keep.Add(p);
                    else removed++;
                }
                v.Profiles = keep;
            });
            PopulateConfigsList();
            CloseModal();
            ShowToast($"Removed {removed} duplicates.");
        }));
        sp.Children.Add(MakeFullRowButton(S.BackupExport, async () =>
        {
            CloseModal();
            await ExportBackupAsync();
        }));
        sp.Children.Add(MakeFullRowButton(S.RestoreImport, async () =>
        {
            CloseModal();
            await RestoreBackupAsync();
        }));
        ShowModal(S.MenuTitle, sp);
    }

    private void OpenAddFamilyPickerModal()
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var fam in ProtocolCatalog.Families)
        {
            var captured = fam;
            var btn = new Button
            {
                Width = 192,
                Margin = new Thickness(4),
                Padding = new Thickness(10, 9),
                CornerRadius = new CornerRadius(14),
                Background = CardAltBrush,
                BorderBrush = BorderBrushCard,
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 9,
                    Children =
                    {
                        new Border
                        {
                            Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = BrushOf(fam.ColorHex),
                            Child = new TextBlock { Text = fam.ShortCode, FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                        },
                        new TextBlock { Text = S.IsRtl ? fam.NameFa : fam.NameEn, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                }
            };
            btn.Click += (_, _) => OpenImportMethodsModal(captured);
            wrap.Children.Add(btn);
        }
        ShowModal(S.AddConfig, wrap);
    }

    private void OpenImportMethodsModal(FamilyInfo fam)
    {
        var sp = new StackPanel { Spacing = 8 };
        var note = S.IsRtl ? fam.NoteFa : fam.NoteEn;
        if (!string.IsNullOrEmpty(note))
        {
            sp.Children.Add(new Border
            {
                Background = BrushOf(fam.IsLegacyWarning ? "#3A1C1C" : "#1D2638"),
                BorderBrush = fam.IsLegacyWarning ? RedBrush : BorderBrushCard,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8),
                Child = new TextBlock { Text = note, FontSize = 11.5, Foreground = FgBrush, TextWrapping = TextWrapping.Wrap }
            });
        }

        foreach (var method in fam.ImportMethods)
        {
            switch (method)
            {
                case "CLIPBOARD":
                    sp.Children.Add(MakeFullRowButton($"1. {S.ImportClipboard}", async () =>
                    {
                        var text = await (Clipboard?.GetTextAsync() ?? Task.FromResult<string?>(null));
                        if (string.IsNullOrWhiteSpace(text)) { ShowToast("Clipboard is empty.", true); return; }
                        HandleBatchImport(text);
                        CloseModal();
                    }, highlight: true));
                    break;
                case "QR":
                    sp.Children.Add(MakeFullRowButton(S.ImportQr, () => OpenPasteImportModal(S.ImportQr)));
                    break;
                case "FILE":
                    sp.Children.Add(MakeFullRowButton(S.ImportFile, async () =>
                    {
                        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.ImportFile, AllowMultiple = false });
                        if (files.Count > 0)
                        {
                            var content = await File.ReadAllTextAsync(files[0].Path.LocalPath);
                            HandleBatchImport(content);
                            CloseModal();
                        }
                    }));
                    break;
                case "SUBSCRIPTION":
                    sp.Children.Add(MakeFullRowButton(S.ImportSubscription, OpenSubscriptionModal));
                    break;
                case "MANUAL":
                    sp.Children.Add(MakeFullRowButton(S.AddManual, () =>
                    {
                        var proto = fam.Protocols[0];
                        var p = ProtocolSpecs.CreateManualDraft(proto, $"{fam.NameEn} New");
                        OpenEditProfileModal(p, isNew: true, startAdvanced: false, familyProtocols: fam.Protocols);
                    }));
                    break;
            }
        }
        ShowModal(S.IsRtl ? fam.NameFa : fam.NameEn, sp);
    }

    private void OpenPasteImportModal(string title)
    {
        var box = new TextBox { AcceptsReturn = true, Height = 120, Watermark = "Paste config URI, JSON, Base64, .conf, or .ovpn...", Background = CardAltBrush };
        var sp = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                box,
                MakeAccentButton(S.Save, () => { CloseModal(); HandleBatchImport(box.Text ?? ""); })
            }
        };
        ShowModal(title, sp);
    }

    private void OpenSubscriptionModal()
    {
        var nameBox = new TextBox { Watermark = "Subscription name", Text = "Subscription" };
        var urlBox = new TextBox { Watermark = "https://..." };
        var sp = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                nameBox, urlBox,
                MakeAccentButton(S.Save, async () =>
                {
                    var url = (urlBox.Text ?? "").Trim();
                    try
                    {
                        var meta = await ConfigParser.FetchSubscriptionAsync(url);
                        var sub = new SubscriptionItem { Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "Subscription" : nameBox.Text.Trim(), Url = url, LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                        CloseModal();
                        var added = HandleBatchImport(meta.Body, sub.Id, meta);
                        sub.LastCount = added;
                        _vault.Update(v => v.Subscriptions.Add(sub));
                    }
                    catch (Exception ex) { ShowToast($"Subscription error: {ex.Message}", true); }
                })
            }
        };
        ShowModal(S.ImportSubscription, sp);
    }

    private int HandleBatchImport(string raw, string subId = "", SubscriptionMeta? meta = null)
    {
        var report = ConfigParser.ParseBatch(raw, _vault.Data.Profiles);
        var added = 0;
        var incompleteQueue = new Queue<ImportItem>();
        _vault.Update(v =>
        {
            foreach (var it in report.Items)
            {
                if (it.Status == "IMPORTED" && it.Profile != null)
                {
                    if (!string.IsNullOrEmpty(subId)) it.Profile.SubscriptionId = subId;
                    if (meta != null)
                    {
                        it.Profile.Quota.ServerQuotaTotalBytes = meta.ServerTotal;
                        it.Profile.Quota.ServerQuotaUsedBytes = meta.ServerUsed;
                        it.Profile.Quota.ServerQuotaExpireAt = meta.ServerExpire;
                    }
                    v.Profiles.Add(it.Profile);
                    if (string.IsNullOrEmpty(v.Preferences.SelectedProfileId))
                        v.Preferences.SelectedProfileId = it.Profile.Id;
                    added++;
                }
                else if (it.Status == "INCOMPLETE" && it.Profile != null)
                {
                    if (!string.IsNullOrEmpty(subId)) it.Profile.SubscriptionId = subId;
                    if (meta != null)
                    {
                        it.Profile.Quota.ServerQuotaTotalBytes = meta.ServerTotal;
                        it.Profile.Quota.ServerQuotaUsedBytes = meta.ServerUsed;
                        it.Profile.Quota.ServerQuotaExpireAt = meta.ServerExpire;
                    }
                    incompleteQueue.Enqueue(it);
                }
            }
        });
        PopulateConfigsList();
        RefreshLiveUi();
        if (incompleteQueue.Count > 0)
        {
            PromptNextIncomplete(incompleteQueue, added, report);
            return added;
        }
        ShowToast($"Imported: {added} · Dup: {report.Duplicates} · Incomplete: {report.Incomplete} · Invalid: {report.Invalid + report.Incompatible}", added == 0 && (report.Invalid + report.Incompatible > 0));
        return added;
    }

    private void PromptNextIncomplete(Queue<ImportItem> queue, int alreadyImported, BatchImportReport report)
    {
        if (queue.Count == 0)
        {
            ShowToast($"Imported: {alreadyImported} · Dup: {report.Duplicates} · Invalid: {report.Invalid + report.Incompatible}");
            return;
        }
        var next = queue.Dequeue();
        var missingNames = next.MissingFields?.Select(k => ProtocolSpecs.FieldLabel(k, S.IsRtl)).ToArray() ?? [];
        var reasonText = S.IsRtl
            ? $"اطلاعات ضروری این کانفیگ ناقص است ({string.Join("، ", missingNames)}). لطفاً همین‌جا وارد کنید."
            : $"{(string.IsNullOrWhiteSpace(next.Reason) ? "Missing required field(s)" : next.Reason)}: {string.Join(", ", missingNames)}";
        OpenEditProfileModal(
            next.Profile!,
            isNew: true,
            startAdvanced: false,
            missingBanner: reasonText,
            onCompleted: () => PromptNextIncomplete(queue, alreadyImported + 1, report));
    }

    private void OpenProfileActionsModal(VpnProfile p)
    {
        var isActive = _engine.GetSnapshot().ActiveProfileId == p.Id && _engine.GetSnapshot().Phase == "CONNECTED";
        var fam = ProtocolCatalog.ForProtocol(p.Protocol);
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(MakeFullRowButton(isActive ? S.Disconnect : S.Connect, async () =>
        {
            CloseModal();
            if (isActive) _engine.Disconnect();
            else
            {
                _vault.Update(v => v.Preferences.SelectedProfileId = p.Id);
                await ConnectProfileAsync(p.Id);
            }
        }, highlight: true));
        sp.Children.Add(MakeFullRowButton(S.EditSimple, () => OpenEditProfileModal(p.Clone(), isNew: false, startAdvanced: false, familyProtocols: fam.Protocols)));
        sp.Children.Add(MakeFullRowButton(S.Ping, async () =>
        {
            CloseModal();
            var (ms, pt, ok, detail) = await _engine.ProbeProfileAsync(p, false);
            _vault.Update(v =>
            {
                var t = v.Profiles.FirstOrDefault(x => x.Id == p.Id);
                if (t == null) return;
                t.LastLatencyMs = ok ? ms : null; t.LastTestFailed = !ok; t.LastProbeType = pt; t.LastTestDetail = detail;
                t.LastTestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            });
            PopulateConfigsList();
            ShowToast($"{p.Name}: {(ok ? $"{ms} ms ({pt})" : detail)}", !ok);
        }));
        sp.Children.Add(MakeFullRowButton(S.TunnelHealth, async () =>
        {
            CloseModal();
            var (ms, pt, ok, detail) = await _engine.ProbeProfileAsync(p, true);
            ShowToast($"{p.Name} Health: {detail}", !ok);
        }));
        sp.Children.Add(MakeFullRowButton(S.Favorite, () => { _vault.Update(v => { var t = v.Profiles.FirstOrDefault(x => x.Id == p.Id); if (t != null) t.IsFavorite = !t.IsFavorite; }); PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeFullRowButton(S.Duplicate, () =>
        {
            var cp = p.Clone();
            cp.Id = Guid.NewGuid().ToString("N")[..16];
            cp.Name += " (Copy)";
            _vault.Update(v => v.Profiles.Add(cp));
            PopulateConfigsList();
            CloseModal();
        }));
        sp.Children.Add(MakeFullRowButton(S.ShareLink, async () =>
        {
            var link = ConfigParser.ExportShareLink(p);
            if (Clipboard != null) await Clipboard.SetTextAsync(link);
            ShowToast("Share link copied to clipboard.");
            CloseModal();
        }));
        sp.Children.Add(MakeFullRowButton(S.Delete, () =>
        {
            if (_engine.GetSnapshot().ActiveProfileId == p.Id) _engine.Disconnect();
            _vault.Update(v => v.Profiles.RemoveAll(x => x.Id == p.Id));
            PopulateConfigsList();
            RefreshLiveUi();
            CloseModal();
        }, danger: true));
        ShowModal(p.Name, sp);
    }

    private void OpenEditProfileModal(
        VpnProfile draft,
        bool isNew,
        bool startAdvanced,
        string[]? familyProtocols = null,
        string? missingBanner = null,
        Action? onCompleted = null)
    {
        var original = draft.Clone();
        var advanced = startAdvanced;
        var isRtl = S.IsRtl;

        var container = new StackPanel { Spacing = 8 };

        if (!string.IsNullOrWhiteSpace(missingBanner))
        {
            container.Children.Add(new Border
            {
                Background = BrushOf("#382B0E"),
                BorderBrush = AmberBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(11, 8),
                Child = new TextBlock { Text = missingBanner, FontSize = 11.5, Foreground = BrushOf("#FFE29A"), TextWrapping = TextWrapping.Wrap }
            });
        }

        // Variant selector if protocol family has multiple types (e.g., L2TP/IPsec vs L2TP, VLESS vs VMess, SOCKS5 vs HTTP Proxy)
        var variantPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (familyProtocols != null && familyProtocols.Length > 1)
        {
            container.Children.Add(variantPanel);
        }

        var advSwitch = new ToggleSwitch { IsChecked = advanced, OnContent = "ON", OffContent = "OFF" };
        var advRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        advRow.Children.Add(new TextBlock { Text = S.AdvancedMode, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(advSwitch, 1);
        advRow.Children.Add(advSwitch);
        container.Children.Add(MakeCard(advRow, padding: new Thickness(12, 6)));

        var fieldsPanel = new StackPanel { Spacing = 7 };
        container.Children.Add(fieldsPanel);

        void RebuildVariants()
        {
            if (familyProtocols == null || familyProtocols.Length <= 1) return;
            variantPanel.Children.Clear();
            foreach (var vp in familyProtocols)
            {
                var captured = vp;
                var label = vp switch
                {
                    Protos.L2TP_IPSEC => "L2TP / IPsec",
                    Protos.L2TP => "L2TP (Plain)",
                    Protos.HTTP_PROXY => "HTTP Proxy",
                    _ => vp
                };
                variantPanel.Children.Add(MakeChoiceChip(label, draft.Protocol == vp, () =>
                {
                    if (draft.Protocol == captured) return;
                    var oldDefault = ProtocolSpecs.DefaultPort(draft.Protocol);
                    draft.Protocol = captured;
                    if (draft.Port == oldDefault || draft.Port <= 0) draft.Port = ProtocolSpecs.DefaultPort(captured);
                    draft.Transport = ProtocolSpecs.DefaultTransport(captured);
                    draft.Tls = ProtocolSpecs.DefaultTls(captured);
                    if (string.IsNullOrEmpty(draft.Method)) draft.Method = ProtocolSpecs.DefaultMethod(captured);
                    RebuildVariants();
                    RebuildFields();
                }));
            }
        }

        void RebuildFields()
        {
            fieldsPanel.Children.Clear();
            var pr = draft.Protocol;

            // --- SIMPLE MODE: Only Display Name + truly required / credential fields! ---
            fieldsPanel.Children.Add(LabeledInput(isRtl ? "نام نمایشی (اختیاری)" : "Display Name (optional)", draft.Name, v => draft.Name = v));
            fieldsPanel.Children.Add(LabeledInput((isRtl ? "آدرس سرور (Server Host / IP)" : "Server Host / IP") + " *", draft.Server, v => draft.Server = v));

            // Protocols using Username & Password (OpenVPN, SSTP, L2TP, L2TP/IPsec, IKEv2, Cisco OpenConnect, PPTP, SSH, SOCKS5, HTTP Proxy)
            if (ProtocolSpecs.UsesUsernamePassword(pr))
            {
                var reqUp = ProtocolSpecs.RequiresUsernamePassword(pr, draft);
                var star = reqUp ? " *" : (isRtl ? " (اختیاری)" : " (optional)");
                var userLabel = (isRtl ? "نام کاربری (Username)" : "Username") + (pr == Protos.SSH ? " *" : star);
                var passLabel = (isRtl ? "رمز عبور (Password)" : "Password") + (pr == Protos.SSH ? (isRtl ? " (یا کلید در پیشرفته)" : " (or Key in Advanced)") : star);
                fieldsPanel.Children.Add(LabeledInput(userLabel, draft.Username, v => draft.Username = v));
                fieldsPanel.Children.Add(LabeledInput(passLabel, draft.Password, v => draft.Password = v, isPass: true));
            }

            // Protocol-specific REQUIRED credentials (always visible in Simple Mode!)
            if (pr == Protos.L2TP_IPSEC)
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "کلید اشتراکی (IPsec PSK)" : "Pre-shared Key (IPsec PSK)") + " *", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true));

            if (pr == Protos.OPENCONNECT)
                fieldsPanel.Children.Add(LabeledInput(isRtl ? "گروه احراز هویت (Auth Group - اختیاری)" : "Auth Group (optional)", draft.AuthGroup, v => draft.AuthGroup = v));

            if (pr is Protos.VLESS or Protos.VMESS or Protos.TUIC)
                fieldsPanel.Children.Add(LabeledInput("UUID *", draft.Uuid, v => draft.Uuid = v));

            if (pr is Protos.TROJAN or Protos.SHADOWSOCKS or Protos.SSR or Protos.HYSTERIA2 or Protos.TUIC)
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "رمز عبور / توکن (Password)" : "Password") + " *", draft.Password, v => draft.Password = v, isPass: true));

            if (pr is Protos.SHADOWSOCKS or Protos.SSR)
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "روش رمزنگاری (Cipher / Method)" : "Cipher / Method") + " *", string.IsNullOrEmpty(draft.Method) ? "aes-256-gcm" : draft.Method, v => draft.Method = v));

            if (pr == Protos.WIREGUARD)
            {
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "کلید خصوصی (Private Key)" : "Private Key") + " *", draft.PrivateKey, v => draft.PrivateKey = v, isPass: true));
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "کلید عمومی سرور (Peer Public Key)" : "Peer Public Key") + " *", draft.PublicKey, v => draft.PublicKey = v));
            }

            if (pr == Protos.MTPROTO)
                fieldsPanel.Children.Add(LabeledInput((isRtl ? "کلید سکرت تلگرام (Secret)" : "Secret") + " *", draft.Secret, v => draft.Secret = v));

            // Smart defaults summary when in Simple Mode (Port, Transport, MTU stay tucked inside Advanced Mode!)
            if (!advanced)
            {
                fieldsPanel.Children.Add(new Border
                {
                    Background = CardAltBrush,
                    BorderBrush = BorderBrushCard,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7),
                    Child = new TextBlock
                    {
                        Text = ProtocolSpecs.DefaultsSummary(draft, isRtl),
                        FontSize = 11,
                        Foreground = MutedBrush,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
                return;
            }

            // --- ADVANCED MODE: Optional tuning fields (Port, MTU, DNS, TLS, Transport, Keys, RawConfig, Quota) ---
            fieldsPanel.Children.Add(LabeledInput(isRtl ? "پورت (Port)" : "Port", (draft.Port > 0 ? draft.Port : ProtocolSpecs.DefaultPort(pr)).ToString(), v => { if (int.TryParse(v, out var pt)) draft.Port = pt; }));

            if (pr is Protos.OPENVPN or Protos.VLESS or Protos.VMESS or Protos.TROJAN)
                fieldsPanel.Children.Add(LabeledInput(isRtl ? "پروتکل انتقال (Transport)" : "Transport (tcp/udp/ws/grpc/httpupgrade)", draft.Transport, v => draft.Transport = v));

            if (pr == Protos.VMESS)
                fieldsPanel.Children.Add(LabeledInput("Security / Cipher (auto)", draft.Method, v => draft.Method = v));

            if (pr == Protos.SSH)
                fieldsPanel.Children.Add(LabeledInput(isRtl ? "کلید خصوصی SSH (جایگزین رمز)" : "SSH Private Key (PEM - optional)", draft.PrivateKey, v => draft.PrivateKey = v, isMultiline: true));

            if (pr == Protos.IKEV2)
                fieldsPanel.Children.Add(LabeledInput(isRtl ? "کلید اشتراکی PSK (اختیاری)" : "IPsec Pre-shared Key (optional)", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true));

            if (pr == Protos.WIREGUARD)
            {
                fieldsPanel.Children.Add(LabeledInput("Preshared Key (optional)", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true));
                fieldsPanel.Children.Add(LabeledInput("Tunnel Address (CIDR)", string.IsNullOrEmpty(draft.Address) ? "10.0.0.2/32" : draft.Address, v => draft.Address = v));
            }

            if (pr is Protos.VLESS or Protos.VMESS or Protos.TROJAN)
            {
                fieldsPanel.Children.Add(MakeToggleSetting("TLS", draft.Tls, v => draft.Tls = v));
                fieldsPanel.Children.Add(LabeledInput("SNI", draft.Sni, v => draft.Sni = v));
                fieldsPanel.Children.Add(LabeledInput("Host", draft.Host, v => draft.Host = v));
                fieldsPanel.Children.Add(LabeledInput("Path / ServiceName", draft.Path, v => draft.Path = v));
                fieldsPanel.Children.Add(LabeledInput("Fingerprint (chrome/firefox)", draft.Fingerprint, v => draft.Fingerprint = v));
                fieldsPanel.Children.Add(LabeledInput("ALPN", draft.Alpn, v => draft.Alpn = v));
                if (pr == Protos.VLESS)
                {
                    fieldsPanel.Children.Add(LabeledInput("Flow (xtls-rprx-vision)", draft.Flow, v => draft.Flow = v));
                    fieldsPanel.Children.Add(LabeledInput("REALITY Public Key (pbk)", draft.PublicKey, v => draft.PublicKey = v));
                    fieldsPanel.Children.Add(LabeledInput("REALITY Short ID (sid)", draft.ShortId, v => draft.ShortId = v));
                }
            }

            if (pr == Protos.HYSTERIA2)
            {
                fieldsPanel.Children.Add(LabeledInput("SNI", draft.Sni, v => draft.Sni = v));
                fieldsPanel.Children.Add(LabeledInput("Obfs (salamander)", draft.Obfs, v => draft.Obfs = v));
                fieldsPanel.Children.Add(LabeledInput("Obfs Password", draft.ObfsPassword, v => draft.ObfsPassword = v, isPass: true));
            }

            if (pr == Protos.TUIC)
            {
                fieldsPanel.Children.Add(LabeledInput("SNI", draft.Sni, v => draft.Sni = v));
                fieldsPanel.Children.Add(LabeledInput("ALPN (h3)", draft.Alpn, v => draft.Alpn = v));
                fieldsPanel.Children.Add(LabeledInput("Congestion Control (bbr)", draft.CongestionCtrl, v => draft.CongestionCtrl = v));
                fieldsPanel.Children.Add(LabeledInput("UDP Relay Mode (native)", draft.UdpRelayMode, v => draft.UdpRelayMode = v));
            }

            if (pr is Protos.SSTP or Protos.OPENCONNECT or Protos.IKEV2 or Protos.HTTP_PROXY)
            {
                if (pr == Protos.HTTP_PROXY)
                    fieldsPanel.Children.Add(MakeToggleSetting("TLS (HTTPS Proxy)", draft.Tls, v => draft.Tls = v));
                fieldsPanel.Children.Add(LabeledInput(pr == Protos.IKEV2 ? "Remote ID / SNI" : "SNI", draft.Sni, v => draft.Sni = v));
            }

            if (pr is Protos.VLESS or Protos.VMESS or Protos.TROJAN or Protos.HYSTERIA2 or Protos.TUIC or Protos.OPENVPN or Protos.SSTP or Protos.OPENCONNECT or Protos.HTTP_PROXY)
                fieldsPanel.Children.Add(MakeToggleSetting(isRtl ? "رد بررسی گواهی TLS (ناامن)" : "Allow Insecure TLS (not recommended)", draft.AllowInsecure, v => draft.AllowInsecure = v));

            if (pr is Protos.OPENVPN or Protos.WIREGUARD or Protos.IKEV2 or Protos.OPENCONNECT)
                fieldsPanel.Children.Add(LabeledInput(isRtl ? "متن خام کانفیگ / گواهی (.ovpn / .conf / PEM)" : "Raw Config / Certificate (.ovpn / .conf / PEM)", draft.RawConfig, v => draft.RawConfig = v, isMultiline: true));

            if (pr != Protos.MTPROTO)
            {
                fieldsPanel.Children.Add(LabeledInput("DNS (optional)", draft.Dns, v => draft.Dns = v));
                fieldsPanel.Children.Add(LabeledInput("MTU", (draft.Mtu is >= 1280 and <= 9000 ? draft.Mtu : 1420).ToString(), v => { if (int.TryParse(v, out var m)) draft.Mtu = m; }));
            }

            // Data Usage Limit (independent per-profile quota!)
            var qPanel = new StackPanel { Spacing = 6 };
            qPanel.Children.Add(new TextBlock { Text = S.DataQuotaTitle, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = FgBrush });
            qPanel.Children.Add(MakeToggleSetting(S.QuotaEnabled, draft.Quota.Enabled, v => draft.Quota.Enabled = v));
            qPanel.Children.Add(LabeledInput("Limit Value (e.g. 50)", draft.Quota.LimitValue.ToString("0.#"), v => { if (double.TryParse(v, out var lv)) draft.Quota.LimitValue = lv; }));
            var unitRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            unitRow.Children.Add(MakeChoiceChip("GB", draft.Quota.Unit == "GB", () => { draft.Quota.Unit = "GB"; RebuildFields(); }));
            unitRow.Children.Add(MakeChoiceChip("GiB", draft.Quota.Unit == "GiB", () => { draft.Quota.Unit = "GiB"; RebuildFields(); }));
            qPanel.Children.Add(unitRow);
            var used = draft.Quota.UsedTotalBytes;
            var rem = Math.Max(0, draft.Quota.LimitBytes - used);
            qPanel.Children.Add(new TextBlock { Text = $"Local: ↓ {Formatters.Bytes(draft.Quota.UsedRxBytes)}  ↑ {Formatters.Bytes(draft.Quota.UsedTxBytes)} · Remaining: {Formatters.Bytes(rem)}", FontSize = 11, Foreground = MutedBrush });
            if (draft.Quota.ServerQuotaTotalBytes.HasValue)
                qPanel.Children.Add(new TextBlock { Text = $"Server Reported: {Formatters.Bytes(draft.Quota.ServerQuotaUsedBytes ?? 0)} / {Formatters.Bytes(draft.Quota.ServerQuotaTotalBytes.Value)}", FontSize = 11, Foreground = AccentBrush });
            qPanel.Children.Add(MakeSecondaryButton(S.QuotaReset, () => { draft.Quota.UsedRxBytes = 0; draft.Quota.UsedTxBytes = 0; draft.Quota.LimitReached = false; draft.Quota.WarnedThisCycle = false; RebuildFields(); }));
            fieldsPanel.Children.Add(MakeCard(qPanel, padding: new Thickness(10, 8)));
        }

        advSwitch.IsCheckedChanged += (_, _) => { advanced = advSwitch.IsChecked == true; RebuildFields(); };
        RebuildVariants();
        RebuildFields();

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        btnRow.Children.Add(MakeAccentButton(S.Save, () =>
        {
            if (draft.Port <= 0 || draft.Port > 65535) draft.Port = ProtocolSpecs.DefaultPort(draft.Protocol);
            if (string.IsNullOrWhiteSpace(draft.Transport)) draft.Transport = ProtocolSpecs.DefaultTransport(draft.Protocol);
            if (draft.Protocol is Protos.SHADOWSOCKS or Protos.SSR && string.IsNullOrWhiteSpace(draft.Method)) draft.Method = "aes-256-gcm";
            if (draft.Protocol == Protos.VMESS && string.IsNullOrWhiteSpace(draft.Method)) draft.Method = "auto";
            if (draft.Mtu < 1280 || draft.Mtu > 9000) draft.Mtu = 1420;

            var missing = ProtocolSpecs.GetMissingRequiredFields(draft);
            if (missing.Count > 0)
            {
                var labels = string.Join(isRtl ? "، " : ", ", missing.Select(k => ProtocolSpecs.FieldLabel(k, isRtl)));
                ShowToast(isRtl ? $"فیلدهای ضروری را وارد کنید: {labels}" : $"Required field(s) missing: {labels}", true);
                return;
            }

            if (string.IsNullOrWhiteSpace(draft.Name))
                draft.Name = $"{draft.Protocol} {draft.Server.Trim()}";
            draft.Server = draft.Server.Trim();
            draft.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _vault.Update(v =>
            {
                if (isNew) { v.Profiles.Add(draft); v.Preferences.SelectedProfileId = draft.Id; }
                else
                {
                    var idx = v.Profiles.FindIndex(x => x.Id == draft.Id);
                    if (idx >= 0) v.Profiles[idx] = draft;
                }
            });
            PopulateConfigsList();
            RefreshLiveUi();
            CloseModal();
            ShowToast($"Saved {draft.Name}");
            onCompleted?.Invoke();
        }));
        btnRow.Children.Add(MakeSecondaryButton(S.Revert, () => OpenEditProfileModal(original.Clone(), isNew, advanced, familyProtocols, missingBanner, onCompleted)));
        btnRow.Children.Add(MakeSecondaryButton(S.Cancel, () => { CloseModal(); onCompleted?.Invoke(); }));
        container.Children.Add(btnRow);

        var modalTitle = isNew
            ? (isRtl ? $"افزودن {draft.Protocol}" : $"Add {draft.Protocol}")
            : $"{S.EditSimple} · {draft.Protocol}";
        ShowModal(modalTitle, container);
    }

    // ------------------------------------------------------------------
    // ACTIONS & REFRESH LOOP
    // ------------------------------------------------------------------
    private async Task ToggleConnectAsync()
    {
        var snap = _engine.GetSnapshot();
        if (snap.Phase is "CONNECTED" or "CONNECTING" or "KILL_SWITCH_HOLD")
        {
            _engine.Disconnect();
            return;
        }
        var selId = _vault.Data.Preferences.SelectedProfileId;
        if (string.IsNullOrEmpty(selId))
        {
            _activeTab = "configs"; BuildTabBar(); RenderActiveTab();
            ShowToast(S.NoConfigSelected, true);
            return;
        }
        await ConnectProfileAsync(selId);
    }

    private async Task ConnectProfileAsync(string id)
    {
        try
        {
            await _engine.ConnectAsync(id);
            RefreshLiveUi();
            PopulateConfigsList();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, true);
            RefreshLiveUi();
        }
    }

    private async Task RefreshSubscriptionsAsync()
    {
        var subs = _vault.Data.Subscriptions.ToList();
        if (subs.Count == 0) { ShowToast("No subscriptions saved yet.", true); return; }
        int totalAdded = 0;
        foreach (var sub in subs)
        {
            try
            {
                var meta = await ConfigParser.FetchSubscriptionAsync(sub.Url);
                totalAdded += HandleBatchImport(meta.Body, sub.Id, meta);
            }
            catch (Exception ex) { ShowToast($"{sub.Name}: {ex.Message}", true); }
        }
        ShowToast($"Subscriptions refreshed ({totalAdded} new).");
    }

    private async Task ExportBackupAsync()
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = S.BackupExport, SuggestedFileName = "iranvpn-backup.json" });
        if (f != null)
        {
            await File.WriteAllTextAsync(f.Path.LocalPath, _vault.ExportBackupJson());
            ShowToast($"Saved backup to {f.Name}");
        }
    }

    private async Task RestoreBackupAsync()
    {
        var fs = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.RestoreImport, AllowMultiple = false });
        if (fs.Count > 0)
        {
            try
            {
                var json = await File.ReadAllTextAsync(fs[0].Path.LocalPath);
                var count = _vault.ImportBackupJson(json);
                PopulateConfigsList();
                RefreshLiveUi();
                ShowToast($"Restored {count} configs.");
            }
            catch (Exception ex) { ShowToast($"Restore failed: {ex.Message}", true); }
        }
    }

    private void RefreshLiveUi()
    {
        var snap = _engine.GetSnapshot();
        var prefs = _vault.Data.Preferences;
        var sel = _vault.Data.Profiles.FirstOrDefault(x => x.Id == prefs.SelectedProfileId);

        if (_homeStatusText != null)
        {
            _homeStatusText.Text = snap.Phase switch
            {
                "CONNECTED" => S.Connected,
                "CONNECTING" => S.Connecting,
                "KILL_SWITCH_HOLD" => S.KillSwitchHold,
                "ERROR" => S.ErrorState,
                _ => S.Disconnected
            };
        }
        if (_homePowerBtn != null && _homePowerHalo != null)
        {
            var (bg, bd, halo) = snap.Phase switch
            {
                "CONNECTED" => ("#00B85A", "#4FF09A", "#2600C864"),
                "CONNECTING" => ("#2E7DFF", "#7DB0FF", "#262E7DFF"),
                "KILL_SWITCH_HOLD" or "ERROR" => ("#D93025", "#FF7B72", "#26D93025"),
                _ => ("#2D2F3A", "#4B4F61", "#1A3A3A48")
            };
            _homePowerBtn.Background = BrushOf(bg);
            _homePowerBtn.BorderBrush = BrushOf(bd);
            _homePowerHalo.Background = BrushOf(halo);
        }
        if (_homeRouteBadge != null) _homeRouteBadge.Text = snap.RouteMode;
        if (_sidebarStatusText != null)
        {
            _sidebarStatusText.Text = snap.Phase switch
            {
                "CONNECTED" => S.Connected,
                "CONNECTING" => S.Connecting,
                "KILL_SWITCH_HOLD" => S.KillSwitchHold,
                "ERROR" => S.ErrorState,
                _ => S.Disconnected
            };
            _sidebarStatusText.Foreground = snap.Phase switch
            {
                "CONNECTED" => GreenBrush,
                "CONNECTING" => AccentBrush,
                "KILL_SWITCH_HOLD" or "ERROR" => RedBrush,
                _ => FgBrush
            };
        }
        if (_sidebarRouteText != null) _sidebarRouteText.Text = string.IsNullOrEmpty(snap.ExitIp) ? snap.RouteMode : $"{snap.RouteMode} · {snap.ExitIp}";
        if (_homeRouteHint != null)
            _homeRouteHint.Text = prefs.FullTunnelMode
                ? (snap.IsElevated ? "TUN (Full Tunnel · Elevated)" : "System Proxy (Standard User)")
                : "Proxy Only (127.0.0.1 mixed)";
        if (_homeActiveName != null) _homeActiveName.Text = sel?.Name ?? S.NoConfigSelected;
        if (_homeActiveProto != null) _homeActiveProto.Text = sel != null ? $"{sel.Protocol} · {sel.Server}:{sel.Port}" : "—";
        if (_homeActivePing != null)
        {
            _homeActivePing.Text = sel?.LastLatencyMs.HasValue == true ? $"{sel.LastLatencyMs} ms" : (sel?.LastTestFailed == true ? "Timeout" : "—");
            _homeActivePing.Foreground = sel?.LastLatencyMs.HasValue == true
                ? (sel.LastLatencyMs < 150 ? GreenBrush : (sel.LastLatencyMs < 400 ? AmberBrush : RedBrush))
                : MutedBrush;
        }
        if (_homeDlText != null) _homeDlText.Text = Formatters.Rate(snap.RxBytesPerSec);
        if (_homeUlText != null) _homeUlText.Text = Formatters.Rate(snap.TxBytesPerSec);
        if (_homeTotalText != null) _homeTotalText.Text = Formatters.Bytes(snap.RxBytes + snap.TxBytes);
        if (_homeDurText != null) _homeDurText.Text = snap.Phase == "CONNECTED" ? Formatters.Duration(snap.ConnectedSinceMs) : "00:00";
        if (_homeExitIpText != null) _homeExitIpText.Text = $"{S.ExitIp}: {(string.IsNullOrEmpty(snap.ExitIp) ? "—" : snap.ExitIp)}  ·  {S.Ping}: {(snap.LatencyMs.HasValue ? $"{snap.LatencyMs} ms" : "—")}";
        _homeSparkline?.UpdateSeries(snap.RxHistory, snap.TxHistory);

        if (_speedRoutePill != null)
            _speedRoutePill.Text = snap.Phase == "CONNECTED" ? $"VPN · {snap.ActiveProfileName} ({snap.RouteMode})" : "Direct Internet";

        if (_batchBar != null && _batchText != null)
        {
            var (running, done, total) = _engine.GetBatchStatus();
            _batchBar.IsVisible = running;
            if (running) _batchText.Text = $"Pinging {done} / {total}...";
        }
    }

    private void ShowToast(string msg, bool isError = false)
    {
        _toastText.Text = msg;
        _toastBanner.Background = isError ? BrushOf("#D93025") : BrushOf("#1E3A5F");
        _toastBanner.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _toastTimer.Tick += (_, _) => { _toastBanner.IsVisible = false; _toastTimer?.Stop(); };
        _toastTimer.Start();
    }

    // ------------------------------------------------------------------
    // UI HELPERS
    // ------------------------------------------------------------------
    private static IBrush BrushOf(string hex) => new SolidColorBrush(Color.Parse(hex));

    private Border MakeCard(Control child, Thickness? padding = null) => new()
    {
        Background = CardBrush,
        BorderBrush = BorderBrushCard,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(16),
        Padding = padding ?? new Thickness(12, 10),
        Child = child
    };

    private Button MakeLinkButton(string text, double fontSize, IBrush fg)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = fg,
            TextDecorations = TextDecorations.Underline
        };
        var btn = new Button
        {
            Content = tb,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        btn.Click += (_, _) => OpenExternalUrl(AppMeta.AuthorGitHubUrl);
        return btn;
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private Button MakeIconPillButton(string glyph, double fontSize, Action onClick, bool accent = false)
    {
        var btn = new Button
        {
            Content = glyph,
            Width = 38, Height = 38,
            CornerRadius = new CornerRadius(19),
            FontSize = fontSize,
            FontWeight = FontWeight.Bold,
            Background = accent ? AccentBrush : CardBrush,
            BorderBrush = accent ? AccentBrush : BorderBrushCard,
            BorderThickness = new Thickness(1),
            Foreground = accent ? Brushes.White : FgBrush,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeAccentButton(string label, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Background = AccentBrush,
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 10),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeSecondaryButton(string label, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Background = CardAltBrush,
            BorderBrush = BorderBrushCard,
            BorderThickness = new Thickness(1),
            Foreground = FgBrush,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 9)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeDangerButton(string label, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Background = BrushOf("#441C1C"),
            BorderBrush = RedBrush,
            BorderThickness = new Thickness(1),
            Foreground = RedBrush,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 9)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeFullRowButton(string label, Action onClick, bool highlight = false, bool danger = false)
    {
        var btn = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = highlight ? BrushOf("#1E3354") : (danger ? BrushOf("#3D1A1A") : CardAltBrush),
            BorderBrush = highlight ? AccentBrush : (danger ? RedBrush : BorderBrushCard),
            BorderThickness = new Thickness(1),
            Foreground = danger ? RedBrush : FgBrush,
            FontWeight = highlight ? FontWeight.SemiBold : FontWeight.Normal,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeChoiceChip(string label, bool selected, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Background = selected ? AccentBrush : CardAltBrush,
            Foreground = selected ? Brushes.White : FgBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 6),
            FontSize = 12,
            FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Border MakeSettingRow(string label, Control rightControl)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(rightControl, 1);
        g.Children.Add(rightControl);
        return MakeCard(g, padding: new Thickness(14, 9));
    }

    private Border MakeToggleSetting(string label, bool initial, Action<bool> onChanged)
    {
        var ts = new ToggleSwitch { IsChecked = initial, OnContent = "", OffContent = "" };
        ts.IsCheckedChanged += (_, _) => onChanged(ts.IsChecked == true);
        return MakeSettingRow(label, ts);
    }

    private Control LabeledInput(string label, string value, Action<string> onChange, bool isPass = false, bool isMultiline = false)
    {
        var tb = new TextBox
        {
            Text = value ?? "",
            PasswordChar = isPass ? '•' : '\0',
            AcceptsReturn = isMultiline,
            TextWrapping = isMultiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Height = isMultiline ? 88 : double.NaN,
            FontFamily = isMultiline ? new FontFamily("monospace") : FontFamily.Default,
            FontSize = isMultiline ? 11 : 13,
            CornerRadius = new CornerRadius(10),
            Background = CardAltBrush,
            BorderBrush = BorderBrushCard
        };
        tb.TextChanged += (_, _) => onChange(tb.Text ?? "");

        Control inputCtrl = tb;
        if (isPass)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(tb);
            var eyeBtn = new Button
            {
                Content = "Show",
                FontSize = 11,
                Background = CardAltBrush,
                BorderBrush = BorderBrushCard,
                BorderThickness = new Thickness(1),
                Foreground = MutedBrush,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 6),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            eyeBtn.Click += (_, _) =>
            {
                var hidden = tb.PasswordChar == '•';
                tb.PasswordChar = hidden ? '\0' : '•';
                eyeBtn.Content = hidden ? "Hide" : "Show";
            };
            Grid.SetColumn(eyeBtn, 1);
            g.Children.Add(eyeBtn);
            inputCtrl = g;
        }

        return new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = label, FontSize = 11.5, Foreground = MutedBrush },
                inputCtrl
            }
        };
    }
}
