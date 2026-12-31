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
using IranVPN.Core.Domain;
using IranVPN.Core.Localization;
using IranVPN.Core.Parsing;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Engines.Services;
using IranVPN.Platform;

namespace IranVPN.App;

public sealed partial class MainWindow : Window
{
    private readonly VaultStore _vault;
    private readonly QuotaTracker _quota;
    private readonly ConnectionSupervisor _supervisor;
    private readonly PingService _ping = new();
    private readonly SpeedTestService _speed = new();

    private AppStrings S => StringsCatalog.Get(_vault.Data.Preferences.Language);
    private bool IsDark => _vault.Data.Preferences.ThemeMode != "light";
    private bool IsMatte => _vault.Data.Preferences.MatteLowPowerMode;

    // Theme brushes (PRISM Obsidian Glass dark / Porcelain light; opaque-backed so text never collides!)
    private IBrush BgBrush => BrushOf(IsDark ? "#07080B" : "#EEF0F4");
    private IBrush SurfaceBrush => BrushOf(IsDark ? (IsMatte ? "#0F1117" : "#101218") : "#FFFFFF");
    private IBrush SurfaceAltBrush => BrushOf(IsDark ? "#171B24" : "#E6E9F0");
    private IBrush ModalBgBrush => BrushOf(IsDark ? "#0C0E13" : "#FFFFFF");
    private IBrush BorderGlassBrush => BrushOf(IsDark ? "#262C3B" : "#CBD2DF");
    private IBrush FgBrush => BrushOf(IsDark ? "#ECEEF4" : "#111318");
    private IBrush MutedBrush => BrushOf(IsDark ? "#8F96A8" : "#4F5666");
    private IBrush AccentBrush => BrushOf(IsDark ? "#2FC489" : "#087F53");
    private IBrush AccentSoftBrush => BrushOf(IsDark ? "#112A22" : "#DCF5EA");
    private IBrush AccentTextBrush => BrushOf(IsDark ? "#04150E" : "#FFFFFF");
    private IBrush GreenBrush => BrushOf(IsDark ? "#2FC489" : "#087F53");
    private IBrush AmberBrush => BrushOf(IsDark ? "#F2B54A" : "#A35F00");
    private IBrush RedBrush => BrushOf(IsDark ? "#F55C84" : "#C42D58");

    // Layout state
    private Grid _rootGrid = null!;
    private Grid _shellGrid = null!;
    private Border _navContainer = null!;
    private ContentControl _bodyHost = null!;
    private Border _modalOverlay = null!;
    private TextBlock _modalTitle = null!;
    private ContentControl _modalBody = null!;
    private Border _toastBanner = null!;
    private TextBlock _toastText = null!;
    private Border _splashOverlay = null!;
    private DispatcherTimer _uiTimer = null!;
    private DispatcherTimer? _toastTimer;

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
    private bool _speedForceDirect;
    private string _customSpeedUrl = "";

    // Live Home controls
    private Button? _connectBtn;
    private TextBlock? _connectIconText;
    private TextBlock? _homeStatusText;
    private TextBlock? _homeServerText;
    private TextBlock? _homeProtoText;
    private TextBlock? _homePingText;
    private TextBlock? _homeExitIpText;
    private TextBlock? _homeDownText;
    private TextBlock? _homeUpText;
    private TextBlock? _homeUsedText;
    private TextBlock? _homeDurationText;
    private TextBlock? _homeRouteText;
    private SparklineControl? _homeSparkline;
    private StackPanel? _configsListHost;
    private TextBlock? _configsCountBadge;
    private TextBlock? _pingProgressText;
    private SpeedGaugeControl? _speedGauge;
    private TextBlock? _speedStageText;
    private TextBlock? _speedMetricsText;
    private TextBlock? _speedRouteText;
    private Button? _speedStartBtn;

    private readonly Bitmap? _logoBitmap;

    public MainWindow()
    {
        _vault = new VaultStore();
        _quota = new QuotaTracker(_vault);
        _supervisor = new ConnectionSupervisor(_vault, _quota);

        Title = $"{AppMeta.Name} v{AppMeta.Version}";
        Width = 980;
        Height = 680;
        MinWidth = 420;
        MinHeight = 560;
        Background = BgBrush;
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

        BuildRootLayers();
        BuildShell();
        InitUpdater();

        SizeChanged += (_, _) => ApplyResponsiveLayout();
        Closing += async (_, _) =>
        {
            _uiTimer.Stop();
            _pingAllCts?.Cancel();
            _speed.Stop();
            await _supervisor.DisposeAsync();
        };

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _uiTimer.Tick += (_, _) =>
        {
            var snap = _supervisor.Snapshot;
            if (_homeDurationText != null)
                _homeDurationText.Text = snap.StartedAtMs > 0 ? Formatters.Duration(snap.StartedAtMs) : "00:00";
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
                try
                {
                    var bytes = await File.ReadAllBytesAsync(Program.InitialImportFile);
                    var report = ConfigParser.ParseFileBytes(bytes, Path.GetFileName(Program.InitialImportFile), _vault.Data.Profiles);
                    _activeTab = "configs";
                    BuildShell();
                    ApplyBatchReport(report);
                }
                catch (Exception ex)
                {
                    _activeTab = "configs";
                    BuildShell();
                    ShowToast($"Could not read file: {ex.Message}", true);
                }
            });
        }
    }

    private void BuildRootLayers()
    {
        _rootGrid = new Grid { Background = BgBrush };
        _shellGrid = new Grid();
        _navContainer = new Border { ZIndex = 2 };
        _bodyHost = new ContentControl();

        // Modal overlay (opaque-backed frosted surface so text NEVER overlaps!)
        _modalTitle = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center };
        _modalBody = new ContentControl();
        var closeBtn = new Button
        {
            Content = "✕", Width = 32, Height = 32, CornerRadius = new CornerRadius(16),
            Background = SurfaceAltBrush, Foreground = FgBrush,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        closeBtn.Click += (_, _) => CloseModal();
        var modalHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        modalHeader.Children.Add(_modalTitle);
        Grid.SetColumn(closeBtn, 1);
        modalHeader.Children.Add(closeBtn);

        var modalCard = new Border
        {
            MaxWidth = 540, MaxHeight = 580, Margin = new Thickness(20), Padding = new Thickness(18),
            CornerRadius = new CornerRadius(22),
            Background = ModalBgBrush,
            BorderBrush = BorderGlassBrush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new DockPanel
            {
                Children =
                {
                    SetDock(modalHeader, Dock.Top),
                    new ScrollViewer { Content = _modalBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
                }
            }
        };
        _modalOverlay = new Border
        {
            IsVisible = false, ZIndex = 20,
            Background = new SolidColorBrush(Color.FromArgb(205, 0, 0, 0)),
            Child = modalCard
        };

        // Toast notification
        _toastText = new TextBlock { FontSize = 12.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
        _toastBanner = new Border
        {
            IsVisible = false, ZIndex = 30,
            Margin = new Thickness(20, 0, 20, 78),
            Padding = new Thickness(14, 10),
            CornerRadius = new CornerRadius(14),
            Background = BrushOf("#1E293B"),
            BorderBrush = AccentBrush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            MaxWidth = 540,
            Child = _toastText
        };

        // Memorial splash overlay (18 & 19 Dey) — shown once per process
        _splashOverlay = BuildSplashOverlay();

        _rootGrid.Children.Add(_shellGrid);
        _rootGrid.Children.Add(_modalOverlay);
        _rootGrid.Children.Add(_toastBanner);
        _rootGrid.Children.Add(_splashOverlay);
        Content = _rootGrid;
    }

    private Border BuildSplashOverlay()
    {
        var logo = _logoBitmap != null
            ? (Control)new Border
            {
                Width = 126, Height = 126, CornerRadius = new CornerRadius(26), ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new Image { Source = _logoBitmap, Width = 126, Height = 126, Stretch = Stretch.UniformToFill }
            }
            : new Border { Width = 96, Height = 96, CornerRadius = new CornerRadius(24), Background = AccentBrush };

        var sp = new StackPanel
        {
            Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            Children =
            {
                logo,
                new TextBlock { Text = S.SplashTitleFa, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = S.SplashSubFa, FontSize = 13.5, Foreground = BrushOf("#CBD5E1"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap },
                new Border { Height = 1, Width = 120, Background = BrushOf("#334155"), Margin = new Thickness(0, 6) },
                new TextBlock { Text = S.SplashTitleEn, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = S.SplashSubEn, FontSize = 12.5, Foreground = BrushOf("#94A3B8"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap }
            }
        };

        var bottomCredit = new TextBlock
        {
            Text = AppMeta.AuthorCredit, FontSize = 12, Foreground = BrushOf("#94A3B8"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 28)
        };

        return new Border
        {
            ZIndex = 50,
            Background = Brushes.Black,
            Child = new Grid { Children = { sp, bottomCredit } }
        };
    }

    private void ShowSplashOnce()
    {
        _splashOverlay.IsVisible = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _splashOverlay.IsVisible = false;
        };
        timer.Start();
    }

    private void BuildShell()
    {
        RequestedThemeVariant = IsDark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        Background = BgBrush;
        FlowDirection = S.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _rootGrid.Background = BgBrush;
        ApplyResponsiveLayout();
        RenderActiveTab();
        UpdateHomeLive(_supervisor.Snapshot);
    }

    private void ApplyResponsiveLayout()
    {
        var wide = Bounds.Width >= 760 || Width >= 760;
        _shellGrid.Children.Clear();
        _shellGrid.RowDefinitions.Clear();
        _shellGrid.ColumnDefinitions.Clear();

        if (wide)
        {
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition(206, GridUnitType.Pixel));
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            _shellGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));

            _navContainer.Child = BuildSidebarNav();
            _navContainer.Background = SurfaceBrush;
            _navContainer.BorderBrush = BorderGlassBrush;
            _navContainer.BorderThickness = new Thickness(0, 0, 1, 0);
            _navContainer.Margin = new Thickness(0);
            _navContainer.CornerRadius = new CornerRadius(0);
            Grid.SetColumn(_navContainer, 0);
            Grid.SetRow(_navContainer, 0);

            Grid.SetColumn(_bodyHost, 1);
            Grid.SetRow(_bodyHost, 0);
            _shellGrid.Children.Add(_navContainer);
            _shellGrid.Children.Add(_bodyHost);
        }
        else
        {
            _shellGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
            _shellGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            _navContainer.Child = BuildBottomNav();
            _navContainer.Background = SurfaceBrush;
            _navContainer.BorderBrush = BorderGlassBrush;
            _navContainer.BorderThickness = new Thickness(1);
            _navContainer.Margin = new Thickness(14, 0, 14, 12);
            _navContainer.CornerRadius = new CornerRadius(24);
            Grid.SetRow(_navContainer, 1);
            Grid.SetRow(_bodyHost, 0);
            _shellGrid.Children.Add(_bodyHost);
            _shellGrid.Children.Add(_navContainer);
        }
    }

    private Control BuildSidebarNav()
    {
        var sp = new StackPanel { Spacing = 8, Margin = new Thickness(14, 20) };
        sp.Children.Add(BuildBrandHeader(compact: true));
        sp.Children.Add(new Border { Height = 1, Background = BorderGlassBrush, Margin = new Thickness(0, 8) });
        foreach (var (id, icon, label) in NavItems())
            sp.Children.Add(MakeNavButton(id, icon, label, vertical: true));
        sp.Children.Add(new Border { Height = 1, Background = BorderGlassBrush, Margin = new Thickness(0, 10) });
        sp.Children.Add(new TextBlock
        {
            Text = S.PreReleaseBanner, FontSize = 10, Foreground = AmberBrush,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0)
        });
        return sp;
    }

    private Control BuildBottomNav()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), Margin = new Thickness(6) };
        var items = NavItems();
        for (var i = 0; i < items.Length; i++)
        {
            var btn = MakeNavButton(items[i].id, items[i].icon, items[i].label, vertical: false);
            Grid.SetColumn(btn, i);
            grid.Children.Add(btn);
        }
        return grid;
    }

    private (string id, string icon, string label)[] NavItems() =>
    [
        ("home", "◉", S.TabHome),
        ("configs", "☰", $"{S.TabConfigs} ({_vault.Data.Profiles.Count})"),
        ("speed", "⚡", S.TabSpeed),
        ("settings", "⚙", S.TabSettings)
    ];

    private Button MakeNavButton(string id, string icon, string label, bool vertical)
    {
        var active = _activeTab == id;
        var btn = new Button
        {
            CornerRadius = new CornerRadius(14),
            Padding = vertical ? new Thickness(12, 10) : new Thickness(6, 8),
            Background = active ? AccentSoftBrush : Brushes.Transparent,
            BorderBrush = active ? AccentBrush : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = vertical ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Content = vertical
                ? (Control)new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = icon, FontSize = 15, Foreground = active ? AccentBrush : MutedBrush },
                        new TextBlock { Text = label, FontSize = 13, FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, Foreground = active ? FgBrush : MutedBrush }
                    }
                }
                : new StackPanel
                {
                    Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = icon, FontSize = 15, Foreground = active ? AccentBrush : MutedBrush, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = label.Split(' ')[0], FontSize = 10.5, Foreground = active ? FgBrush : MutedBrush, HorizontalAlignment = HorizontalAlignment.Center }
                    }
                }
        };
        btn.Click += (_, _) =>
        {
            _activeTab = id;
            BuildShell();
        };
        return btn;
    }

    private Control BuildBrandHeader(bool compact)
    {
        var sz = compact ? 38 : 44;
        var logo = _logoBitmap != null
            ? (Control)new Border
            {
                Width = sz, Height = sz, CornerRadius = new CornerRadius(10), ClipToBounds = true,
                Child = new Image { Source = _logoBitmap, Width = sz, Height = sz, Stretch = Stretch.UniformToFill }
            }
            : new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = AccentBrush };

        var credit = new TextBlock
        {
            Text = AppMeta.AuthorCredit, FontSize = 11, Foreground = AccentBrush,
            TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand)
        };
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
                        new TextBlock { Text = S.AppName, FontSize = compact ? 15 : 18, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                        credit
                    }
                }
            }
        };
    }

    private void RenderActiveTab()
    {
        bool transition = lastMotionTab is not null && lastMotionTab != _activeTab;
        lastMotionTab = _activeTab;
        _bodyHost.Content = _activeTab switch
        {
            "home" => BuildHomeView(),
            "configs" => BuildConfigsView(),
            "speed" => BuildSpeedView(),
            _ => BuildSettingsView()
        };
        if (transition && _bodyHost.Content is Control page) _ = FadeOnceAsync(page);
    }

    // ------------------------------------------------------------------
    // TAB 1: HOME (fixed single-screen, zero scrolling!)
    // ------------------------------------------------------------------
    private Control BuildHomeView()
    {
        var prefs = _vault.Data.Preferences;
        var sel = _vault.Data.Profiles.FirstOrDefault(x => x.Id == prefs.SelectedProfileId);
        var wide = Bounds.Width >= 760 || Width >= 760;

        var topBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        topBar.Children.Add(wide
            ? new TextBlock { Text = S.TabHome, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center }
            : BuildBrandHeader(compact: true));

        var ftSwitch = new ToggleSwitch { IsChecked = prefs.FullTunnelMode, OnContent = S.FullTunnel, OffContent = S.ProxyOnly, FontSize = 11.5 };
        ftSwitch.IsCheckedChanged += (_, _) =>
        {
            _vault.Update(v => v.Preferences.FullTunnelMode = ftSwitch.IsChecked == true);
            UpdateHomeLive(_supervisor.Snapshot);
        };
        Grid.SetColumn(ftSwitch, 1);
        topBar.Children.Add(ftSwitch);

        // Giant circular glass Connect button
        _connectIconText = new TextBlock { Text = "⏻", FontSize = 54, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _connectBtn = new Button
        {
            Width = 172, Height = 172, CornerRadius = new CornerRadius(86),
            Background = BrushOf("#272F3D"),
            BorderBrush = BorderGlassBrush,
            BorderThickness = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = _connectIconText
        };
        _connectBtn.Click += async (_, _) => await ToggleConnectAsync();

        _homeStatusText = new TextBlock { Text = S.Disconnected, FontSize = 19, FontWeight = FontWeight.Bold, Foreground = FgBrush, HorizontalAlignment = HorizontalAlignment.Center };
        _homeRouteText = new TextBlock { Text = "Direct (No VPN)", FontSize = 11.5, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        var switchBtn = MakeSecondaryButton(sel != null ? $"⇄ {sel.Name}" : S.NoConfigSelected, OpenQuickServerPicker);
        switchBtn.HorizontalAlignment = HorizontalAlignment.Center;

        var leftCol = new StackPanel
        {
            Spacing = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _connectBtn, _homeStatusText, _homeRouteText, switchBtn }
        };

        // Right column: telemetry metrics + sparkline
        _homeServerText = MetricValue(sel?.Name ?? "—");
        _homeProtoText = MetricValue(sel != null ? $"{sel.Protocol} · {ProtocolCatalog.ResolveEffectiveEngine(sel)}" : "—");
        _homePingText = MetricValue(sel?.LastLatencyMs.HasValue == true ? $"{sel.LastLatencyMs} ms" : "—");
        _homeExitIpText = MetricValue("—");
        _homeDownText = MetricValue("0 B/s");
        _homeUpText = MetricValue("0 B/s");
        _homeUsedText = MetricValue("0 B");
        _homeDurationText = MetricValue("00:00");

        var metricsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto")
        };
        AddMetricCell(metricsGrid, 0, 0, S.ActiveServer, _homeServerText);
        AddMetricCell(metricsGrid, 0, 1, S.Protocol, _homeProtoText);
        AddMetricCell(metricsGrid, 1, 0, S.Ping, _homePingText);
        AddMetricCell(metricsGrid, 1, 1, S.ExitIp, _homeExitIpText);
        AddMetricCell(metricsGrid, 2, 0, S.Download, _homeDownText);
        AddMetricCell(metricsGrid, 2, 1, S.Upload, _homeUpText);
        AddMetricCell(metricsGrid, 3, 0, S.TotalUsed, _homeUsedText);
        AddMetricCell(metricsGrid, 3, 1, S.Duration, _homeDurationText);

        _homeSparkline = new SparklineControl { Height = 82, Margin = new Thickness(4, 2), IsDark = IsDark };
        var sparkCard = MakeCard(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = $"{S.Download} (Green) · {S.Upload} (Blue)", FontSize = 10.5, Foreground = MutedBrush },
                _homeSparkline
            }
        }, padding: new Thickness(12, 10));

        var rightCol = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { metricsGrid, sparkCard } };

        var mainContent = new Grid();
        if (wide)
        {
            mainContent.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            mainContent.ColumnDefinitions.Add(new ColumnDefinition(1.25, GridUnitType.Star));
            leftCol.Margin = new Thickness(0, 0, 9, 0);
            rightCol.Margin = new Thickness(9, 0, 0, 0);
            Grid.SetColumn(leftCol, 0);
            Grid.SetColumn(rightCol, 1);
            mainContent.Children.Add(leftCol);
            mainContent.Children.Add(rightCol);
        }
        else
        {
            mainContent.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            mainContent.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
            leftCol.Margin = new Thickness(0, 0, 0, 7);
            rightCol.Margin = new Thickness(0, 7, 0, 0);
            Grid.SetRow(leftCol, 0);
            Grid.SetRow(rightCol, 1);
            mainContent.Children.Add(leftCol);
            mainContent.Children.Add(rightCol);
        }

        return new DockPanel
        {
            Margin = new Thickness(20, 16, 20, 14),
            Children = { SetDock(topBar, Dock.Top), mainContent }
        };
    }

    private void AddMetricCell(Grid g, int r, int c, string label, TextBlock valueTb)
    {
        var card = MakeCard(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, FontSize = 10.5, Foreground = MutedBrush },
                valueTb
            }
        }, padding: new Thickness(11, 8));
        card.Margin = new Thickness(c == 0 ? 0 : 4, r == 0 ? 0 : 4, c == 1 ? 0 : 4, r == 3 ? 0 : 4);
        Grid.SetRow(card, r);
        Grid.SetColumn(card, c);
        g.Children.Add(card);
    }

    private TextBlock MetricValue(string text) => new()
    {
        Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    private void UpdateHomeLive(ConnectionSnapshot snap)
    {
        if (_connectBtn == null || _homeStatusText == null) return;
        var (statusLabel, btnBg, borderCol) = snap.Phase switch
        {
            ConnectionPhase.Connected => (S.Connected, "#0E3B2B", "#2FC489"),
            ConnectionPhase.Preparing => (S.Preparing, "#172554", "#38BDF8"),
            ConnectionPhase.Connecting => (S.Connecting, "#172554", "#38BDF8"),
            ConnectionPhase.VerifyingTunnel => (S.Verifying, "#172554", "#2FCBE6"),
            ConnectionPhase.Reconnecting => (S.Reconnecting, "#451A03", "#F2B54A"),
            ConnectionPhase.KillSwitchHold => (S.KillSwitchHold, "#4C0519", "#F55C84"),
            ConnectionPhase.Error => (S.ErrorState, "#4C0519", "#F55C84"),
            _ => (S.Disconnected, IsDark ? "#171B24" : "#334155", IsDark ? "#2F374A" : "#475569")
        };

        ApplyConnectMotion(_connectBtn, btnBg, borderCol);
        _homeStatusText.Text = statusLabel;
        _homeRouteText!.Text = string.IsNullOrWhiteSpace(snap.StatusDetail) ? snap.RouteLabel : snap.StatusDetail;

        var sel = _vault.Data.Profiles.FirstOrDefault(x => x.Id == _vault.Data.Preferences.SelectedProfileId);
        if (_homeServerText != null) _homeServerText.Text = string.IsNullOrEmpty(snap.ActiveProfileName) ? (sel?.Name ?? "—") : snap.ActiveProfileName;
        if (_homeProtoText != null) _homeProtoText.Text = string.IsNullOrEmpty(snap.ActiveProtocol)
            ? (sel != null ? $"{sel.Protocol} · {ProtocolCatalog.ResolveEffectiveEngine(sel)}" : "—")
            : $"{snap.ActiveProtocol} · {snap.ActiveEngine}";
        if (_homePingText != null) _homePingText.Text = snap.LatencyMs.HasValue
            ? $"{snap.LatencyMs} ms ({snap.ProbeType})"
            : (sel?.LastLatencyMs.HasValue == true ? $"{sel.LastLatencyMs} ms" : "—");
        if (_homeExitIpText != null) _homeExitIpText.Text = string.IsNullOrEmpty(snap.ExitIp) ? "—" : snap.ExitIp;
        if (_homeDownText != null) _homeDownText.Text = Formatters.Rate(snap.DownBps);
        if (_homeUpText != null) _homeUpText.Text = Formatters.Rate(snap.UpBps);
        if (_homeUsedText != null) _homeUsedText.Text = Formatters.Bytes(snap.SessionRxBytes + snap.SessionTxBytes);
        if (_homeSparkline != null)
        {
            _homeSparkline.PrimarySeries = _supervisor.DownHistory.ToList();
            _homeSparkline.SecondarySeries = _supervisor.UpHistory.ToList();
            _homeSparkline.InvalidateVisual();
        }
    }

    private void OpenQuickServerPicker()
    {
        var sp = new StackPanel { Spacing = 6 };
        if (_vault.Data.Profiles.Count == 0)
            sp.Children.Add(new TextBlock { Text = S.NoConfigSelected, Foreground = MutedBrush });
        foreach (var p in _vault.Data.Profiles)
        {
            var captured = p;
            sp.Children.Add(MakeRowButton($"{p.Name}  ·  {p.Protocol}  ({(p.LastLatencyMs.HasValue ? p.LastLatencyMs + " ms" : "—")})", () =>
            {
                _vault.Update(v => v.Preferences.SelectedProfileId = captured.Id);
                CloseModal();
                RenderActiveTab();
                UpdateHomeLive(_supervisor.Snapshot);
            }));
        }
        ShowModal(S.ActiveServer, sp);
    }

    // ------------------------------------------------------------------
    // TAB 2: UNIFIED CONFIGS (Left hamburger ☰, Right + add button)
    // ------------------------------------------------------------------
    private Control BuildConfigsView()
    {
        var menuBtn = new Button
        {
            Content = "☰", Width = 40, Height = 38, CornerRadius = new CornerRadius(12),
            Background = SurfaceAltBrush, Foreground = FgBrush, FontSize = 16,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        menuBtn.Click += (_, _) => OpenManageAllModal();

        _configsCountBadge = new TextBlock
        {
            Text = $"{S.TabConfigs} ({_vault.Data.Profiles.Count})",
            FontSize = 18, FontWeight = FontWeight.Bold, Foreground = FgBrush,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };

        var searchToggleBtn = new Button
        {
            Content = "🔍", Width = 38, Height = 38, CornerRadius = new CornerRadius(12),
            Background = (_searchExpanded || !string.IsNullOrEmpty(_searchQuery)) ? AccentSoftBrush : SurfaceAltBrush,
            BorderBrush = (_searchExpanded || !string.IsNullOrEmpty(_searchQuery)) ? AccentBrush : BorderGlassBrush,
            BorderThickness = new Thickness(1),
            Foreground = FgBrush, FontSize = 15,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        searchToggleBtn.Click += (_, _) =>
        {
            _searchExpanded = !_searchExpanded;
            if (!_searchExpanded) _searchQuery = "";
            RenderActiveTab();
        };

        var addBtn = new Button
        {
            Content = "+", Width = 40, Height = 38, CornerRadius = new CornerRadius(12),
            Background = AccentBrush, Foreground = AccentTextBrush, FontSize = 20, FontWeight = FontWeight.Bold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        addBtn.Click += (_, _) => OpenFamilyPickerModal();

        var rightActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { searchToggleBtn, addBtn } };
        var topBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 6) };
        topBar.Children.Add(menuBtn);
        Grid.SetColumn(_configsCountBadge, 1);
        topBar.Children.Add(_configsCountBadge);
        Grid.SetColumn(rightActions, 2);
        topBar.Children.Add(rightActions);

        var searchBox = new TextBox
        {
            Text = _searchQuery, Watermark = S.SearchPlaceholder,
            Background = SurfaceBrush, Foreground = FgBrush, CornerRadius = new CornerRadius(12),
            IsVisible = _searchExpanded || !string.IsNullOrEmpty(_searchQuery)
        };
        searchBox.TextChanged += (_, _) => { _searchQuery = searchBox.Text ?? ""; PopulateConfigsList(); };

        _pingProgressText = new TextBlock { Text = _pingAllStatus, FontSize = 11.5, Foreground = AccentBrush, IsVisible = !string.IsNullOrEmpty(_pingAllStatus), Margin = new Thickness(4, 2, 0, 0) };

        _configsListHost = new StackPanel { Spacing = 5 };
        PopulateConfigsList();

        var header = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8), Children = { topBar, searchBox, _pingProgressText } };
        if (_multiSelectMode)
        {
            var bulkBar = new WrapPanel { Orientation = Orientation.Horizontal };
            Control Spaced(Control c) { c.Margin = new Thickness(0, 0, 6, 4); return c; }
            bulkBar.Children.Add(Spaced(new TextBlock { Text = $"{_selectedIds.Count} selected", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center }));
            bulkBar.Children.Add(Spaced(MakeSecondaryButton("Select All", () =>
            {
                foreach (var x in GetFilteredSortedProfiles()) _selectedIds.Add(x.Id);
                RenderActiveTab();
            })));
            bulkBar.Children.Add(Spaced(MakeSecondaryButton("Clear", () => { _selectedIds.Clear(); RenderActiveTab(); })));
            bulkBar.Children.Add(Spaced(MakeSecondaryButton("Ping Selected", () =>
            {
                var subset = _vault.Data.Profiles.Where(x => _selectedIds.Contains(x.Id)).ToList();
                if (subset.Count == 0) { ShowToast("No configs selected.", true); return; }
                StartPingAll(subset);
            })));
            bulkBar.Children.Add(Spaced(MakeSecondaryButton(S.RemoveDuplicates, OpenRemoveDuplicatesModal)));
            bulkBar.Children.Add(Spaced(MakeDangerButton($"Delete Selected ({_selectedIds.Count})", () =>
            {
                var ids = _selectedIds.ToHashSet();
                if (ids.Count == 0) { ShowToast("No configs selected.", true); return; }
                var body = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = $"Delete {ids.Count} selected config(s)? This cannot be undone.", Foreground = FgBrush, TextWrapping = TextWrapping.Wrap },
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 8,
                            Children =
                            {
                                MakeDangerButton("Confirm Delete", async () =>
                                {
                                    if (ids.Contains(_supervisor.Snapshot.ActiveProfileId ?? ""))
                                        await _supervisor.DisconnectAsync();
                                    _vault.Update(v =>
                                    {
                                        v.Profiles.RemoveAll(x => ids.Contains(x.Id));
                                        if (ids.Contains(v.Preferences.SelectedProfileId ?? ""))
                                            v.Preferences.SelectedProfileId = v.Profiles.FirstOrDefault()?.Id ?? "";
                                    });
                                    _selectedIds.Clear();
                                    _multiSelectMode = false;
                                    CloseModal();
                                    BuildShell();
                                    ShowToast($"Deleted {ids.Count} config(s).");
                                }),
                                MakeSecondaryButton(S.Cancel, CloseModal)
                            }
                        }
                    }
                };
                ShowModal("Confirm Bulk Delete", body);
            })));
            bulkBar.Children.Add(Spaced(MakeSecondaryButton(S.Cancel, () => { _selectedIds.Clear(); _multiSelectMode = false; BuildShell(); })));
            header.Children.Add(bulkBar);
        }

        return new DockPanel
        {
            Margin = new Thickness(20, 16, 20, 14),
            Children =
            {
                SetDock(header, Dock.Top),
                new ScrollViewer { Content = _configsListHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            }
        };
    }

    private List<VpnProfile> GetFilteredSortedProfiles()
    {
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
        return q.ToList();
    }

    private void PopulateConfigsList()
    {
        if (_configsListHost == null) return;
        _configsListHost.Children.Clear();
        if (_configsCountBadge != null) _configsCountBadge.Text = $"{S.TabConfigs} ({_vault.Data.Profiles.Count})";

        var items = GetFilteredSortedProfiles();
        if (items.Count == 0)
        {
            _configsListHost.Children.Add(MakeCard(new TextBlock { Text = S.NoConfigSelected, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center }, padding: new Thickness(18)));
            return;
        }

        var cols = Bounds.Width >= 1220 ? 3 : (Bounds.Width >= 760 ? 2 : 1);
        var selectedId = _vault.Data.Preferences.SelectedProfileId;

        for (var i = 0; i < items.Count; i += cols)
        {
            var rowGrid = new Grid();
            for (var c = 0; c < cols; c++) rowGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            for (var c = 0; c < cols && i + c < items.Count; c++)
            {
                var card = BuildCompactConfigCard(items[i + c], items[i + c].Id == selectedId);
                card.Margin = new Thickness(c == 0 ? 0 : 4, 0, c == cols - 1 ? 0 : 4, 0);
                Grid.SetColumn(card, c);
                rowGrid.Children.Add(card);
            }
            _configsListHost.Children.Add(rowGrid);
        }
    }

    private Control BuildCompactConfigCard(VpnProfile p, bool isSelected)
    {
        var fam = ProtocolCatalog.ForProtocol(p.Protocol);
        var badge = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(9),
            Background = BrushOf(fam.ColorHex),
            Child = new TextBlock { Text = fam.ShortCode, FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };

        var pingColor = p.LastTestFailed ? RedBrush : !p.LastLatencyMs.HasValue ? MutedBrush : p.LastLatencyMs < 150 ? GreenBrush : p.LastLatencyMs < 350 ? AmberBrush : RedBrush;
        var pingText = p.LastTestFailed ? "Timeout" : p.LastLatencyMs.HasValue ? $"{p.LastLatencyMs} ms" : "—";
        var effEng = ProtocolCatalog.ResolveEffectiveEngine(p);

        var title = new TextBlock { Text = (p.IsFavorite ? "★ " : "") + p.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        var sub = new TextBlock { Text = $"{p.Protocol} · {effEng}" + (p.Quota.Enabled ? $" · {Formatters.Bytes(p.Quota.UsedTotalBytes)}/{p.Quota.LimitValue:0.#}{p.Quota.Unit}" : ""), FontSize = 10, Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        var infoStack = new StackPanel { Spacing = 0.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), Children = { title, sub } };

        var pingTb = new TextBlock { Text = pingText, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = pingColor, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };

        var menuBtn = new Button
        {
            Content = "⋮", Width = 28, Height = 28, CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent, Foreground = FgBrush, FontSize = 15,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        menuBtn.Click += (_, _) => OpenProfileActionsModal(p);

        Control leftControl = badge;
        if (_multiSelectMode)
        {
            var cb = new CheckBox { IsChecked = _selectedIds.Contains(p.Id), VerticalAlignment = VerticalAlignment.Center };
            cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) _selectedIds.Add(p.Id); else _selectedIds.Remove(p.Id); };
            leftControl = cb;
        }

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        row.Children.Add(leftControl);
        Grid.SetColumn(infoStack, 1); row.Children.Add(infoStack);
        Grid.SetColumn(pingTb, 2); row.Children.Add(pingTb);
        Grid.SetColumn(menuBtn, 3); row.Children.Add(menuBtn);

        var card = new Border
        {
            Padding = new Thickness(9, 6),
            CornerRadius = new CornerRadius(12),
            Background = isSelected ? AccentSoftBrush : SurfaceBrush,
            BorderBrush = isSelected ? AccentBrush : BorderGlassBrush,
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = row
        };
        card.PointerPressed += (_, e) =>
        {
            if (e.Source == menuBtn) return;
            _vault.Update(v => v.Preferences.SelectedProfileId = p.Id);
            PopulateConfigsList();
            UpdateHomeLive(_supervisor.Snapshot);
        };
        return card;
    }

    private void OpenManageAllModal()
    {
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(MakeRowButton(S.PingAll, () => { CloseModal(); StartPingAll(); }, highlight: true));
        if (_pingAllCts != null) sp.Children.Add(MakeRowButton(S.StopPing, () => { _pingAllCts?.Cancel(); CloseModal(); }, danger: true));
        sp.Children.Add(MakeRowButton(S.SelectFastest, () =>
        {
            var best = _vault.Data.Profiles.Where(p => p.LastLatencyMs.HasValue && !p.LastTestFailed && !p.Quota.IsExhausted).OrderBy(p => p.LastLatencyMs!.Value).FirstOrDefault();
            CloseModal();
            if (best == null) ShowToast("No healthy pinged server found. Run Ping All first.", true);
            else { _vault.Update(v => v.Preferences.SelectedProfileId = best.Id); PopulateConfigsList(); ShowToast($"Selected {best.Name} ({best.LastLatencyMs} ms)"); }
        }));
        sp.Children.Add(MakeRowButton($"{S.SortByPing} / {S.SortByName}", () =>
        {
            _sortMode = _sortMode switch { "recent" => "ping", "ping" => "name", "name" => "proto", _ => "recent" };
            CloseModal(); PopulateConfigsList(); ShowToast($"Sort: {_sortMode}");
        }));
        sp.Children.Add(MakeRowButton($"Filter: {_filterMode} (All / Healthy / Fav)", () =>
        {
            _filterMode = _filterMode switch { "all" => "healthy", "healthy" => "fav", _ => "all" };
            CloseModal(); PopulateConfigsList();
        }));
        sp.Children.Add(MakeRowButton("Multi-Select / Bulk Delete", () => { _multiSelectMode = !_multiSelectMode; _selectedIds.Clear(); CloseModal(); BuildShell(); }));
        sp.Children.Add(MakeRowButton($"Manage Subscriptions ({_vault.Data.Subscriptions.Count})", OpenSubscriptionsModal));
        sp.Children.Add(MakeRowButton(S.RefreshSubs, async () => { CloseModal(); await RefreshSubscriptionsAsync(); }));
        sp.Children.Add(MakeRowButton(S.BackupExport, async () => { CloseModal(); await ExportBackupAsync(); }));
        sp.Children.Add(MakeRowButton(S.RestoreImport, async () => { CloseModal(); await RestoreBackupAsync(); }));
        sp.Children.Add(MakeRowButton(S.RemoveDuplicates, OpenRemoveDuplicatesModal));
        ShowModal(S.MenuTitle, sp);
    }

    private void OpenRemoveDuplicatesModal()
    {
        var dups = ConfigParser.FindDuplicates(_vault.Data.Profiles);
        if (dups.Count == 0) { CloseModal(); ShowToast("No duplicate configs found."); return; }
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = $"Found {dups.Count} duplicate config(s):", Foreground = FgBrush });
        body.Children.Add(new TextBlock { Text = string.Join("\n", dups.Take(8).Select(d => $"• {d.Name} ({d.Protocol})")), Foreground = MutedBrush, FontSize = 11.5 });
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                MakeDangerButton("Confirm Delete Duplicates", () =>
                {
                    var ids = dups.Select(x => x.Id).ToHashSet();
                    _vault.Update(v => v.Profiles.RemoveAll(x => ids.Contains(x.Id)));
                    CloseModal(); PopulateConfigsList(); ShowToast($"Removed {dups.Count} duplicate(s).");
                }),
                MakeSecondaryButton(S.Cancel, CloseModal)
            }
        });
        ShowModal(S.RemoveDuplicates, body);
    }

    private void OpenSubscriptionsModal()
    {
        var subs = _vault.Data.Subscriptions.ToList();
        var sp = new StackPanel { Spacing = 8 };
        if (subs.Count == 0)
        {
            sp.Children.Add(new TextBlock { Text = "No subscriptions saved yet.", Foreground = MutedBrush });
        }
        else
        {
            foreach (var sub in subs)
            {
                var captured = sub;
                var owned = _vault.Data.Profiles.Count(x => x.SubscriptionId == captured.Id);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = captured.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush },
                        new TextBlock { Text = $"{owned} exclusive config(s) · {captured.Url}", FontSize = 10.5, Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                });
                var delBtn = MakeDangerButton(S.Delete, () =>
                {
                    var exclusiveIds = _vault.Data.Profiles.Where(x => x.SubscriptionId == captured.Id).Select(x => x.Id).ToHashSet();
                    var keptCount = _vault.Data.Profiles.Count - exclusiveIds.Count;
                    var confirmBody = new StackPanel
                    {
                        Spacing = 10,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"Delete subscription \"{captured.Name}\"?\n\n• {exclusiveIds.Count} config(s) exclusively owned by this subscription will be removed.\n• {keptCount} independent/other config(s) will be kept.",
                                Foreground = FgBrush, TextWrapping = TextWrapping.Wrap
                            },
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal, Spacing = 8,
                                Children =
                                {
                                    MakeDangerButton("Confirm Cascade Delete", async () =>
                                    {
                                        if (exclusiveIds.Contains(_supervisor.Snapshot.ActiveProfileId ?? ""))
                                            await _supervisor.DisconnectAsync();
                                        _vault.Update(v =>
                                        {
                                            v.Profiles.RemoveAll(x => exclusiveIds.Contains(x.Id));
                                            v.Subscriptions.RemoveAll(x => x.Id == captured.Id);
                                            if (exclusiveIds.Contains(v.Preferences.SelectedProfileId ?? ""))
                                                v.Preferences.SelectedProfileId = v.Profiles.FirstOrDefault()?.Id ?? "";
                                        });
                                        CloseModal();
                                        BuildShell();
                                        ShowToast($"Deleted subscription and {exclusiveIds.Count} exclusive config(s); kept {keptCount}.");
                                    }),
                                    MakeSecondaryButton(S.Cancel, CloseModal)
                                }
                            }
                        }
                    };
                    ShowModal("Confirm Subscription Delete", confirmBody);
                });
                Grid.SetColumn(delBtn, 1);
                row.Children.Add(delBtn);
                sp.Children.Add(MakeCard(row, padding: new Thickness(11, 8)));
            }
        }
        sp.Children.Add(MakeAccentButton(S.ImportSubscription, OpenSubscriptionModal));
        ShowModal("Subscriptions", sp);
    }

    private void StartPingAll(List<VpnProfile>? subset = null)
    {
        _pingAllCts?.Cancel();
        _pingAllCts = new CancellationTokenSource();
        var ct = _pingAllCts.Token;
        var list = subset ?? _vault.Data.Profiles.ToList();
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
                    _pingAllStatus = $"Ping All: {done}/{total}...";
                    if (_pingProgressText != null) { _pingProgressText.Text = _pingAllStatus; _pingProgressText.IsVisible = true; }
                    PopulateConfigsList();
                });
            }, ct);

            Dispatcher.UIThread.Post(() =>
            {
                _pingAllStatus = "";
                if (_pingProgressText != null) _pingProgressText.IsVisible = false;
                _pingAllCts = null;
                ShowToast("Ping All finished.");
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
                Width = 228, Margin = new Thickness(4), Padding = new Thickness(10, 9),
                CornerRadius = new CornerRadius(14),
                Background = SurfaceAltBrush, BorderBrush = BorderGlassBrush, BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 9,
                    Children =
                    {
                        new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = BrushOf(fam.ColorHex), Child = new TextBlock { Text = fam.ShortCode, FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                        new TextBlock { Text = S.IsRtl ? fam.NameFa : fam.NameEn, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center }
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
        var sp = new StackPanel { Spacing = 8 };
        var note = S.IsRtl ? fam.NoteFa : fam.NoteEn;
        if (!string.IsNullOrEmpty(note))
        {
            sp.Children.Add(new Border
            {
                Background = BrushOf(fam.IsLegacyWarning ? (IsDark ? "#3A1C22" : "#FEE2E2") : (IsDark ? "#171D28" : "#E6E9F0")),
                BorderBrush = fam.IsLegacyWarning ? RedBrush : BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8),
                Child = new TextBlock { Text = note, FontSize = 11.5, Foreground = FgBrush, TextWrapping = TextWrapping.Wrap }
            });
        }

        foreach (var method in fam.ImportMethods)
        {
            switch (method)
            {
                case "CLIPBOARD":
                    sp.Children.Add(MakeRowButton($"1. {S.ImportClipboard}", async () =>
                    {
                        var text = await (Clipboard?.GetTextAsync() ?? Task.FromResult<string?>(null));
                        if (string.IsNullOrWhiteSpace(text)) { ShowToast("Clipboard is empty.", true); return; }
                        CloseModal(); // ALWAYS close BEFORE HandleBatchImport so incomplete credential prompt survives!
                        HandleBatchImport(text);
                    }, highlight: true));
                    break;
                case "QR":
                    sp.Children.Add(MakeRowButton($"2. {S.ImportQrImage}", async () =>
                    {
                        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.ImportQrImage, AllowMultiple = false });
                        if (files.Count == 0) return;
                        var decoded = QrCodeCodec.DecodeFromFile(files[0].Path.LocalPath);
                        if (string.IsNullOrWhiteSpace(decoded)) { ShowToast("No readable QR code found in image.", true); return; }
                        CloseModal();
                        HandleBatchImport(decoded);
                    }));
                    sp.Children.Add(MakeRowButton(S.ImportQr, () => OpenPasteImportModal(S.ImportQr)));
                    break;
                case "FILE":
                    sp.Children.Add(MakeRowButton($"3. {S.ImportFile}", async () =>
                    {
                        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S.ImportFile, AllowMultiple = false });
                        if (files.Count == 0) return;
                        try
                        {
                            var localPath = files[0].TryGetLocalPath() ?? files[0].Path.LocalPath;
                            var fileName = Path.GetFileName(localPath);
                            var bytes = await File.ReadAllBytesAsync(localPath);
                            var report = ConfigParser.ParseFileBytes(bytes, fileName, _vault.Data.Profiles);
                            CloseModal(); // ALWAYS close BEFORE HandleBatchImport!
                            ApplyBatchReport(report);
                        }
                        catch (Exception ex)
                        {
                            ShowToast($"Could not read file: {ex.Message}", true);
                        }
                    }));
                    break;
                case "SUBSCRIPTION":
                    sp.Children.Add(MakeRowButton($"4. {S.ImportSubscription}", OpenSubscriptionModal));
                    break;
                case "MANUAL":
                    sp.Children.Add(MakeRowButton($"5. {S.AddManual}", () =>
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
        var box = new TextBox { AcceptsReturn = true, Height = 130, Watermark = "Paste URI, Base64, JSON, .ovpn, or WireGuard .conf...", Background = SurfaceAltBrush };
        ShowModal(title, new StackPanel { Spacing = 10, Children = { box, MakeAccentButton(S.Save, () => { CloseModal(); HandleBatchImport(box.Text ?? ""); }) } });
    }

    private void OpenSubscriptionModal()
    {
        var nameBox = new TextBox { Text = "Subscription", Watermark = "Subscription name" };
        var urlBox = new TextBox { Watermark = "https://..." };
        ShowModal(S.ImportSubscription, new StackPanel
        {
            Spacing = 10,
            Children =
            {
                nameBox, urlBox,
                MakeAccentButton(S.Save, async () =>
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
        return ApplyBatchReport(report, subId, meta);
    }

    private int ApplyBatchReport(BatchImportReport report, string subId = "", SubscriptionMeta? meta = null)
    {
        var added = 0;
        var incomplete = new Queue<ImportItem>();
        var subUrls = new List<string>();

        _vault.Update(v =>
        {
            foreach (var it in report.Items)
            {
                if (it.Status == "SUBSCRIPTION_URL" && !string.IsNullOrWhiteSpace(it.RawSnippet))
                {
                    subUrls.Add(it.RawSnippet.Trim());
                    continue;
                }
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
        if (subUrls.Count > 0 && string.IsNullOrEmpty(subId))
        {
            _ = FetchDetectedSubscriptionsAsync(subUrls);
        }
        if (incomplete.Count > 0)
        {
            PromptNextIncomplete(incomplete, added, report);
            return added;
        }
        if (subUrls.Count > 0 && added == 0 && report.Duplicates == 0)
        {
            ShowToast($"Detected {subUrls.Count} subscription URL(s) — fetching...");
            return added;
        }
        var reasonHint = report.Items.FirstOrDefault(x => x.Status is "INVALID" or "INCOMPATIBLE")?.Reason;
        ShowToast($"Imported: {added} · Dup: {report.Duplicates} · Invalid/Unsupported: {report.Invalid + report.Incompatible}" + (reasonHint != null ? $" ({reasonHint})" : ""), added == 0 && (report.Invalid + report.Incompatible > 0));
        return added;
    }

    private async Task FetchDetectedSubscriptionsAsync(List<string> urls)
    {
        foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var meta = await ConfigParser.FetchSubscriptionAsync(url);
                var existing = _vault.Data.Subscriptions.FirstOrDefault(x => x.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
                var sub = existing ?? new SubscriptionItem
                {
                    Name = string.IsNullOrWhiteSpace(meta.Title) ? "Subscription" : meta.Title,
                    Url = url
                };
                sub.LastUpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var count = HandleBatchImport(meta.Body, sub.Id, meta);
                sub.LastCount = count;
                sub.LastError = "";
                _vault.Update(v =>
                {
                    if (existing == null) v.Subscriptions.Add(sub);
                    else
                    {
                        var cur = v.Subscriptions.FirstOrDefault(x => x.Id == sub.Id);
                        if (cur != null) { cur.LastCount = count; cur.LastUpdatedAt = sub.LastUpdatedAt; cur.LastError = ""; }
                    }
                });
                BuildShell();
            }
            catch (Exception ex)
            {
                ShowToast($"Subscription fetch failed: {ex.Message}", true);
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

    private void OpenProfileActionsModal(VpnProfile p)
    {
        var active = _supervisor.Snapshot.ActiveProfileId == p.Id && _supervisor.Snapshot.Phase == ConnectionPhase.Connected;
        var fam = ProtocolCatalog.ForProtocol(p.Protocol);
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(MakeRowButton(active ? S.Disconnect : S.Connect, async () =>
        {
            CloseModal();
            if (active) await _supervisor.DisconnectAsync();
            else { _vault.Update(v => v.Preferences.SelectedProfileId = p.Id); await _supervisor.ConnectAsync(p.Id); }
        }, highlight: true));
        sp.Children.Add(MakeRowButton(S.EditConfig, () => OpenEditProfileModal(p.Clone(), isNew: false, startAdvanced: false, familyProtocols: fam.Protocols)));
        sp.Children.Add(MakeRowButton(S.Ping, async () =>
        {
            CloseModal();
            var res = await _ping.ProbeTcpAsync(p);
            _vault.Update(v =>
            {
                var t = v.Profiles.FirstOrDefault(x => x.Id == p.Id);
                if (t == null) return;
                t.LastLatencyMs = res.Ok ? res.LatencyMs : null; t.LastTestFailed = !res.Ok; t.LastProbeType = res.ProbeType; t.LastTestDetail = res.Detail; t.LastTestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            });
            PopulateConfigsList();
            ShowToast($"{p.Name}: {res.Detail}", !res.Ok);
        }));
        if (active)
            sp.Children.Add(MakeRowButton(S.TunnelHealth, async () => { CloseModal(); var r = await _ping.ProbeActiveTunnelAsync(_supervisor, p.Id); ShowToast(r.Detail, !r.Ok); }));
        sp.Children.Add(MakeRowButton(S.Favorite, () => { _vault.Update(v => { var t = v.Profiles.FirstOrDefault(x => x.Id == p.Id); if (t != null) t.IsFavorite = !t.IsFavorite; }); PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeRowButton(S.Duplicate, () => { var cp = p.Clone(); cp.Id = Guid.NewGuid().ToString("N")[..16]; cp.Name += " (Copy)"; _vault.Update(v => v.Profiles.Add(cp)); PopulateConfigsList(); CloseModal(); }));
        sp.Children.Add(MakeRowButton(S.ShareLink, async () => { if (Clipboard != null) await Clipboard.SetTextAsync(ConfigParser.ExportShareLink(p)); CloseModal(); ShowToast("Share link copied."); }));
        sp.Children.Add(MakeRowButton(S.ShareQr, () => OpenQrShareModal(p)));
        if (p.Protocol is ProtocolId.L2TP_IPSEC or ProtocolId.IKEV2)
            sp.Children.Add(MakeRowButton(S.ExportMobileConfig, async () => { CloseModal(); await ExportMobileConfigAsync(p); }));
        sp.Children.Add(MakeRowButton(S.Info, () => ShowModal(p.Name, new TextBlock { Text = $"Protocol: {p.Protocol}\nEngine: {ProtocolCatalog.ResolveEffectiveEngine(p)}\nServer: {p.Server}:{p.Port}\nSource: {p.SourceFormat}\nQuota: {Formatters.Bytes(p.Quota.UsedTotalBytes)} / {(p.Quota.Enabled ? p.Quota.LimitValue + " " + p.Quota.Unit : "Unlimited")}\nLast Test: {p.LastTestDetail}", Foreground = FgBrush, TextWrapping = TextWrapping.Wrap })));
        sp.Children.Add(MakeRowButton(S.Delete, async () =>
        {
            if (_supervisor.Snapshot.ActiveProfileId == p.Id) await _supervisor.DisconnectAsync();
            _vault.Update(v => v.Profiles.RemoveAll(x => x.Id == p.Id));
            CloseModal(); BuildShell();
        }, danger: true));
        ShowModal(p.Name, sp);
    }

    private void OpenQrShareModal(VpnProfile p)
    {
        var link = ConfigParser.ExportShareLink(p);
        var png = QrCodeCodec.EncodeToPng(link, 300);
        using var ms = new MemoryStream(png);
        var bmp = new Bitmap(ms);
        ShowModal($"QR · {p.Name}", new StackPanel
        {
            Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Border { Background = Brushes.White, Padding = new Thickness(10), CornerRadius = new CornerRadius(14), Child = new Image { Source = bmp, Width = 260, Height = 260 } },
                new TextBlock { Text = "Scan with Iran VPN mobile or compatible client.", FontSize = 11.5, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center }
            }
        });
    }

    private void OpenEditProfileModal(VpnProfile draft, bool isNew, bool startAdvanced, string[]? familyProtocols = null, string? missingBanner = null, Action? onCompleted = null)
    {
        var original = draft.Clone();
        var advanced = startAdvanced;
        var container = new StackPanel { Spacing = 8 };

        if (!string.IsNullOrWhiteSpace(missingBanner))
        {
            container.Children.Add(new Border
            {
                Background = BrushOf(IsDark ? "#382B0E" : "#FEF3C7"), BorderBrush = AmberBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8),
                Child = new TextBlock { Text = missingBanner, FontSize = 11.5, Foreground = BrushOf(IsDark ? "#FFE29A" : "#78350F"), TextWrapping = TextWrapping.Wrap }
            });
        }

        var variantRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (familyProtocols != null && familyProtocols.Length > 1) container.Children.Add(variantRow);

        var advSwitch = new ToggleSwitch { IsChecked = advanced, OnContent = "ON", OffContent = "OFF" };
        var advRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        advRow.Children.Add(new TextBlock { Text = S.AdvancedMode, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(advSwitch, 1); advRow.Children.Add(advSwitch);
        container.Children.Add(MakeCard(advRow, padding: new Thickness(12, 6)));

        var fields = new StackPanel { Spacing = 7 };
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
            fields.Children.Add(LabeledInput((S.IsRtl ? "آدرس سرور" : "Server Host / IP") + " *", draft.Server, v => draft.Server = v));

            if (ProtocolSpecs.UsesUsernamePassword(pr))
            {
                var req = ProtocolSpecs.RequiresUsernamePassword(pr, draft);
                fields.Children.Add(LabeledInput((S.IsRtl ? "نام کاربری" : "Username") + (req || pr == ProtocolId.SSH ? " *" : " (opt)"), draft.Username, v => draft.Username = v));
                fields.Children.Add(LabeledInput((S.IsRtl ? "رمز عبور" : "Password") + (req ? " *" : " (opt)"), draft.Password, v => draft.Password = v, isPass: true));
            }
            if (pr == ProtocolId.L2TP_IPSEC) fields.Children.Add(LabeledInput("IPsec PSK *", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true));
            if (pr is ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TUIC) fields.Children.Add(LabeledInput("UUID *", draft.Uuid, v => draft.Uuid = v));
            if (pr is ProtocolId.TROJAN or ProtocolId.SHADOWSOCKS or ProtocolId.SSR or ProtocolId.HYSTERIA2 or ProtocolId.TUIC) fields.Children.Add(LabeledInput("Password *", draft.Password, v => draft.Password = v, isPass: true));
            if (pr == ProtocolId.HYSTERIA) fields.Children.Add(LabeledInput("Auth String *", string.IsNullOrEmpty(draft.AuthStr) ? draft.Password : draft.AuthStr, v => { draft.AuthStr = v; draft.Password = v; }, isPass: true));
            if (pr is ProtocolId.SHADOWSOCKS or ProtocolId.SSR) fields.Children.Add(LabeledInput("Cipher / Method *", string.IsNullOrEmpty(draft.Method) ? "aes-256-gcm" : draft.Method, v => draft.Method = v));
            if (pr == ProtocolId.WIREGUARD)
            {
                fields.Children.Add(LabeledInput("Private Key *", draft.PrivateKey, v => draft.PrivateKey = v, isPass: true));
                fields.Children.Add(LabeledInput("Peer Public Key *", draft.PublicKey, v => draft.PublicKey = v));
            }
            if (pr == ProtocolId.MTPROTO) fields.Children.Add(LabeledInput("MTProto Secret *", draft.Secret, v => draft.Secret = v));

            if (!advanced)
            {
                fields.Children.Add(MakeCard(new TextBlock { Text = ProtocolSpecs.DefaultsSummary(draft, S.IsRtl), FontSize = 11, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap }, padding: new Thickness(10, 7)));
                return;
            }

            // Engine selector (Auto / sing-box / Xray / OpenVPN Native / OpenConnect Native)
            var engines = ProtocolCatalog.AvailableEnginesFor(pr);
            if (engines.Length > 1)
            {
                var engRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var ek in engines)
                {
                    var cap = ek;
                    engRow.Children.Add(MakeChip(ek, draft.PreferredEngine == ek, () => { draft.PreferredEngine = cap; RebuildFields(); }));
                }
                fields.Children.Add(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = S.Engine, FontSize = 11, Foreground = MutedBrush }, engRow } });
            }

            fields.Children.Add(LabeledInput("Port", draft.Port.ToString(), v => { if (int.TryParse(v, out var pt)) draft.Port = pt; }));
            if (pr is ProtocolId.OPENVPN or ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN)
                fields.Children.Add(LabeledInput("Transport (tcp/udp/ws/grpc/httpupgrade/xhttp)", draft.Transport, v => draft.Transport = v));
            if (pr == ProtocolId.OPENCONNECT)
            {
                fields.Children.Add(LabeledInput("Flavor (anyconnect/gp/fortinet/f5/pulse/nc)", draft.OpenConnectFlavor, v => draft.OpenConnectFlavor = v));
                fields.Children.Add(LabeledInput("Auth Group (optional)", draft.AuthGroup, v => draft.AuthGroup = v));
                fields.Children.Add(LabeledInput("Session Cookie (optional)", draft.Cookie, v => draft.Cookie = v, isPass: true));
            }
            if (pr == ProtocolId.VLESS)
            {
                fields.Children.Add(LabeledInput("Flow (xtls-rprx-vision)", draft.Flow, v => draft.Flow = v));
                fields.Children.Add(LabeledInput("REALITY Public Key (pbk)", draft.PublicKey, v => draft.PublicKey = v));
                fields.Children.Add(LabeledInput("REALITY Short ID (sid)", draft.ShortId, v => draft.ShortId = v));
            }
            if (pr is ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2 or ProtocolId.TUIC or ProtocolId.HTTP_PROXY)
            {
                fields.Children.Add(MakeToggle("TLS", draft.Tls, v => draft.Tls = v));
                fields.Children.Add(LabeledInput("SNI", draft.Sni, v => draft.Sni = v));
                fields.Children.Add(LabeledInput("Host", draft.Host, v => draft.Host = v));
                fields.Children.Add(LabeledInput("Path / ServiceName", draft.Path, v => draft.Path = v));
                fields.Children.Add(LabeledInput("Fingerprint (chrome/firefox)", draft.Fingerprint, v => draft.Fingerprint = v));
                fields.Children.Add(MakeToggle("Allow Insecure TLS (not recommended)", draft.AllowInsecure, v => draft.AllowInsecure = v));
            }
            if (pr == ProtocolId.WIREGUARD)
            {
                fields.Children.Add(LabeledInput("Preshared Key (optional)", draft.PresharedKey, v => draft.PresharedKey = v, isPass: true));
                fields.Children.Add(LabeledInput("Address CIDR", draft.Address, v => draft.Address = v));
            }
            if (pr == ProtocolId.SSH) fields.Children.Add(LabeledInput("SSH Private Key (PEM optional)", draft.PrivateKey, v => draft.PrivateKey = v, multiline: true));
            if (pr is ProtocolId.OPENVPN or ProtocolId.WIREGUARD or ProtocolId.IKEV2 or ProtocolId.OPENCONNECT)
                fields.Children.Add(LabeledInput("Raw Config / CA PEM", draft.RawConfig, v => draft.RawConfig = v, multiline: true));
            if (pr != ProtocolId.MTPROTO)
            {
                fields.Children.Add(LabeledInput("DNS (optional)", draft.Dns, v => draft.Dns = v));
                fields.Children.Add(LabeledInput("MTU", draft.Mtu.ToString(), v => { if (int.TryParse(v, out var m)) draft.Mtu = m; }));
            }

            // Data Usage Limit card
            var qPanel = new StackPanel { Spacing = 6 };
            qPanel.Children.Add(new TextBlock { Text = S.DataQuotaTitle, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = FgBrush });
            qPanel.Children.Add(MakeToggle(S.QuotaEnabled, draft.Quota.Enabled, v => draft.Quota.Enabled = v));
            qPanel.Children.Add(LabeledInput("Limit (e.g. 50)", draft.Quota.LimitValue.ToString("0.#"), v => { if (double.TryParse(v, out var lv)) draft.Quota.LimitValue = lv; }));
            var units = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            units.Children.Add(MakeChip("GB", draft.Quota.Unit == "GB", () => { draft.Quota.Unit = "GB"; RebuildFields(); }));
            units.Children.Add(MakeChip("GiB", draft.Quota.Unit == "GiB", () => { draft.Quota.Unit = "GiB"; RebuildFields(); }));
            qPanel.Children.Add(units);
            qPanel.Children.Add(new TextBlock { Text = $"Local: ↓ {Formatters.Bytes(draft.Quota.UsedRxBytes)} · ↑ {Formatters.Bytes(draft.Quota.UsedTxBytes)} · Remaining: {Formatters.Bytes(Math.Max(0, draft.Quota.LimitBytes - draft.Quota.UsedTotalBytes))}", FontSize = 11, Foreground = MutedBrush });
            if (draft.Quota.ServerQuotaTotalBytes.HasValue)
                qPanel.Children.Add(new TextBlock { Text = $"Server Quota: {Formatters.Bytes(draft.Quota.ServerQuotaUsedBytes ?? 0)} / {Formatters.Bytes(draft.Quota.ServerQuotaTotalBytes.Value)}", FontSize = 11, Foreground = AccentBrush });
            qPanel.Children.Add(MakeSecondaryButton(S.QuotaReset, () => { draft.Quota.UsedRxBytes = 0; draft.Quota.UsedTxBytes = 0; draft.Quota.LimitReached = false; draft.Quota.WarnedThisCycle = false; RebuildFields(); }));
            fields.Children.Add(MakeCard(qPanel, padding: new Thickness(10, 8)));
        }

        advSwitch.IsCheckedChanged += (_, _) => { advanced = advSwitch.IsChecked == true; RebuildFields(); };
        RebuildVariants(); RebuildFields();

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(MakeAccentButton(S.Save, () =>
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
        btns.Children.Add(MakeSecondaryButton(S.Revert, () => OpenEditProfileModal(original.Clone(), isNew, advanced, familyProtocols, missingBanner, onCompleted)));
        btns.Children.Add(MakeSecondaryButton(S.Cancel, () => { CloseModal(); onCompleted?.Invoke(); }));
        container.Children.Add(btns);

        ShowModal(isNew ? $"Add {draft.Protocol}" : $"{S.EditConfig} · {draft.Protocol}", container);
    }

    // ------------------------------------------------------------------
    // TAB 3: SPEED TEST
    // ------------------------------------------------------------------
    private Control BuildSpeedView()
    {
        var tunnelUp = _supervisor.Snapshot.Phase == ConnectionPhase.Connected;
        var effectiveDirect = _speedForceDirect && tunnelUp && !_supervisor.Snapshot.IsFullTunnelActive;
        var routeSummary = effectiveDirect
            ? "Route: Direct (Real IP Exposed!)"
            : tunnelUp
                ? $"Route: Through VPN ({_supervisor.Snapshot.ActiveProfileName})"
                : "Route: Direct Internet (VPN Off)";

        _speedGauge = new SpeedGaugeControl { Width = 230, Height = 230, HorizontalAlignment = HorizontalAlignment.Center, IsDark = IsDark };
        _speedStageText = new TextBlock { Text = S.SpeedSubtitle, FontSize = 12, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _speedMetricsText = new TextBlock { Text = "DL: — Mbps   ·   UL: — Mbps   ·   Ping: — ms   ·   Jitter: — ms   ·   Loss: —%", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _speedRouteText = new TextBlock { Text = routeSummary, FontSize = 11.5, Foreground = effectiveDirect ? AmberBrush : AccentBrush, HorizontalAlignment = HorizontalAlignment.Center };

        _speedStartBtn = MakeAccentButton(_speed.IsRunning ? S.StopTest : S.StartTest, async () =>
        {
            if (_speed.IsRunning) { _speed.Stop(); return; }
            _speedStartBtn!.Content = S.StopTest;
            await _speed.RunAsync(_supervisor, _vault, _quota, _selectedSpeedServer, forceDirect: _speedForceDirect, customUrl: _customSpeedUrl);
            RenderActiveTab();
        });
        _speedStartBtn.HorizontalAlignment = HorizontalAlignment.Center;
        _speedStartBtn.Padding = new Thickness(32, 11);

        var advSwitch = new ToggleSwitch { IsChecked = _speedAdvancedMode, OnContent = "ON", OffContent = "OFF" };
        advSwitch.IsCheckedChanged += (_, _) => { _speedAdvancedMode = advSwitch.IsChecked == true; RenderActiveTab(); };
        var advHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        advHeader.Children.Add(new TextBlock { Text = S.AdvancedMode, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(advSwitch, 1); advHeader.Children.Add(advSwitch);

        var mainStack = new StackPanel
        {
            Spacing = 12, Margin = new Thickness(20, 16, 20, 16),
            Children =
            {
                new TextBlock { Text = S.TabSpeed, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = FgBrush },
                _speedRouteText, _speedGauge, _speedStageText, _speedMetricsText, _speedStartBtn,
                MakeCard(advHeader, padding: new Thickness(12, 6))
            }
        };

        if (_speedAdvancedMode)
        {
            var routeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            routeRow.Children.Add(MakeChip("VPN Route (Default)", !_speedForceDirect, () => { _speedForceDirect = false; RenderActiveTab(); }));
            routeRow.Children.Add(MakeChip("Direct (Expose Real IP)", _speedForceDirect, () => { _speedForceDirect = true; RenderActiveTab(); }));
            mainStack.Children.Add(MakeCard(new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Test Route", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = FgBrush },
                    routeRow,
                    new TextBlock
                    {
                        Text = _speedForceDirect
                            ? "Warning: Direct mode bypasses proxy-only VPN and exposes your real ISP IP address to the test server. In Full Tunnel mode, disconnect VPN first for a true Direct test."
                            : "Traffic routes through the active VPN tunnel when connected, or your normal connection when disconnected.",
                        FontSize = 11, Foreground = _speedForceDirect ? AmberBrush : MutedBrush, TextWrapping = TextWrapping.Wrap
                    }
                }
            }, padding: new Thickness(12, 8)));

            var serverRow = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var opt in SpeedTestService.Servers)
            {
                var cap = opt.Id;
                var chip = MakeChip(opt.Label, _selectedSpeedServer == opt.Id, () => { _selectedSpeedServer = cap; RenderActiveTab(); });
                chip.Margin = new Thickness(0, 0, 6, 4);
                serverRow.Children.Add(chip);
            }
            var srvPanel = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Test Server (Legal Open CDNs / M-Lab Locate)", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = FgBrush },
                    serverRow
                }
            };
            if (_selectedSpeedServer == "custom")
                srvPanel.Children.Add(LabeledInput("Custom HTTPS Test File URL", _customSpeedUrl, v => _customSpeedUrl = v));
            mainStack.Children.Add(MakeCard(srvPanel, padding: new Thickness(12, 8)));

            var histPanel = new StackPanel { Spacing = 6 };
            histPanel.Children.Add(new TextBlock { Text = S.History, FontSize = 13.5, FontWeight = FontWeight.Bold, Foreground = FgBrush });
            foreach (var h in _vault.Data.Preferences.SpeedTestHistory.Take(8))
            {
                var ts = DateTimeOffset.FromUnixTimeMilliseconds(h.TimestampMs).ToLocalTime().ToString("MM-dd HH:mm");
                histPanel.Children.Add(MakeCard(new TextBlock
                {
                    Text = $"{ts}  ·  ↓ {h.DownloadMbps:0.0} Mbps  ↑ {h.UploadMbps:0.0} Mbps  ·  Ping {h.PingMs?.ToString("0.#") ?? "—"} ms  ·  Jitter {h.JitterMs?.ToString("0.#") ?? "—"} ms  ·  Loss {h.PacketLossPercent?.ToString("0") ?? "—"}%  ·  {h.ServerName}  ({(h.VpnActive ? "VPN" : "Direct")})",
                    FontSize = 11.5, Foreground = FgBrush, TextWrapping = TextWrapping.Wrap
                }, padding: new Thickness(10, 7)));
            }
            if (_vault.Data.Preferences.SpeedTestHistory.Count == 0)
                histPanel.Children.Add(new TextBlock { Text = "No tests recorded yet.", FontSize = 11.5, Foreground = MutedBrush });
            mainStack.Children.Add(histPanel);
        }

        return new ScrollViewer { Content = mainStack };
    }

    private void UpdateSpeedUi(SpeedProgress p)
    {
        if (_speedGauge != null) { _speedGauge.Mbps = p.LiveMbps; _speedGauge.Caption = p.Stage.Contains("Up") ? "Upload Mbps" : "Mbps"; }
        if (_speedStageText != null) _speedStageText.Text = $"{p.Stage} · {p.EngineName}" + (string.IsNullOrEmpty(p.ExitIp) ? "" : $" · IP {p.ExitIp}");
        if (_speedMetricsText != null) _speedMetricsText.Text = $"DL: {p.DownloadMbps:0.0} Mbps   ·   UL: {p.UploadMbps:0.0} Mbps   ·   Ping: {p.PingMs?.ToString("0.#") ?? "—"} ms   ·   Jitter: {p.JitterMs?.ToString("0.#") ?? "—"} ms   ·   Loss: {p.PacketLossPercent?.ToString("0") ?? "—"}%";
        if (_speedRouteText != null) _speedRouteText.Text = $"Route: {p.RouteLabel}";
    }

    // ------------------------------------------------------------------
    // TAB 4: SETTINGS & DIAGNOSTICS
    // ------------------------------------------------------------------
    private Control BuildSettingsView()
    {
        var p = _vault.Data.Preferences;
        var sp = new StackPanel { Spacing = 10, Margin = new Thickness(20, 16, 20, 20) };
        sp.Children.Add(new TextBlock { Text = $"{S.TabSettings} · v{AppMeta.Version}", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = FgBrush });

        sp.Children.Add(BuildUpdaterCard());

        // Language & Theme
        var langRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        langRow.Children.Add(MakeChip("English", p.Language == "en", () => { _vault.Update(v => v.Preferences.Language = "en"); BuildShell(); }));
        langRow.Children.Add(MakeChip("فارسی (RTL)", p.Language == "fa", () => { _vault.Update(v => v.Preferences.Language = "fa"); BuildShell(); }));
        sp.Children.Add(MakeCard(new StackPanel { Spacing = 6, Children = { new TextBlock { Text = S.Language, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush }, langRow } }, padding: new Thickness(12, 9)));

        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        themeRow.Children.Add(MakeChip(S.DarkOled, IsDark, () => { _vault.Update(v => v.Preferences.ThemeMode = "dark"); BuildShell(); }));
        themeRow.Children.Add(MakeChip(S.LightMode, !IsDark, () => { _vault.Update(v => v.Preferences.ThemeMode = "light"); BuildShell(); }));
        sp.Children.Add(MakeCard(new StackPanel { Spacing = 6, Children = { new TextBlock { Text = S.Theme, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = FgBrush }, themeRow } }, padding: new Thickness(12, 9)));

        sp.Children.Add(MakeToggle(S.MatteMode, p.MatteLowPowerMode, v => { _vault.Update(x => x.Preferences.MatteLowPowerMode = v); BuildShell(); }));
        sp.Children.Add(MakeToggle(Tr("Reduce motion", "کاهش حرکت و انیمیشن"), p.ReduceMotion, v => { _vault.Update(x => x.Preferences.ReduceMotion = v); BuildShell(); }));
        sp.Children.Add(MakeToggle(S.KillSwitchSetting, p.KillSwitchHold, v => _vault.Update(x => x.Preferences.KillSwitchHold = v)));
        sp.Children.Add(MakeToggle(S.AutoReconnect, p.AutoReconnect, v => _vault.Update(x => x.Preferences.AutoReconnect = v)));
        sp.Children.Add(MakeToggle(S.BypassLan, p.BypassLan, v => _vault.Update(x => x.Preferences.BypassLan = v)));
        sp.Children.Add(MakeToggle(S.MlabConsent, p.MlabConsentGiven, v => _vault.Update(x => x.Preferences.MlabConsentGiven = v)));

        var dnsBox = new TextBox { Text = p.GlobalDns, Watermark = "1.1.1.1,9.9.9.9", Background = SurfaceAltBrush };
        dnsBox.LostFocus += (_, _) => _vault.Update(v => v.Preferences.GlobalDns = dnsBox.Text?.Trim() ?? "1.1.1.1");
        sp.Children.Add(MakeCard(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = S.GlobalDns, FontSize = 12, Foreground = MutedBrush }, dnsBox } }, padding: new Thickness(12, 8)));

        var mtuBox = new TextBox { Text = p.GlobalMtu.ToString(), Watermark = "1420", Background = SurfaceAltBrush };
        mtuBox.LostFocus += (_, _) => { if (int.TryParse(mtuBox.Text, out var m)) _vault.Update(v => v.Preferences.GlobalMtu = Math.Clamp(m, 1280, 9000)); };
        sp.Children.Add(MakeCard(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = S.GlobalMtu, FontSize = 12, Foreground = MutedBrush }, mtuBox } }, padding: new Thickness(12, 8)));

        // Engines & Drivers Health
        var engPanel = new StackPanel { Spacing = 6 };
        engPanel.Children.Add(new TextBlock { Text = S.EnginesTitle, FontSize = 13.5, FontWeight = FontWeight.Bold, Foreground = FgBrush });
        foreach (var item in DependencyVerifier.InspectAll())
        {
            var col = item.Status == "OK" ? GreenBrush : item.Status == "WARN" ? AmberBrush : RedBrush;
            engPanel.Children.Add(new TextBlock { Text = $"[{item.Status}] {item.Name} — {item.Detail}", FontSize = 11.5, Foreground = col, TextWrapping = TextWrapping.Wrap });
        }
        var engActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        engActions.Children.Add(MakeSecondaryButton(S.RepairDrivers, async () =>
        {
            var (_, msg) = await DependencyVerifier.RepairWindowsDriversAsync();
            ShowToast(msg);
            RenderActiveTab();
        }));
        engActions.Children.Add(MakeAccentButton(S.LeakCheck, async () =>
        {
            var res = await _supervisor.RunLeakCheckAsync();
            ShowModal(S.LeakCheck, new TextBlock { Text = $"Active Tunnel: {(res.VpnActive ? "YES" : "NO (Direct)")}\nIPv4 Observed: {res.DirectOrActiveIpv4}\nIPv6 Observed: {res.Ipv6Observed}\n\n{res.Note}", Foreground = FgBrush, TextWrapping = TextWrapping.Wrap });
        }));
        engPanel.Children.Add(engActions);
        sp.Children.Add(MakeCard(engPanel, padding: new Thickness(12, 10)));

        sp.Children.Add(MakeCard(new StackPanel { Spacing = 3, Children = { new TextBlock { Text = S.StorageLocation, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = FgBrush }, new TextBlock { Text = $"{_vault.DataDir} ({_vault.LastLoadStatus} · {AppPaths.StorageNote})", FontSize = 11, Foreground = AccentBrush, TextWrapping = TextWrapping.Wrap } } }, padding: new Thickness(12, 8)));

        // Redacted logs
        var logText = string.Join("\n", _supervisor.GetLogs().TakeLast(40).Select(l => l.ToString()));
        sp.Children.Add(MakeCard(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = S.Diagnostics, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center },
                        SetCol(MakeSecondaryButton(S.ClearLogs, () => { _supervisor.ClearLogs(); RenderActiveTab(); }), 1)
                    }
                },
                new TextBox { Text = string.IsNullOrEmpty(logText) ? "No logs yet." : logText, IsReadOnly = true, AcceptsReturn = true, Height = 120, FontSize = 10.5, Background = SurfaceAltBrush }
            }
        }, padding: new Thickness(12, 9)));

        sp.Children.Add(MakeCard(new TextBlock { Text = $"{S.PrivacyNote}\n\n{KillSwitchGuard.PlatformNote()}", FontSize = 11, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap }, padding: new Thickness(12, 9)));
        sp.Children.Add(MakeDangerButton(S.WipeVault, async () => { await _supervisor.DisconnectAsync(); _vault.WipeAll(); ShowToast("Local vault wiped."); BuildShell(); }));

        return new ScrollViewer { Content = sp };
    }

    // ------------------------------------------------------------------
    // HELPERS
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
        _ = FadeOnceAsync(body);
    }

    private void CloseModal() => _modalOverlay.IsVisible = false;

    private void ShowToast(string msg, bool error = false)
    {
        _toastText.Text = msg;
        _toastBanner.BorderBrush = error ? RedBrush : AccentBrush;
        _toastBanner.Background = error ? BrushOf("#7F1D1D") : BrushOf("#11211D");
        _toastBanner.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBanner.IsVisible = false; };
        _toastTimer.Start();
    }

    private Border MakeCard(Control child, Thickness padding) => new()
    {
        Padding = padding, CornerRadius = new CornerRadius(14),
        Background = SurfaceBrush, BorderBrush = BorderGlassBrush, BorderThickness = new Thickness(1),
        Child = child
    };

    private Control LabeledInput(string label, string value, Action<string> onChanged, bool isPass = false, bool multiline = false)
    {
        var tb = new TextBox
        {
            Text = value ?? "", AcceptsReturn = multiline, Height = multiline ? 90 : double.NaN,
            PasswordChar = isPass ? '•' : '\0', Background = SurfaceAltBrush, Foreground = FgBrush,
            CornerRadius = new CornerRadius(10)
        };
        tb.TextChanged += (_, _) => onChanged(tb.Text ?? "");
        Control inputRow = tb;
        if (isPass)
        {
            var eye = new Button { Content = "👁", Width = 34, Margin = new Thickness(4, 0, 0, 0), Background = SurfaceAltBrush, Foreground = FgBrush, CornerRadius = new CornerRadius(10) };
            eye.Click += (_, _) => tb.PasswordChar = tb.PasswordChar == '•' ? '\0' : '•';
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(tb); Grid.SetColumn(eye, 1); g.Children.Add(eye);
            inputRow = g;
        }
        return new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label, FontSize = 11, Foreground = MutedBrush }, inputRow } };
    }

    private Control MakeToggle(string label, bool initial, Action<bool> onChanged)
    {
        var sw = new ToggleSwitch { IsChecked = initial, OnContent = "ON", OffContent = "OFF" };
        sw.IsCheckedChanged += (_, _) => onChanged(sw.IsChecked == true);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = FgBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(sw, 1); g.Children.Add(sw);
        return MakeCard(g, padding: new Thickness(12, 6));
    }

    private Button MakeChip(string text, bool active, Action onClick)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10), FontSize = 11.5,
            Background = active ? AccentSoftBrush : SurfaceAltBrush,
            BorderBrush = active ? AccentBrush : BorderGlassBrush, BorderThickness = new Thickness(1),
            Foreground = FgBrush
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeRowButton(string text, Action onClick, bool highlight = false, bool danger = false)
    {
        var b = new Button
        {
            Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(11), FontSize = 12.5,
            Background = danger ? BrushOf(IsDark ? "#3B1520" : "#9F1239") : highlight ? BrushOf(IsDark ? "#133B2E" : "#087F53") : SurfaceAltBrush,
            BorderBrush = danger ? RedBrush : highlight ? AccentBrush : BorderGlassBrush, BorderThickness = new Thickness(1),
            Foreground = (danger || highlight) ? Brushes.White : FgBrush
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeAccentButton(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(16, 8), CornerRadius = new CornerRadius(11), Background = AccentBrush, Foreground = AccentTextBrush, FontWeight = FontWeight.SemiBold };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeSecondaryButton(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(11), Background = SurfaceAltBrush, BorderBrush = BorderGlassBrush, BorderThickness = new Thickness(1), Foreground = FgBrush, FontSize = 12 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button MakeDangerButton(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(11), Background = BrushOf("#9F1239"), BorderBrush = RedBrush, BorderThickness = new Thickness(1), Foreground = Brushes.White, FontSize = 12 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Control SetDock(Control c, Dock d) { DockPanel.SetDock(c, d); return c; }
    private static Control SetCol(Control c, int col) { Grid.SetColumn(c, col); return c; }
    private static SolidColorBrush BrushOf(string hex) => new(Color.Parse(hex));
}
