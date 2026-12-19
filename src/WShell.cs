using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;
using Path = System.Windows.Shapes.Path;

namespace UwfTeacher
{
    /// <summary>
    /// WPF 主窗口壳（纯代码，无 XAML）：侧栏导航 + 顶栏 + 8 页切换。
    /// 业务状态与旧 MainForm 完全同源（Uwf / SettingsStore / FleetStore / Log）。
    /// </summary>
    public partial class WShell : Window
    {
        // ------------------------------------------------------------------ 业务状态
        private UwfState _state = new UwfState();
        private AppSettings _settings = new AppSettings();
        private List<Machine> _fleet = new List<Machine>();
        private Dictionary<string, Machine> _byName = new Dictionary<string, Machine>(StringComparer.OrdinalIgnoreCase);
        private FleetRunner _runner;
        private bool _localLoaded;
        private bool _closed;
        public bool SuppressStartupRefresh;
        public int PageCount { get { return 18; } }

        private static readonly string[] _pageNames =
        {
            "机房总览", "机器清单", "母盘放行检查", "本机状态", "本机安装", "排除管理", "磁盘与缓存", "操作日志", "安装软件", "卸载软件", "换壁纸", "创建快捷图标", "改静态IP", "打驱动", "执行命令", "删除文件", "关于", "设置"
        };
        private static readonly string[] _pageIcons =
        {
            "monitor", "fleet", "shield", "home", "wrench", "gear", "database", "log", "package", "trash", "image", "link", "ip", "chip", "terminal", "filex", "info", "gear"
        };

        // ------------------------------------------------------------------ UI 引用
        private Grid _toastHost;
        private Image _bgImg;          // 自定义背景图（内容区后面）
        private Border _shellCard;     // 外壳卡片（设背景图时其底色要透出图片）
        private Grid[] _pages;
        private WinButton[] _nav;
        private Path[] _navIcons;
        private TextBlock[] _navTexts;
        private TextBlock _pageTitle;
        private TextBlock _machineLabel;
        private Ellipse _onlineDot;
        private Ellipse _verDot;
        private WinButton _btnVer;
        private WinButton _btnTheme;
        private Grid _topBar;

        // 本机状态页
        private StatCard _scProtect;
        private StatCard _scNext;
        private StatCard _scMode;
        private StatCard _scOverlay;
        private TextBox _raw;
        private Border _cardMissing;
        private TextBlock _missingTitle;
        private TextBlock _missingDesc;
        private TextBlock _missingText;
        private Border _cardNoVolume;

        // 日志页
        private ListBox _logList;
        private readonly List<string[]> _logRows = new List<string[]>();
        private Wui.Dropdown _keepCombo;
        private TextBlock _logPathLabel;
        private static readonly int[] LogKeepDays = { 7, 30, 90, 180, 0 };

        private readonly Queue<string> _pendingLog = new Queue<string>();
        private bool _logFlushQueued;

        public static string ShortVersion
        {
            get
            {
                Version v = typeof(WShell).Assembly.GetName().Version;
                return v.Build > 0 ? (v.Major + "." + v.Minor + "." + v.Build) : (v.Major + "." + v.Minor);
            }
        }

        /// <summary>给 Updater 用：跳过的更新版本要写回设置。</summary>
        public AppSettings Settings { get { return _settings; } }

        /// <summary>版本号按钮上的更新红点。</summary>
        public void ShowUpdateDot(bool show)
        {
            if (_verDot != null) _verDot.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        public WShell()
        {
            _settings = SettingsStore.Load();
            Wui.SetTheme(_settings.ThemeDark);
            // 用户自定义颜色（强调色/侧栏/底色/文字）在主题之上重放
            Wui.Customize(_settings.AccentHex, _settings.SidebarHex, _settings.BgHex, _settings.TextHex, _settings.TopBarHex, _settings.SideTextHex);

            Title = "UWFtool · UWF 远程管理";
            Width = 1280;
            Height = 820;
            MinWidth = 1120;
            MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            // 小屏 / 高缩放：窗口比工作区还大时 CenterScreen 会算出负坐标，被系统甩到左上角。
            // SourceInitialized（显示前）按工作区收紧尺寸并手动居中。
            SourceInitialized += delegate
            {
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                if (MinWidth > waW) MinWidth = waW;
                if (MinHeight > waH) MinHeight = waH;
                if (Width > waW) Width = waW;
                if (Height > waH) Height = waH;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = SystemParameters.WorkArea.Left + Math.Max(0, (waW - Width) / 2);
                Top = SystemParameters.WorkArea.Top + Math.Max(0, (waH - Height) / 2);
            };
            // 非透明无边框：分层窗口 + 软件阴影会让整窗每帧 CPU 合成，主窗尺寸大非常卡；
            // 阴影交给系统（Win10/11 边框），窗口内容走 GPU 合成
            AllowsTransparency = false;
            ResizeMode = ResizeMode.CanResize;

            BuildShell();
            Wui.ApplyChrome(this, 0);
            Wui.ThemeChanged += OnThemeChanged;
            LoadFleet();

            Log.Added += OnLogAdded;
            Log.RetentionDays = _settings.LogDays;
            Log.Cleanup();
            Log.Info("程序启动  v" + ShortVersion + "  ·  " + Environment.MachineName + "  ·  " + Environment.UserName +
                     "  ·  管理员=" + Uwf.IsAdmin() + "  ·  开发者 小可");
            Log.Info("日志目录：" + Log.Dir);
            if (_settings.PasswordLost)
            {
                Log.Warn("连接账号密码无法解密（可能换了 Windows 账号或计算机），请到「机器清单 → 连接账号」重新输入密码并保存。");
            }

            Loaded += delegate
            {
                // 建总览表格行：旧版在初始化时调用，迁移时漏了会导致列表永远空白
                RebuildGrid();
                if (_settings.PasswordLost && !SuppressStartupRefresh)
                {
                    Wui.Message(this, "连接账号",
                        "保存的连接账号密码无法解密（通常是因为换了 Windows 账号或计算机）。\r\n请到「机器清单 → 连接账号」重新输入密码并点“保存账号设置”。");
                }
                if (SuppressStartupRefresh) return;
                if (_fleet.Count > 0) RefreshFleet(false);
                else ReloadState(false);
                // 启动后台检查新版本（设置里可关）：有更新 → 版本号红点 + 提醒（现在更新 / 稍后更新）
                if (!_settings.NoUpdateCheck) Updater.StartupCheck(this);
            };
            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.F5) return;
                e.Handled = true;
                if (_pages[2].Visibility == Visibility.Visible) { RunMasterCheck(); return; }
                if (_pages[0].Visibility == Visibility.Visible || _pages[1].Visibility == Visibility.Visible) RefreshFleet(false);
                else ReloadState(true);
            };
            StateChanged += delegate { SyncWindowChrome(); };
            HookSessionEnding();
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // 批量任务进行中点 X：确认后立刻退出，后台收尾自己继续（托盘常驻也看不到进度）
                bool flowRunning = FlowRunningOnPage(8) || FlowRunningOnPage(9) || FlowRunningOnPage(10) || FlowRunningOnPage(11) || FlowRunningOnPage(12) || FlowRunningOnPage(13) || FlowRunningOnPage(14) || FlowRunningOnPage(15);
                if ((_runner != null && _runner.Running) || flowRunning)
                {
                    if (!_realExit && !Wui.ConfirmDanger(this, "退出",
                        "还有批量任务在执行，确定退出吗？\r\n已经发到学生机的操作会在后台继续，不会因此中断。", "退出"))
                    {
                        e.Cancel = true;
                        return;
                    }
                    if (_runner != null) _runner.Cancel();
                    _realExit = true;
                }
                else if (!_realExit && _settings.CloseAction == 1)
                {
                    // 设置里选了「直接最小化到托盘」：不询问
                    HideToTray();
                    e.Cancel = true;
                    return;
                }
                else if (!_realExit && _settings.CloseAction == 0)
                {
                    // 默认：每次询问去托盘常驻还是真退出（退出键在右侧、托盘键在左侧）
                    bool exit = Wui.ConfirmChoice(this, "关闭 UWFtool",
                        "要最小化到系统托盘常驻，还是直接退出？",
                        "直接退出", "最小化到托盘");
                    if (!exit)
                    {
                        HideToTray();
                        e.Cancel = true;
                        return;
                    }
                    _realExit = true;
                }
                else
                {
                    _realExit = true;
                }
                DisposeTray();
                Log.Added -= OnLogAdded;
            };
            Closed += delegate
            {
                _closed = true;
                if (_runner != null) _runner.Cancel();
                Log.Info("程序退出  v" + ShortVersion);
                Log.Added -= OnLogAdded;
            };
        }

        private void OnThemeChanged()
        {
            if (_btnTheme != null) _btnTheme.Content = Wui.Icon(Wui.Dark ? "sun" : "moon", Wui.KText, 18);
        }

        private void SyncWindowChrome()
        {
            // 非透明窗口：无投影边距，最大化时 WindowChrome 自动贴边
        }

        // ------------------------------------------------------------------ shell 布局

        private void BuildShell()
        {
            Grid root = new Grid();
            _toastHost = root;

            // 背景图（设置里可选）：铺在内容区后面，侧栏和卡片仍是实底保证可读
            _bgImg = new Image();
            _bgImg.Stretch = Stretch.UniformToFill;
            _bgImg.HorizontalAlignment = HorizontalAlignment.Center;
            _bgImg.VerticalAlignment = VerticalAlignment.Center;
            _bgImg.Visibility = Visibility.Collapsed;
            root.Children.Add(_bgImg);

            // 圆角卡片（非透明窗口：直接铺满，系统提供窗口边框/阴影）
            Border card = new Border();
            _shellCard = card;
            card.CornerRadius = new CornerRadius(Wui.Radius.Card + 2);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, Wui.KBg);
            card.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            card.ClipToBounds = true;
            root.Children.Add(card);

            Grid shell = new Grid();
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });   // 侧栏固定宽
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            card.Child = shell;

            Grid sidebar = BuildSidebar();
            Grid content = BuildContent();
            // 亮色主题下侧栏与内容同色系：侧栏外包 1px 右分隔线的 Border 保持区界（暗色下线也自然）
            Border sideWrap = new Border();
            sideWrap.Child = sidebar;
            sideWrap.SetResourceReference(Border.BackgroundProperty, Wui.KSidebar);
            sideWrap.SetResourceReference(Border.BorderBrushProperty, Wui.KDivider);
            sideWrap.BorderThickness = new Thickness(0, 0, 1, 0);
            shell.Children.Add(sideWrap);
            shell.Children.Add(content);
            Grid.SetColumn(content, 1);

            Content = root;
            ApplyBgImage();   // 恢复上次设置的背景图
        }

        private Grid BuildSidebar()
        {
            Grid side = new Grid();
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });  // 品牌区：固定不滚
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.SetResourceReference(Panel.BackgroundProperty, Wui.KSidebar);
            side.MouseLeftButtonDown += DragWindowHandler;

            // 品牌区（固定在第 0 行，不随导航滚动）
            StackPanel brand = Wui.HStack();
            brand.Margin = new Thickness(18, 18, 0, 0);
            brand.Children.Add(Wui.AppLogo(26));
            TextBlock brandName = Wui.Text("UWFtool", Wui.SizeH2, true, Wui.KSidebarText);
            brandName.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            brand.Children.Add(brandName);
            side.Children.Add(brand);

            // 导航区：第 1 行，可滚动
            StackPanel top = new StackPanel();

            top.Children.Add(SideDivider(Wui.Space.Lg));

            // 导航：机房[总览/清单] 母盘[放行检查] 本机[状态/安装/排除/磁盘/日志]
            _nav = new WinButton[_pageNames.Length];
            _navIcons = new Path[_pageNames.Length];
            _navTexts = new TextBlock[_pageNames.Length];

            top.Children.Add(GroupLabel("机房"));
            top.Children.Add(MakeNav(0));
            top.Children.Add(MakeNav(1));
            top.Children.Add(GroupLabel("母盘"));
            top.Children.Add(MakeNav(2));
            top.Children.Add(GroupLabel("本机"));
            top.Children.Add(MakeNav(3));
            top.Children.Add(MakeNav(4));
            top.Children.Add(MakeNav(5));
            top.Children.Add(MakeNav(6));
            top.Children.Add(MakeNav(7));
            top.Children.Add(GroupLabel("更多功能"));
            top.Children.Add(MakeNav(8));
            top.Children.Add(MakeNav(9));
            top.Children.Add(MakeNav(10));
            top.Children.Add(MakeNav(11));
            top.Children.Add(MakeNav(12));
            top.Children.Add(MakeNav(13));
            top.Children.Add(MakeNav(14));
            top.Children.Add(MakeNav(15));
            top.Children.Add(GroupLabel("其他"));
            top.Children.Add(MakeActionNav("设置", "gear", delegate { SelectPage(17); }));
            top.Children.Add(MakeNav(16));

            // 侧栏项多（17 页）：矮窗口下放不下要能上下滚动，否则「关于」等项被截掉够不着。
            // 注意 top 只能挂进 ScrollViewer 一个父级（重复挂会抛“必须断开与当前父 Visual 的连接”）
            ScrollViewer sideSv = new ScrollViewer();
            sideSv.SetValue(Grid.RowProperty, 1);
            sideSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sideSv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sideSv.Content = top;
            side.Children.Add(sideSv);

            // 底部版本（固定在第 2 行）
            StackPanel foot = new StackPanel();
            foot.SetValue(Grid.RowProperty, 2);
            foot.Children.Add(SideDivider(Wui.Space.Sm));
            TextBlock footer = Wui.Text("v" + ShortVersion + " · F5 刷新", Wui.SizeTiny, false, Wui.KSidebarMut);
            footer.Margin = new Thickness(18, 8, 0, 14);
            foot.Children.Add(footer);
            side.Children.Add(foot);
            return side;
        }

        private static Border SideDivider(double topMargin)
        {
            Border b = new Border();
            b.Height = 1;
            b.Margin = new Thickness(16, topMargin, 16, 4);
            b.Opacity = 0.6;
            b.SetResourceReference(Border.BackgroundProperty, Wui.KSidebarSel);
            return b;
        }

        private static TextBlock GroupLabel(string text)
        {
            TextBlock t = Wui.Text(text, Wui.SizeTiny, false, Wui.KSidebarMut);
            t.Margin = new Thickness(18, 14, 0, 6);
            return t;
        }

        private WinButton MakeNav(int index)
        {
            WinButton b = MakeActionNav(_pageNames[index], _pageIcons[index], delegate { SelectPage(index); });
            _nav[index] = b;
            _navIcons[index] = (Path)((StackPanel)b.Content).Children[0];
            _navTexts[index] = (TextBlock)((StackPanel)b.Content).Children[1];
            return b;
        }

        /// <summary>侧栏导航按钮（无页面绑定的动作项也用它，如「设置」）：hover 高亮 + 图标 + 文字。</summary>
        private WinButton MakeActionNav(string text, string iconKey, Action onClick)
        {
            WinButton b = new WinButton();
            b.Cursor = Cursors.Hand;
            b.Margin = new Thickness(10, 1, 10, 1);
            b.Padding = new Thickness(10, 8, 10, 8);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Background = Brushes.Transparent;

            ControlTemplate tpl = new ControlTemplate(typeof(WinButton));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bg";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.PaddingProperty, new Thickness(14, 8, 10, 8));
            // 内层：左缘主色选中条（Tag=="sel" 时显示）+ 内容
            FrameworkElementFactory inner = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory bar = new FrameworkElementFactory(typeof(Border));
            bar.Name = "bar";
            bar.SetValue(Border.WidthProperty, 3.0);
            bar.SetValue(Border.HeightProperty, 14.0);
            bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            bar.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(Wui.KAccent));
            bar.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bar.SetValue(FrameworkElement.MarginProperty, new Thickness(-12, 0, 0, 0));
            bar.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
            inner.AppendChild(bar);
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 0, 0));
            inner.AppendChild(cp);
            bd.AppendChild(inner);
            // 触发器 TargetName 只能在根的“子级”里找：根再加一层 Grid 包住 bg
            FrameworkElementFactory wrap = new FrameworkElementFactory(typeof(Grid));
            wrap.AppendChild(bd);
            tpl.VisualTree = wrap;
            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(NamedSet("bg", Border.BackgroundProperty, new DynamicResourceExtension(Wui.KSidebarSel)));
            tpl.Triggers.Add(hover);
            Trigger sel = new Trigger();
            sel.Property = Control.TagProperty;
            sel.Value = "sel";
            sel.Setters.Add(NamedSet("bg", Border.BackgroundProperty, new DynamicResourceExtension(Wui.KSidebarSel)));
            sel.Setters.Add(NamedSet("bar", FrameworkElement.VisibilityProperty, Visibility.Visible));
            tpl.Triggers.Add(sel);
            b.Template = tpl;

            StackPanel p = Wui.HStack();
            Path ic = Wui.Icon(iconKey, Wui.KSidebarMut, 15);
            p.Children.Add(ic);
            TextBlock tx = Wui.Text(text, Wui.SizeBody, false, Wui.KSidebarMut);
            tx.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            p.Children.Add(tx);
            b.Content = p;
            b.Click += delegate { onClick(); };
            return b;
        }

        private void SetNavSelected(int index, bool sel)
        {
            if (_nav[index] == null) return;
            _nav[index].Tag = sel ? "sel" : null;
            _navTexts[index].SetResourceReference(TextBlock.ForegroundProperty, sel ? Wui.KSidebarText : Wui.KSidebarMut);
            _navTexts[index].FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal;
            _navIcons[index].SetResourceReference(Shape.StrokeProperty, sel ? Wui.KSidebarText : Wui.KSidebarMut);
        }

        private void DragWindowHandler(object s, MouseButtonEventArgs e)
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private Grid BuildContent()
        {
            Grid content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ---- 顶栏
            Grid top = new Grid();
            top.Height = 62;   // 顶栏固定高
            top.SetValue(Grid.RowProperty, 0);
            _topBar = top;
            top.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2)
                {
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    return;
                }
                DragWindowHandler(s, e);
            };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.SetResourceReference(Panel.BackgroundProperty, Wui.KTopBar);
            content.Children.Add(top);

            // 顶栏底部分隔线
            Border topLine = new Border();
            topLine.Height = 1;
            topLine.VerticalAlignment = VerticalAlignment.Bottom;
            topLine.SetValue(Grid.RowProperty, 0);
            topLine.SetResourceReference(Border.BackgroundProperty, Wui.KDivider);
            content.Children.Add(topLine);

            StackPanel titles = new StackPanel();
            titles.SetValue(Grid.ColumnProperty, 0);
            titles.VerticalAlignment = VerticalAlignment.Center;
            titles.Margin = new Thickness(Wui.Space.Xxl, 0, 0, 0);
            _pageTitle = Wui.Text(_pageNames[0], Wui.SizeTitle - 2, true, Wui.KText);
            titles.Children.Add(_pageTitle);
            top.Children.Add(titles);

            // 在线标签（教师机名 + 在线台数 + 状态点）
            StackPanel machine = Wui.HStack();
            machine.SetValue(Grid.ColumnProperty, 2);
            machine.VerticalAlignment = VerticalAlignment.Center;
            machine.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            _onlineDot = new Ellipse();
            _onlineDot.Width = 7;
            _onlineDot.Height = 7;
            _onlineDot.VerticalAlignment = VerticalAlignment.Center;
            _onlineDot.SetResourceReference(Shape.FillProperty, Wui.KSidebarMut);
            machine.Children.Add(_onlineDot);
            _machineLabel = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _machineLabel.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            machine.Children.Add(_machineLabel);
            top.Children.Add(machine);

            // 主题切换
            _btnTheme = Wui.GhostButton("");
            _btnTheme.Padding = new Thickness(0);   // 基础样式默认 Padding(14,7) 会把 36px 按钮里的图标挤裁
            _btnTheme.SetValue(Grid.ColumnProperty, 3);
            _btnTheme.Width = 36;
            _btnTheme.Height = 32;
            _btnTheme.VerticalAlignment = VerticalAlignment.Center;
            _btnTheme.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            _btnTheme.Content = Wui.Icon(Wui.Dark ? "sun" : "moon", Wui.KText, 18);
            _btnTheme.Click += delegate
            {
                bool toDark = !Wui.Dark;
                Wui.SetTheme(toDark);
                _settings.ThemeDark = toDark;
                SettingsStore.Save(_settings);
            };
            top.Children.Add(_btnTheme);

            // 版本号按钮：点击检查更新；有新版本时右上角显示红点
            // （页内刷新由各页自己的“刷新状态”按钮和 F5 负责，右上不再放第二个刷新入口）
            _btnVer = Wui.GhostButton("");
            _btnVer.SetValue(Grid.ColumnProperty, 4);
            _btnVer.Padding = new Thickness(10, 5, 12, 6);
            _btnVer.VerticalAlignment = VerticalAlignment.Center;
            _btnVer.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid verHost = new Grid();
            TextBlock verText = Wui.Text("v" + ShortVersion, Wui.SizeCap, false, Wui.KText);
            verText.VerticalAlignment = VerticalAlignment.Center;
            verHost.Children.Add(verText);
            _verDot = new Ellipse();
            _verDot.Width = 7;
            _verDot.Height = 7;
            _verDot.HorizontalAlignment = HorizontalAlignment.Right;
            _verDot.VerticalAlignment = VerticalAlignment.Top;
            _verDot.Margin = new Thickness(0, -2, -6, 0);
            _verDot.SetResourceReference(Shape.FillProperty, Wui.KRed);
            _verDot.Visibility = Visibility.Collapsed;
            verHost.Children.Add(_verDot);
            _btnVer.Content = verHost;
            _btnVer.Click += delegate { Updater.CheckAndPrompt(this, false); };
            top.Children.Add(_btnVer);

            // 最小化（无文字图形：一条横线）
            WinButton minBtn = Wui.GhostButton("");
            minBtn.Padding = new Thickness(0);
            minBtn.SetValue(Grid.ColumnProperty, 5);
            minBtn.Width = 36;
            minBtn.Height = 32;
            minBtn.VerticalAlignment = VerticalAlignment.Center;
            minBtn.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            System.Windows.Shapes.Rectangle minGlyph = new System.Windows.Shapes.Rectangle();
            minGlyph.Width = 11;
            minGlyph.Height = 1.5;
            minGlyph.RadiusX = 1;
            minGlyph.RadiusY = 1;
            minGlyph.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, Wui.KText);
            minBtn.Content = minGlyph;
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };
            top.Children.Add(minBtn);

            // 最大化 / 还原（空心方框）
            WinButton maxBtn = Wui.GhostButton("");
            maxBtn.Padding = new Thickness(0);
            maxBtn.SetValue(Grid.ColumnProperty, 6);
            maxBtn.Width = 36;
            maxBtn.Height = 32;
            maxBtn.VerticalAlignment = VerticalAlignment.Center;
            maxBtn.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            System.Windows.Shapes.Rectangle maxGlyph = new System.Windows.Shapes.Rectangle();
            maxGlyph.Width = 10;
            maxGlyph.Height = 10;
            maxGlyph.RadiusX = 1.5;
            maxGlyph.RadiusY = 1.5;
            maxGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Wui.KText);
            maxGlyph.StrokeThickness = 1.4;
            maxBtn.Content = maxGlyph;
            maxBtn.Click += delegate
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            top.Children.Add(maxBtn);

            // 关闭
            WinButton close = Wui.GhostButton("");
            close.Padding = new Thickness(0);
            close.SetValue(Grid.ColumnProperty, 7);
            close.Width = 36;
            close.Height = 32;
            close.VerticalAlignment = VerticalAlignment.Center;
            close.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            TextBlock closeGlyph = Wui.Text("×", 18, true, Wui.KText);
            closeGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            closeGlyph.VerticalAlignment = VerticalAlignment.Center;
            closeGlyph.Margin = new Thickness(0, 0, 0, 3);
            close.Content = closeGlyph;
            close.Click += delegate { Close(); };
            top.Children.Add(close);

            // ---- 页面宿主
            _pageHost = new Grid();
            _pageHost.SetValue(Grid.RowProperty, 1);
            content.Children.Add(_pageHost);

            _pages = new Grid[18];
            _pages[0] = BuildFleetPage();
            _pages[1] = BuildInventoryPage();
            _pages[2] = BuildMasterCheckPage();
            _pages[3] = BuildStatusPage();
            _pages[4] = BuildInstallPage();
            _pages[5] = BuildExclusionPage();
            _pages[6] = BuildVolumePage();
            _pages[7] = BuildLogPage();
            _pages[8] = BuildInstallFleetPage();
            _pages[9] = BuildUninstallFleetPage();
            _pages[10] = BuildWallpaperPage();
            _pages[11] = BuildShortcutPage();
            _pages[12] = BuildIpPage();
            _pages[13] = BuildDriverPage();
            _pages[14] = BuildCmdPage();
            _pages[15] = BuildCleanPage();
            _pages[16] = BuildAboutPage();
            _pages[17] = BuildSettingsPage();
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                _pageHost.Children.Add(_pages[i]);
            }
            SetNavSelected(0, true);
            return content;
        }

        private Grid _pageHost;
        private int _currentPage;

        /// <summary>批量功能页（安装 / 卸载 / 壁纸 / 快捷 / 改IP / 打驱动 / 执行命令 / 删除文件）是否正在执行自动流程。</summary>
        private bool FlowRunningOnPage(int page)
        {
            switch (page)
            {
                case 8: return _installFlow != null && _installFlow.IsRunning;
                case 9: return _uninstallFlow != null && _uninstallFlow.IsRunning;
                case 10: return _wpFlow != null && _wpFlow.IsRunning;
                case 11: return _scFlow != null && _scFlow.IsRunning;
                case 12: return _ipFlow != null && _ipFlow.IsRunning;
                case 13: return _drvFlow != null && _drvFlow.IsRunning;
                case 14: return _cmdPage != null && _cmdPage.IsRunning;
                case 15: return _cleanFlow != null && _cleanFlow.IsRunning;
                default: return false;
            }
        }

        public void SelectPage(int index)
        {
            if (index < 0 || index >= _pages.Length) return;
            if (index != _currentPage && FlowRunningOnPage(_currentPage))
            {
                // 批量功能执行中点其他页：提醒但不禁——任务在后台不会中断，老师确认后可以离开
                bool leave = Wui.ConfirmChoice(this, "批量任务正在执行",
                    "「" + _pageNames[_currentPage] + "」页有批量任务正在执行。\r\n\r\n" +
                    "离开页面不会中断任务，它会继续在后台执行并自动恢复还原；但离开后看不到实时进度和日志，" +
                    "回到该页可以继续查看。\r\n\r\n要离开吗？",
                    "离开", "留在本页");
                if (!leave) return;
            }
            _currentPage = index;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                SetNavSelected(i, i == index);
            }
            _pageTitle.Text = _pageNames[index];

            if (index >= 3 && index <= 6 && !_localLoaded && !SuppressStartupRefresh)
            {
                _localLoaded = true;
                ReloadState(false);
            }
            if (index == 1) RefreshInventory();
            if (index >= 8 && index <= 15) RefreshFlowPages();
            if (index == 2)
            {
                if (MasterAudit.HasFresh) ShowCachedMasterCheck();
                else RunMasterCheck();
            }
            if (index == 7) RebuildLogView();
        }

        public void UpdateHeader()
        {
            FleetSummary s = FleetSummary.Of(_fleet);
            _machineLabel.Text = "教师机 " + Environment.MachineName + "  ·  在线 " + s.Online + " / " + s.Total + " 台";
            _onlineDot.SetResourceReference(Shape.FillProperty, s.Online > 0 ? Wui.KGreen : Wui.KTextMut2);
        }

        // ------------------------------------------------------------------ 本机状态页

        private static TextBlock CardTitle(Border card)
        {
            StackPanel root = card.Child as StackPanel;
            if (root == null || root.Children.Count < 1) return null;
            StackPanel head = root.Children[0] as StackPanel;
            if (head == null) return null;
            for (int i = head.Children.Count - 1; i >= 0; i--)
                if (head.Children[i] is TextBlock) return (TextBlock)head.Children[i];
            return null;
        }

        private Grid BuildStatusPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // 未安装 / 无权限提示卡
            StackPanel mBody;
            Border missing = Wui.Card("尚未安装 UWF 组件", out mBody, Wui.KRed);
            _missingTitle = CardTitle(missing);
            TextBlock desc = Wui.Wrap(Wui.Text(
                "本机找不到 uwfmgr.exe，也没有 UWF 的 WMI 接口（教育版 / 企业版 / IoT 版才自带）。", Wui.SizeBody, false, Wui.KText));
            desc.LineHeight = 20;
            mBody.Children.Add(desc);
            _missingDesc = desc;
            StackPanel mRow = Wui.HStack();
            mRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton bEnable = Wui.Button("尝试启用组件（DISM）");
            bEnable.Padding = new Thickness(14, 6, 14, 7);
            bEnable.Click += delegate
            {
                if (!Confirm("启用 UWF 组件",
                    "将通过 DISM 尝试启用系统自带的统一写入筛选器组件，完成后需要重启。\r\n\r\n" +
                    "如果系统版本是专业版 / 家庭版，可能找不到该组件。")) return;
                RunAction(delegate { return Uwf.EnableFeature(); }, "组件启用命令已执行，请重启后重新打开本工具。");
            };
            mRow.Children.Add(bEnable);
            TextBlock mErr = Wui.Wrap(Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut));
            mErr.VerticalAlignment = VerticalAlignment.Center;
            mErr.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            mRow.Children.Add(mErr);
            _missingText = mErr;
            mBody.Children.Add(mRow);
            missing.Visibility = Visibility.Collapsed;
            _cardMissing = missing;
            AddCard(stack, missing);

            // 磁盘未加入保护卡
            StackPanel nBody;
            Border noVol = Wui.Card("磁盘未加入保护列表", out nBody, Wui.KRed);
            TextBlock nvText = Wui.Wrap(Wui.Text(
                "过滤器已开启，但没有磁盘在保护列表：改动不会被还原。点下面按钮保护 C 盘并重启一次。", Wui.SizeBody, false, Wui.KText));
            nBody.Children.Add(nvText);
            StackPanel nRow = Wui.HStack();
            nRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton fixVol = Wui.DangerButton("保护 C 盘（重启后生效）");
            fixVol.Padding = new Thickness(14, 6, 14, 7);
            fixVol.Click += delegate { ProtectSystemVolume(); };
            nRow.Children.Add(fixVol);
            WinButton openVol = Wui.Button("打开磁盘与缓存");
            openVol.Padding = new Thickness(14, 6, 14, 7);
            openVol.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            openVol.Click += delegate { SelectPage(6); };
            nRow.Children.Add(openVol);
            nBody.Children.Add(nRow);
            noVol.Visibility = Visibility.Collapsed;
            _cardNoVolume = noVol;
            AddCard(stack, noVol);

            // 四张状态卡
            Grid statRow = new Grid();
            statRow.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            for (int i = 0; i < 4; i++) statRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _scProtect = new StatCard("当前保护状态");
            _scNext = new StatCard("重启后的保护状态");
            _scMode = new StatCard("运行模式");
            _scOverlay = new StatCard("缓存占用");
            StatCard[] scs = { _scProtect, _scNext, _scMode, _scOverlay };
            for (int i = 0; i < 4; i++)
            {
                scs[i].Margin = new Thickness(0, 0, i == 3 ? 0 : Wui.Space.Md, 0);
                statRow.Children.Add(scs[i]);
                Grid.SetColumn(scs[i], i);
            }
            stack.Children.Add(statRow);

            // 常用操作
            StackPanel aBody;
            Border actions = Wui.Card("常用操作", out aBody, Wui.KAccent);
            UniformGrid tiles = new UniformGrid();
            tiles.Columns = 3;
            tiles.Children.Add(Tile("启用保护", "还原开启，同时设置缓存大小", delegate { DoEnableProtection(); }, false));
            tiles.Children.Add(Tile("关闭保护", "装软件 / 改设置时用，重启生效", delegate
            {
                if (!Confirm("关闭保护（暂停还原）", "关闭后重启，系统暂时不再还原，改动会直接写入硬盘——装软件、改设置就用这个。\r\n\r\n" +
                             "装完请立刻点「启用保护」并重启，否则这台机器会一直不还原。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.DisableProtection(); }, "关闭保护已排队，重启后生效。");
            }, true));
            tiles.Children.Add(Tile("进入维修模式", "仅 Windows 更新用，一般不要用", delegate { DoEnterServicingMode(); }, true));
            tiles.Children.Add(Tile("退出维修模式", "先确认更新全部装完再退出", delegate { DoLeaveServicingMode(); }, false));
            tiles.Children.Add(Tile("立即重启", "使配置生效", delegate
            {
                if (!ConfirmDanger("立即重启", "计算机将立即重启，请先保存正在编辑的文件。")) return;
                RunAction(delegate { return Uwf.RestartNow(); }, "已发送重启命令。");
            }, true));
            tiles.Children.Add(Tile("立即关机", "关闭这台机器", delegate
            {
                if (!ConfirmDanger("立即关机", "计算机将立即关机，请先保存正在编辑的文件。")) return;
                RunAction(delegate { return Uwf.ShutdownNow(); }, "已发送关机命令。");
            }, true));
            aBody.Children.Add(tiles);
            AddCard(stack, actions);

            // 配置详情
            StackPanel rBody;
            Border rawCard = Wui.Card("配置详情", out rBody, null);
            _raw = Wui.MonoInput(true);
            _raw.IsReadOnly = true;
            _raw.AcceptsReturn = true;
            _raw.Height = 210;
            _raw.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _raw.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            rBody.Children.Add(_raw);
            StackPanel rawBtns = Wui.HStack();
            rawBtns.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton copy = Wui.Button("复制");
            copy.Padding = new Thickness(14, 6, 14, 7);
            copy.Click += delegate
            {
                try { Clipboard.SetText(_raw.Text); Log.Info("已复制配置文本到剪贴板。"); }
                catch (Exception ex) { Wui.Message(this, "复制失败", ex.Message); }
            };
            WinButton save = Wui.Button("保存为文件");
            save.Padding = new Thickness(14, 6, 14, 7);
            save.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            save.Click += delegate
            {
                Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
                dlg.FileName = "uwf-config-" + Environment.MachineName + ".txt";
                dlg.Filter = "文本文件|*.txt";
                if (dlg.ShowDialog(this) == true)
                {
                    File.WriteAllText(dlg.FileName, _raw.Text, Encoding.UTF8);
                    Log.Info("配置输出已保存：" + dlg.FileName);
                }
            };
            WinButton dump = Wui.Button("导出诊断信息");
            dump.Padding = new Thickness(14, 6, 14, 7);
            dump.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            dump.Click += delegate { ExportDiagnostics(); };
            rawBtns.Children.Add(copy);
            rawBtns.Children.Add(save);
            rawBtns.Children.Add(dump);
            rBody.Children.Add(rawBtns);
            AddCard(stack, rawCard);

            return page;
        }

        /// <summary>动作磁贴：整块可点，悬停高亮；danger=true 时标题用警示色。</summary>
        private WinButton Tile(string title, string desc, Action onClick, bool danger)
        {
            WinButton b = new WinButton();
            b.Cursor = Cursors.Hand;
            b.Margin = new Thickness(0, 0, Wui.Space.Md, Wui.Space.Md);
            b.Padding = new Thickness(Wui.Space.Md, Wui.Space.Sm + 2, Wui.Space.Md, Wui.Space.Sm + 2);
            b.Background = Brushes.Transparent;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;

            StackPanel p = Wui.VStack();
            TextBlock t = Wui.Text(title, Wui.SizeBody, true, danger ? Wui.KRed : Wui.KText);
            p.Children.Add(t);
            TextBlock d = Wui.Text(desc, Wui.SizeTiny, false, Wui.KTextMut);
            d.TextWrapping = TextWrapping.Wrap;
            d.Margin = new Thickness(0, 3, 0, 0);
            p.Children.Add(d);
            b.Content = p;

            ControlTemplate tpl = new ControlTemplate(typeof(WinButton));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bg";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(Wui.Radius.Control));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            bd.AppendChild(cp);
            // 触发器 TargetName 只能在根的“子级”里找：根再加一层 Grid 包住 bg
            FrameworkElementFactory wrap = new FrameworkElementFactory(typeof(Grid));
            wrap.AppendChild(bd);
            tpl.VisualTree = wrap;
            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(NamedSet("bg", Border.BorderBrushProperty, new DynamicResourceExtension(danger ? Wui.KRed : Wui.KAccent)));
            hover.Setters.Add(NamedSet("bg", Border.BackgroundProperty, new DynamicResourceExtension(Wui.KCardSub)));
            tpl.Triggers.Add(hover);
            b.Template = tpl;
            b.Click += delegate { onClick(); };
            return b;
        }

        private void UpdateStatusPage()
        {
            if (_scProtect == null) return;
            bool installed = _state.Installed;
            _cardMissing.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
            if (!installed)
            {
                _cardNoVolume.Visibility = Visibility.Collapsed;   // 组件都没了，别再挂着“磁盘未加入保护”的红卡
                bool denied = IsAccessDenied(_state.Error);
                _missingTitle.Text = denied ? "无法读取 UWF 状态（请以管理员身份运行）" : "尚未安装 UWF 组件";
                _missingDesc.Text = denied
                    ? "可以连接到 UWF 的接口，但读取被拒绝。请关闭本窗口，右键『以管理员身份运行』重试。"
                    : "本机找不到 uwfmgr.exe，也查不到 UWF_Filter。教育版 / 企业版 / IoT 版才自带该组件，专业版与家庭版没有。";
            }
            _missingText.Text = installed ? "" : Wui.Short(_state.Error, 140);

            if (!installed)
            {
                _scProtect.Set("未安装", Wui.KRed, "未检测到 UWF 组件");
                _scNext.Set("--", Wui.KTextMut2, "");
                _scMode.Set("--", Wui.KTextMut2, "");
                _scOverlay.Set("--", Wui.KTextMut2, "");
                _scOverlay.SetProgress(-1, Wui.KAccent);
                _raw.Text = "uwfmgr.exe 路径：" + Uwf.ExePath + "\r\n存在：" + File.Exists(Uwf.ExePath) + "\r\n错误：" + _state.Error;
                return;
            }

            bool curProt = _state.HasProtectedVolume;
            bool nextProt = _state.HasProtectedVolumeNext;
            bool noVolume = _state.FilterCurrent && !curProt && !nextProt;
            _cardNoVolume.Visibility = noVolume ? Visibility.Visible : Visibility.Collapsed;

            if (noVolume)
            {
                _scProtect.Set("未保护磁盘", Wui.KRed, "过滤器开着，但没有磁盘在保护列表");
            }
            else if (_state.FilterCurrent && !curProt && nextProt)
            {
                // 过滤器已开、卷保护已排队：必须重启一次才真正生效，文案把卷名写出来
                _scProtect.Set("已排队", Wui.KAmber, "重启后开始保护 " + _state.PendingVolumeText + "（需重启一次）");
            }
            else if (!_state.FilterCurrent && _state.FilterNext)
            {
                _scProtect.Set("已排队开启", Wui.KAmber, "重启后开始保护" + (nextProt ? " " + _state.PendingVolumeText : "") + "（需重启一次）");
            }
            else if (!_state.FilterCurrent)
            {
                _scProtect.Set("已暂停", Wui.KAmber, "保护已关闭（暂停还原）：改动会永久保存");
            }
            else if (_state.ProtectedNow)
            {
                _scProtect.Set("已开启", Wui.KGreen, "保护卷 " + _state.ProtectedVolumeText);
            }
            else
            {
                _scProtect.Set("已关闭", Wui.KRed, "改动会写入硬盘");
            }

            _scNext.Set(_state.FilterNext ? "开启" : "关闭", _state.FilterNext ? Wui.KGreen : Wui.KRed,
                        _state.PendingReboot ? "待重启后切换" : "与当前一致");

            _scMode.Set(_state.ServicingCurrent ? "维修模式" : (_state.FilterCurrent ? "正常" : "已关闭保护"),
                        _state.ProtectedNow ? Wui.KText : Wui.KAmber,
                        _state.ServicingCurrent ? "Windows 更新中，更新装完再退出"
                        : (_state.FilterCurrent ? "受保护运行中" : "装完请及时启用保护"));

            if (_state.OverlayUsedMb >= 0)
            {
                _scOverlay.Set(_state.OverlayUsedMb + " MB", Wui.KText,
                               "上限 " + (_state.OverlayMaxMb > 0 ? _state.OverlayMaxMb + " MB" : "未知") +
                               " · 剩 " + (_state.OverlayFreeMb >= 0 ? _state.OverlayFreeMb + " MB" : "未知"));
                if (_state.OverlayMaxMb > 0)
                {
                    int pct = (int)(_state.OverlayUsedMb * 100.0 / _state.OverlayMaxMb);
                    _scOverlay.SetProgress(pct, pct >= 90 ? Wui.KRed : (pct >= 70 ? Wui.KAmber : Wui.KAccent));
                }
                else
                {
                    _scOverlay.SetProgress(-1, Wui.KAccent);
                }
            }
            else
            {
                _scOverlay.Set("--", Wui.KTextMut2, "无法读取缓存信息");
                _scOverlay.SetProgress(-1, Wui.KAccent);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("计算机：" + Environment.MachineName + "    用户：" + Environment.UserName);
            sb.AppendLine("UWF 组件：" + (installed ? "已安装" : "未安装") + "    WMI：" + (_state.WmiPresent ? "可用" : "不可用"));
            sb.AppendLine("保护（当前 / 下次重启）：" + (_state.FilterCurrent ? "开启" : "关闭") + " / " + (_state.FilterNext ? "开启" : "关闭"));
            sb.AppendLine("维修模式 Servicing（仅 Windows 更新用，当前 / 下次重启）：" + (_state.ServicingCurrent ? "开启" : "关闭") + " / " + (_state.ServicingNext ? "开启" : "关闭"));
            sb.AppendLine("缓存类型：" + (_state.OverlayType == 0 ? "内存 RAM" : (_state.OverlayType == 1 ? "磁盘 DISK" : "未知")) +
                          "    上限：" + _state.OverlayMaxMb + " MB    已用：" + _state.OverlayUsedMb + " MB");
            sb.AppendLine();
            sb.AppendLine(_state.RawConfig);
            sb.AppendLine();
            sb.AppendLine("---------- overlay get-config ----------");
            sb.AppendLine(_state.RawOverlay);
            _raw.Text = sb.ToString();
        }

        private class StatCard : Border
        {
            private readonly TextBlock _val;
            private readonly TextBlock _sub;
            private readonly ProgressBar _bar;

            public StatCard(string caption)
            {
                CornerRadius = new CornerRadius(Wui.Radius.Card);
                BorderThickness = new Thickness(1);
                Padding = new Thickness(Wui.Space.Lg, Wui.Space.Md, Wui.Space.Lg, Wui.Space.Md);
                SetResourceReference(Border.BackgroundProperty, Wui.KCard);
                SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);

                StackPanel p = Wui.VStack();
                TextBlock cap = Wui.Text(caption, Wui.SizeCap, false, Wui.KTextMut);
                p.Children.Add(cap);
                _val = Wui.Text("--", Wui.SizeTitle + 2, true, Wui.KText);
                _val.Margin = new Thickness(0, 3, 0, 3);
                p.Children.Add(_val);
                _sub = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
                _sub.TextWrapping = TextWrapping.Wrap;
                _sub.MinHeight = 15;
                p.Children.Add(_sub);
                _bar = new ProgressBar();
                _bar.Style = (Style)Application.Current.Resources["Progress"];
                _bar.Height = 4;
                _bar.Minimum = 0;
                _bar.Maximum = 100;
                _bar.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
                _bar.Visibility = Visibility.Collapsed;
                p.Children.Add(_bar);
                Child = p;
            }

            public void Set(string value, string valueKey, string sub)
            {
                _val.Text = value;
                _val.SetResourceReference(TextBlock.ForegroundProperty, valueKey);
                _sub.Text = sub;
            }

            public void SetProgress(int pct, string colorKey)
            {
                if (pct < 0)
                {
                    _bar.Visibility = Visibility.Collapsed;
                    return;
                }
                _bar.Visibility = Visibility.Visible;
                _bar.IsIndeterminate = false;
                _bar.Value = Math.Max(0, Math.Min(100, pct));
                _bar.SetResourceReference(ProgressBar.ForegroundProperty, colorKey);
            }
        }

        // ------------------------------------------------------------------ 日志页

        private Grid BuildLogPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            StackPanel body;
            Border card = Wui.Card("操作日志", out body, Wui.KAccent);
            _logList = new ListBox();
            _logList.Style = (Style)Application.Current.Resources["LogBox"];
            _logList.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
            _logList.Height = 330;
            _logList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _logList.SetResourceReference(Panel.BackgroundProperty, Wui.KCardSub);
            body.Children.Add(_logList);

            StackPanel btns = Wui.HStack();
            btns.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton open = Wui.Button("打开日志文件夹");
            open.Padding = new Thickness(14, 6, 14, 7);
            open.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + Log.Dir + "\""); }
                catch (Exception ex) { Wui.Message(this, "打开失败", ex.Message); }
            };
            WinButton saveLog = Wui.Button("导出日志");
            saveLog.Padding = new Thickness(14, 6, 14, 7);
            saveLog.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            saveLog.Click += delegate
            {
                Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
                dlg.FileName = "uwf-log-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt";
                dlg.Filter = "文本文件|*.txt";
                if (dlg.ShowDialog(this) == true)
                {
                    List<string> lines = new List<string>();
                    foreach (string[] r in _logRows) lines.Add(r[0] + "  [" + r[1] + "]  " + r[2]);
                    File.WriteAllLines(dlg.FileName, lines.ToArray(), Encoding.UTF8);
                    Log.Info("日志已导出：" + dlg.FileName);
                }
            };
            WinButton clear = Wui.Button("清空显示");
            clear.Padding = new Thickness(14, 6, 14, 7);
            clear.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            clear.Click += delegate { _logList.Items.Clear(); _logRows.Clear(); };
            btns.Children.Add(open);
            btns.Children.Add(saveLog);
            btns.Children.Add(clear);
            body.Children.Add(btns);
            AddCard(stack, card);

            StackPanel cBody;
            Border logCfg = Wui.Card("日志文件", out cBody, null);
            _logPathLabel = Wui.Text("目录：" + Log.Dir + (Log.IsPortable ? "（程序目录）" : "（ProgramData）"), Wui.SizeTiny, false, Wui.KTextMut);
            cBody.Children.Add(_logPathLabel);

            StackPanel keepRow = Wui.HStack();
            keepRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock keepLabel = Wui.Text("保留天数", Wui.SizeBody, false, Wui.KText);
            keepLabel.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            keepRow.Children.Add(keepLabel);
            _keepCombo = new Wui.Dropdown();
            _keepCombo.Width = 120;
            _keepCombo.Items = new string[] { "7 天", "30 天", "90 天", "180 天", "永久保留" };
            _keepCombo.SetIndex(1);
            keepRow.Children.Add(_keepCombo);
            WinButton saveKeep = Wui.Button("保存设置");
            saveKeep.Padding = new Thickness(14, 6, 14, 7);
            saveKeep.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            saveKeep.Click += delegate
            {
                _settings.LogDays = LogKeepDays[Math.Max(0, Math.Min(LogKeepDays.Length - 1, _keepCombo.SelectedIndex))];
                if (!SettingsStore.Save(_settings))
                {
                    Wui.Message(this, "保存失败", "设置没能保存到磁盘，详见操作日志。");
                    return;
                }
                Log.RetentionDays = _settings.LogDays;
                int removed = Log.Cleanup();
                Wui.Message(this, "日志设置", "已保存。" + (removed > 0 ? "\r\n清理了 " + removed + " 个旧日志。" : ""));
            };
            keepRow.Children.Add(saveKeep);
            WinButton cleanNow = Wui.Button("立即清理");
            cleanNow.Padding = new Thickness(14, 6, 14, 7);
            cleanNow.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            cleanNow.Click += delegate
            {
                int removed = Log.Cleanup();
                Wui.Message(this, "日志清理", removed == 0 ? "没有需要清理的旧日志。" : "已清理 " + removed + " 个旧日志。");
            };
            keepRow.Children.Add(cleanNow);
            cBody.Children.Add(keepRow);

            TextBlock allLogs = Wui.Wrap(Wui.Text("所有启动、读取与操作都记入 uwf-日期.log，到期自动删除。", Wui.SizeTiny, false, Wui.KTextMut));
            allLogs.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            cBody.Children.Add(allLogs);
            AddCard(stack, logCfg);

            StackPanel abBody;
            Border about = Wui.Card("关于", out abBody, null);
            StackPanel aboutRow = Wui.HStack();
            aboutRow.Children.Add(Wui.AppLogo(46));
            StackPanel aboutText = Wui.VStack();
            aboutText.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            aboutText.VerticalAlignment = VerticalAlignment.Center;
            aboutText.Children.Add(Wui.Text("UWFtool", Wui.SizeH2, true, Wui.KText));
            TextBlock av = Wui.Text("版本 " + ShortVersion + "   ·   开发者：小可", Wui.SizeCap, false, Wui.KTextMut);
            av.Margin = new Thickness(0, 2, 0, 0);
            aboutText.Children.Add(av);
            TextBlock site = Wui.Text("www.ikee002.top", Wui.SizeCap, false, Wui.KAccent);
            site.Margin = new Thickness(0, 2, 0, 0);
            site.Cursor = Cursors.Hand;
            site.MouseLeftButtonDown += delegate
            {
                try { Process.Start("http://www.ikee002.top"); }
                catch (Exception ex) { Wui.Message(this, "提示", "无法打开浏览器：" + ex.Message); }
            };
            aboutText.Children.Add(site);
            aboutRow.Children.Add(aboutText);
            abBody.Children.Add(aboutRow);
            TextBlock ad = Wui.Wrap(Wui.Text("只调用 Windows 自带的 UWF 接口，不收集、不上传任何数据。", Wui.SizeTiny, false, Wui.KTextMut2));
            ad.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            abBody.Children.Add(ad);
            AddCard(stack, about);

            RebuildLogView();
            return page;
        }

        private void RebuildLogView()
        {
            if (_logList == null) return;
            _logList.Items.Clear();
            _logRows.Clear();
            List<string> all = Log.All;
            for (int i = 0; i < all.Count; i++) AppendLog(all[i]);
        }

        // 日志批量刷：批量操作时几十行日志会瞬间涌进来，逐行派发会把 UI 消息队列冲爆。
        // 攒一批、一次刷完。
        private void OnLogAdded(string line)
        {
            if (_logList == null) return;
            lock (_pendingLog)
            {
                _pendingLog.Enqueue(line);
                if (_logFlushQueued) return;
                _logFlushQueued = true;
            }
            try
            {
                Dispatcher.BeginInvoke(new Action(FlushPendingLog));
            }
            catch
            {
                lock (_pendingLog) { _logFlushQueued = false; }
            }
        }

        private void FlushPendingLog()
        {
            List<string> batch = new List<string>();
            lock (_pendingLog)
            {
                _logFlushQueued = false;
                while (_pendingLog.Count > 0 && batch.Count < 400) batch.Add(_pendingLog.Dequeue());
            }
            for (int i = 0; i < batch.Count; i++) AppendLog(batch[i]);
            // 写盘失败不能只吞掉：日志页直接标红，否则出问题后拿到的日志是缺行的
            if (_logPathLabel != null && Log.FileWriteFailed)
            {
                _logPathLabel.Text = "目录：" + Log.Dir + "  —— 写入失败（磁盘只读或文件被占用），当前只有内存里的日志";
                _logPathLabel.SetResourceReference(TextBlock.ForegroundProperty, Wui.KRed);
            }
        }

        private void AppendLog(string line)
        {
            if (_logList == null) return;
            string time = "";
            string level = "";
            string text = line;
            int p1 = line.IndexOf("  [", StringComparison.Ordinal);
            if (p1 > 0)
            {
                time = line.Substring(0, p1);
                int p2 = line.IndexOf("]  ", p1, StringComparison.Ordinal);
                if (p2 > p1)
                {
                    level = line.Substring(p1 + 3, p2 - p1 - 3);
                    text = line.Substring(p2 + 3);
                }
            }
            _logRows.Add(new string[] { time, level, text });

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string strongKey = level == "警告" ? Wui.KAmber : (level == "错误" ? Wui.KRed : Wui.KText);
            string metaKey = level == "警告" ? Wui.KAmber : (level == "错误" ? Wui.KRed : Wui.KTextMut2);
            TextBlock c0 = Wui.Text(time, Wui.SizeTiny, false, metaKey);
            TextBlock c1 = Wui.Text(level, Wui.SizeTiny, level.Length > 0, metaKey);
            TextBlock c2 = Wui.Text(text, Wui.SizeTiny, false, strongKey);
            Grid.SetColumn(c0, 0);
            Grid.SetColumn(c1, 1);
            Grid.SetColumn(c2, 2);
            row.Children.Add(c0);
            row.Children.Add(c1);
            row.Children.Add(c2);
            _logList.Items.Add(row);
            if (_logList.Items.Count > 2000)
            {
                _logList.Items.RemoveAt(0);
                if (_logRows.Count > 2000) _logRows.RemoveAt(0);
            }
            _logList.ScrollIntoView(_logList.Items[_logList.Items.Count - 1]);
        }

        // ------------------------------------------------------------------ 状态读取 / 动作

        public void ReloadState(bool verbose)
        {
            ReloadState(verbose, true);
        }

        /// <summary>
        /// 重读本机 UWF 状态（uwfmgr get-config ×2 + 多条 WMI，1–3 秒）。
        /// showBusy=true 时给遮罩；false 用在已经在遮罩下的场景。
        /// </summary>
        public void ReloadState(bool verbose, bool showBusy)
        {
            UwfState[] slot = new UwfState[1];
            if (showBusy)
            {
                WaitWindow busy = ShowWait("正在读取状态", "正在读取本机 UWF 状态（uwfmgr / WMI）…");
                System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
                System.Threading.Tasks.Task.Factory.StartNew(delegate
                {
                    try { slot[0] = Uwf.Read(); }
                    catch (Exception ex) { Log.Error("读取状态异常：" + ex.Message); }
                }).ContinueWith(delegate
                {
                    Action done = delegate { busy.CloseFromOwner(); };
                    if (ui != null) ui.Post(delegate { try { done(); } catch { } }, null);
                    else try { done(); } catch { }
                });
                busy.ShowDialog();
            }
            else
            {
                try { slot[0] = Uwf.Read(); }
                catch (Exception ex) { Log.Error("读取状态异常：" + ex.Message); }
            }
            if (_closed) return;
            _state = slot[0] ?? new UwfState();

            UpdateStatusPage();
            UpdateInstallPage();
            UpdateExclusionPage();
            UpdateVolumePage();

            if (!_state.Installed)
            {
                Log.Warn("未检测到 UWF 组件（uwfmgr.exe 不存在，或 WMI 里查不到 UWF_Filter）。");
            }
            else
            {
                StringBuilder volText = new StringBuilder();
                foreach (VolumeState vv in _state.Volumes)
                {
                    volText.Append(" " + (vv.Letter.Length > 0 ? vv.Letter : "(无盘符)") +
                                   "[当前=" + vv.ProtectedCurrent + ",下次=" + vv.ProtectedNext + "]");
                }
                Log.Info("读取本机状态：保护=" + (_state.ProtectedNow ? "开" : "关") +
                         "，卷明细=" + (volText.Length == 0 ? " 无" : volText.ToString()) +
                         "，受保护卷=" + _state.ProtectedVolumeText +
                         "，维修模式=" + (_state.InServicing ? "是" : "否") +
                         "，待重启=" + (_state.PendingReboot ? "是" : "否") +
                         "，排除=" + _state.FileExclusions.Count + " 目录 / " + _state.RegExclusions.Count + " 注册表项。");
            }
        }

        private void RunAction(Func<UwfResult> action, string successText)
        {
            if (action == null) return;
            // uwfmgr / DISM 命令要跑几秒到几十秒：放后台线程，UI 上给遮罩，跑完再弹结果。
            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            UwfResult[] slot = new UwfResult[1];
            WaitWindow busy = ShowWait("正在执行", "正在提交命令到系统，请等待…");
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                UwfResult r;
                try { r = action(); }
                catch (Exception ex)
                {
                    r = new UwfResult();
                    r.ExitCode = -1;
                    r.StdErr = ex.Message;
                    r.Command = "(异常)";
                }
                slot[0] = r;
            }).ContinueWith(delegate
            {
                Action finish = delegate
                {
                    // 先刷状态再关遮罩：Uwf.Read() 也要 1–3 秒，藏在遮罩下比放出来再冻一次体验好
                    try { ReloadState(false, false); }
                    catch { }
                    busy.CloseFromOwner();
                    if (_closed) return;
                    UwfResult r = slot[0];
                    if (r != null && r.Ok)
                    {
                        Log.Info("成功：" + r.Command + (string.IsNullOrEmpty(r.All) ? "" : " → " + Wui.Short(r.All, 180)));
                        if (!string.IsNullOrEmpty(successText))
                            Wui.Message(this, "操作已提交", successText);
                    }
                    else
                    {
                        string all = r == null ? "" : r.All;
                        string cmd = r == null ? "(未知)" : r.Command;
                        Log.Error("失败：" + cmd + " → " + Wui.Short(all, 300));
                        Wui.Message(this, "操作失败",
                            "操作没有成功：\r\n\r\n" + cmd + "\r\n\r\n" + (string.IsNullOrEmpty(all) ? "（没有任何输出）" : all));
                    }
                };
                if (ui != null) ui.Post(delegate { try { finish(); } catch { } }, null);
                else try { finish(); } catch { }
            });
            busy.ShowDialog();
        }

        private void ProtectSystemVolume()
        {
            if (!_state.Installed) return;
            if (!Confirm("保护 C 盘",
                "将把 C 盘加入 UWF 保护列表，重启后生效。\r\n\r\n重启后，对 C 盘的改动（桌面、文档、安装的软件）都会被还原。\r\n\r\n确定继续？")) return;

            RunAction(delegate { return Uwf.ProtectVolume("C:"); }, "");
            ReloadState(false);
            if (Wui.Confirm(this, "保护 C 盘", "已提交。需要重启一次才会真正开始保护。\r\n\r\n现在重启吗？"))
            {
                UwfResult r = Uwf.RestartNow();
                if (!r.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + r.All);
            }
        }

        private void CheckResult(UwfResult r, StringBuilder fails)
        {
            if (r.Ok) return;
            fails.AppendLine("• " + r.Command + " → " + (string.IsNullOrEmpty(r.All) ? "失败" : r.All) +
                             "（退出码 " + r.ExitCode + " / 0x" + r.ExitCode.ToString("X8") + "）");
        }

        private void ExportDiagnostics()
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.FileName = "uwf-diagnose-" + Environment.MachineName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt";
            dlg.Filter = "文本文件|*.txt";
            if (dlg.ShowDialog(this) != true) return;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("UWFtool 诊断信息");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("计算机：" + Environment.MachineName);
            sb.AppendLine("用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            sb.AppendLine("系统：" + Environment.OSVersion.VersionString + " build " + Environment.OSVersion.Version.Build);
            sb.AppendLine("管理员：" + Uwf.IsAdmin());
            sb.AppendLine("uwfmgr：" + Uwf.ExePath + " 存在=" + File.Exists(Uwf.ExePath));
            sb.AppendLine();
            sb.AppendLine("== 状态 ==");
            sb.AppendLine("已安装：" + _state.Installed + "  WMI：" + _state.WmiPresent);
            sb.AppendLine("保护：" + _state.FilterCurrent + "/" + _state.FilterNext + "  维护：" + _state.ServicingCurrent + "/" + _state.ServicingNext);
            sb.AppendLine("待重启：" + _state.PendingReboot);
            if (_state.StateFix != null && _state.StateFix.Length > 0) sb.AppendLine("状态修正：" + _state.StateFix);
            sb.AppendLine("缓存：已用 " + _state.OverlayUsedMb + " MB / 上限 " + _state.OverlayMaxMb + " MB / 剩余 " + _state.OverlayFreeMb + " MB / 类型 " + _state.OverlayType);
            sb.AppendLine("错误：" + _state.Error);
            foreach (VolumeState v in _state.Volumes)
                sb.AppendLine("卷 " + v.Letter + "  标签=" + v.Label + "  当前=" + v.ProtectedCurrent + "  下次=" + v.ProtectedNext);
            sb.AppendLine();
            sb.AppendLine("== 文件排除 ==");
            foreach (string s in _state.FileExclusions) sb.AppendLine(s);
            sb.AppendLine();
            sb.AppendLine("== 注册表排除 ==");
            foreach (string s in _state.RegExclusions) sb.AppendLine(s);
            sb.AppendLine();
            sb.AppendLine("== get-config ==");
            sb.AppendLine(_state.RawConfig);
            sb.AppendLine();
            sb.AppendLine("== overlay ==");
            sb.AppendLine(_state.RawOverlay);
            sb.AppendLine();
            sb.AppendLine("== 日志 ==");
            foreach (string s in Log.All) sb.AppendLine(s);

            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
            Log.Info("诊断信息已导出：" + dlg.FileName);
            Wui.Message(this, "导出完成", "已导出到：\r\n" + dlg.FileName);
        }

        // ------------------------------------------------------------------ 小工具

        private static StackPanel PageStack()
        {
            StackPanel p = Wui.VStack();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Lg, Wui.Space.Xxl, Wui.Space.Xxl);
            return p;
        }

        private static void AddCard(StackPanel stack, FrameworkElement card)
        {
            card.Margin = new Thickness(0, 0, 0, Wui.Space.Md + 2);
            stack.Children.Add(card);
        }

        /// <summary>进度横幅：把流程面板的状态行包进一张醒目的强调色卡片（放大字号 + 强调色底），放页标题正下方。</summary>
        private static Border StatusBanner(FrameworkElement statusRow)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(Wui.Radius.Control);
            b.Padding = new Thickness(Wui.Space.Lg, Wui.Space.Md + 2, Wui.Space.Lg, Wui.Space.Md + 2);
            b.SetResourceReference(Border.BackgroundProperty, Wui.KAccentSoft);
            b.Child = statusRow;
            return b;
        }

        private static System.Windows.Setter NamedSet(string targetName, DependencyProperty p, object v)
        {
            System.Windows.Setter s = new System.Windows.Setter();
            s.TargetName = targetName;
            s.Property = p;
            s.Value = v;
            return s;
        }

        private bool Confirm(string title, string text)
        {
            return Wui.Confirm(this, title, text);
        }

        private bool ConfirmDanger(string title, string text)
        {
            return Wui.ConfirmDanger(this, title, text, "确定");
        }

        private static bool IsAccessDenied(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("拒绝访问", StringComparison.Ordinal) >= 0 ||
                   error.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("0x80070005", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string SystemVolumeLetter()
        {
            try
            {
                string root = System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                if (!string.IsNullOrEmpty(root) && root.Length >= 2) return root.Substring(0, 2);
            }
            catch
            {
            }
            return "C:";
        }
    }
}
