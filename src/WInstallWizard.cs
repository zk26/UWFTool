using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using Forms = System.Windows.Forms;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>
    /// 批量操作流程面板（安装 / 壁纸 / 快捷方式三种模式）：关闭 UWF 保护（filter disable）→ 重启 → 等待上线
    /// → 分发执行 → 恢复还原 → 重启生效。原来是弹窗向导，现在整块嵌进「更多功能」的页面里。
    /// </summary>
    public class WInstallWizard : Grid
    {
        private readonly List<Machine> _candidates = new List<Machine>();
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;

        private UniformGrid _machineList;
        private readonly Dictionary<Machine, CheckBox> _checks = new Dictionary<Machine, CheckBox>();
        private TextBox _log;
        private TextBlock _progressText;
        private int _finishedTargets;
        private TextBox _installer;
        private CheckBox _silent;
        private TextBox _extraArgs;
        private CheckBox _wait;
        private CheckBox _interactive;
        private TextBox _parallel;
        private WinButton _startButton;
        private WinButton _cancelButton;

        private RadioButton _modeInstall, _modePortable, _srcLocal, _srcRemote;
        private Grid _installRow, _portableRow;
        private TextBlock _srcDesc;
        private TextBox _deployDir;
        private TextBox _portDir;
        private TextBox _portTarget;
        private TextBox _portExe;
        private TextBox _portLink;
        private CheckBox _portDesktop;

        private StepUi _s1, _s2, _s3, _s4, _s5, _s6;
        private FleetRunner _runner;
        private string _lastDone = "";

        private int _autoPhase = -1;
        private bool _stopAuto;
        private int _lastOk, _lastBad;

        /// <summary>本轮自动流程里“本来就已经暂停还原”的机器：不用再关保护，也不用重启。</summary>
        private readonly HashSet<Machine> _alreadyOff = new HashSet<Machine>();
        private readonly object _alreadyOffLock = new object();

        private TextBlock _machineCount;
        private Border _busyPill;

        /// <summary>执行中的输入卡（目标机器 / 来源）：变灰禁止修改。</summary>
        private Border _inputCard1, _inputCard2;
        /// <summary>执行状态回调：页面用它禁用自己的输入区（如换壁纸页的壁纸来源卡）。</summary>
        public Action<bool> RunningChanged;

        /// <summary>自动流程（含等待重启 / 等在线间隙）是否正在执行：主窗用它拦截切页、关窗。</summary>
        public bool IsRunning { get { return _autoPhase >= 0 || (_runner != null && _runner.Running); } }

        /// <summary>壁纸模式：图片路径与适应方式由换壁纸页提供（页面里选一次，流程直接用）。</summary>
        private readonly bool _wallpaperMode;
        public Func<string> WallpaperPathProvider;
        public Func<int> WallpaperStyleProvider;

        /// <summary>快捷方式模式：第 4 阶段把已装程序 / 学生机路径快捷到公共桌面。</summary>
        private readonly bool _shortcutMode;
        private RadioButton _scAppMode, _scPathMode;
        private WinButton _scScanBtn;
        private TextBlock _scScanStatus;
        private Wui.Dropdown _scApp;
        private TextBox _scName, _scPathName, _scPath, _scArgs;
        private Grid _scAppRow, _scPathRow;
        /// <summary>扫描结果：程序名 → 每台机器自己的条目（快捷方式要用各机器自己的主程序路径）。</summary>
        private class ScSrc
        {
            public string Target = "";   // 目标 exe
            public string Args = "";     // 启动参数（开始菜单快捷方式自带的，如 IDLE 的 idle.pyw）
            public string WorkDir = "";
            public string Icon = "";
        }
        private readonly Dictionary<string, Dictionary<Machine, ScSrc>> _scApps =
            new Dictionary<string, Dictionary<Machine, ScSrc>>(StringComparer.OrdinalIgnoreCase);
        private readonly object _scAppsLock = new object();

        private class StepUi
        {
            public FrameworkElement Row;
            public Border RowCard;      // 整行软底（执行中蓝 / 完成绿），与「安装四步」样式一致
            public Border Pill;
        }

        private bool _gone;
        private bool IsGone { get { return _gone; } }

        public WInstallWizard(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory,
            bool wallpaperMode, bool shortcutMode)
        {
            _owner = owner;
            _settings = settings;
            _targetFactory = targetFactory;
            _wallpaperMode = wallpaperMode;
            _shortcutMode = shortcutMode;

            // 嵌在页面里的流程面板：Body 由各卡片纵向排好，直接放进页面的滚动栈
            // （页面外层已有滚动容器，这里不能再包一层 Scroll——嵌套 ScrollViewer 会吞滚轮事件）
            Body = new StackPanel();
            Body.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            Children.Add(Body);

            BuildFlow(Body);
        }

        private readonly Window _owner;

        /// <summary>整个流程面板的内容（目标机器 / 来源 / 执行阶段 / 进度 / 按钮），嵌进页面用。</summary>
        public readonly StackPanel Body;

        /// <summary>进度状态行（大号状态文字 + 空闲/执行中胶囊）：页面把它挂到页标题下方的醒目横幅里。</summary>
        public Grid StatusRow;

        /// <summary>页面切换到本功能时刷新候选机器：带教师机总览里勾选的机器（没勾就带全部，默认不预选）。</summary>
        public void SetCandidates(List<Machine> machines, bool preselectChecked)
        {
            if (_runner != null && _runner.Running) return;
            _candidates.Clear();
            _candidates.AddRange(machines);
            _checks.Clear();
            _machineList.Children.Clear();
            foreach (Machine m in _candidates)
            {
                CheckBox chk = Wui.Check("");
                chk.IsChecked = preselectChecked;
                chk.Checked += delegate { UpdateMachineCount(); };
                chk.Unchecked += delegate { UpdateMachineCount(); };
                _checks[m] = chk;
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                chk.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(chk);
                TextBlock nm = Wui.Text(m.Name, Wui.SizeBody, false, Wui.KText);
                nm.VerticalAlignment = VerticalAlignment.Center;
                nm.TextTrimming = TextTrimming.CharacterEllipsis;
                nm.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                Grid.SetColumn(nm, 1);
                row.Children.Add(nm);
                Border wrap = new Border();
                wrap.Padding = new Thickness(4, 5, 4, 5);
                // 整行可点：点名字、点行内空白都能勾选/取消（点复选框本身由它自己处理，不会重复切换）
                wrap.Background = System.Windows.Media.Brushes.Transparent;
                wrap.Cursor = System.Windows.Input.Cursors.Hand;
                wrap.MouseLeftButtonDown += delegate { chk.IsChecked = chk.IsChecked != true; };
                wrap.Child = row;
                _machineList.Children.Add(wrap);
            }
            UpdateMachineCount();
            RefreshStepState();
        }

        private void BuildFlow(StackPanel body)
        {
            // ---------------- 目标机器卡
            StackPanel mcBody;
            Border mcCard = Wui.Card("目标机器", out mcBody, null);
            Grid mcHead = new Grid();
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _machineCount = Wui.Text("已选 0 / 0 台", Wui.SizeCap, false, Wui.KAccent);
            _machineCount.VerticalAlignment = VerticalAlignment.Center;
            _machineCount.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            mcHead.Children.Add(_machineCount);
            WinButton all = Wui.Button("全选");
            all.Padding = new Thickness(10, 4, 10, 5);
            all.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            all.Click += delegate { SetAll(true); };
            WinButton none = Wui.Button("全不选");
            none.Padding = new Thickness(10, 4, 10, 5);
            none.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            none.Click += delegate { SetAll(false); };
            WinButton invert = Wui.Button("反选");
            invert.Padding = new Thickness(10, 4, 10, 5);
            invert.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            invert.Click += delegate
            {
                foreach (KeyValuePair<Machine, CheckBox> kv in _checks)
                    kv.Value.IsChecked = kv.Value.IsChecked != true;
            };
            Grid.SetColumn(all, 3); Grid.SetColumn(none, 3);
            Grid.SetColumn(invert, 3);
            // 三个按钮挤在末列会重叠，改成 HStack
            mcHead.Children.Remove(all); mcHead.Children.Remove(none); mcHead.Children.Remove(invert);
            StackPanel selBtns = Wui.HStack();
            selBtns.VerticalAlignment = VerticalAlignment.Center;
            selBtns.Children.Add(all);
            selBtns.Children.Add(none);
            selBtns.Children.Add(invert);
            Grid.SetColumn(selBtns, 3);
            mcHead.Children.Add(selBtns);
            mcBody.Children.Add(mcHead);

            ScrollViewer mSv = new ScrollViewer();
            mSv.MaxHeight = 160;
            mSv.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            mSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            mSv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _machineList = new UniformGrid { Columns = 2 };   // 机器多时两列铺开，列表可滚动；内容由 SetCandidates 填充
            Border mListCard = Wui.PanelCard(_machineList);
            mListCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            mSv.Content = mListCard;
            mcBody.Children.Add(mSv);
            body.Children.Add(mcCard);
            _inputCard1 = mcCard;

            // ---------------- 软件来源卡（壁纸模式不建：图片和适应方式由换壁纸页提供，避免选两次）
            if (!_wallpaperMode)
            {
                StackPanel scBody;
                Border scCard = Wui.Card(_shortcutMode ? "快捷方式来源" : "软件来源", out scBody, null);
                if (_shortcutMode) BuildShortcutControls(scBody);
                else BuildInstallControls(scBody);
                body.Children.Add(scCard);
                _inputCard2 = scCard;
            }

            // ---------------- 执行阶段卡
            StackPanel phBody;
            Border phCard = Wui.Card("执行阶段", out phBody, null);
            _s1 = MakePhase(1, "关闭保护（暂停还原）");
            _s2 = MakePhase(2, "重启机器");
            _s3 = MakePhase(3, "等待在线，确认保护已关");
            _s4 = MakePhase(4, _wallpaperMode ? "分发并设置壁纸" : (_shortcutMode ? "创建快捷方式" : "分发并安装软件"));
            _s5 = MakePhase(5, "恢复还原（重新开启保护）");
            _s6 = MakePhase(6, "重启生效（完成）");
            StepUi[] phaseRows = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = 0; i < phaseRows.Length; i++)
            {
                phaseRows[i].Row.Margin = new Thickness(0, 2, 0, 2);
                phBody.Children.Add(phaseRows[i].Row);
            }
            body.Children.Add(phCard);

            // ---------------- 进度状态行：单独暴露给页面，放到页标题下方的醒目横幅里（页面负责挂载）
            StatusRow = new Grid();
            StatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            StatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _progressText = Wui.Text("就绪", Wui.SizeH2, true, Wui.KText);
            _progressText.TextTrimming = TextTrimming.CharacterEllipsis;
            _progressText.VerticalAlignment = VerticalAlignment.Center;
            StatusRow.Children.Add(_progressText);
            _busyPill = Wui.Pill("空闲", Wui.KTextMut, Wui.KCardSub);
            Grid.SetColumn(_busyPill, 1);
            StatusRow.Children.Add(_busyPill);

            // ---------------- 执行进度卡（状态行已挪到页顶横幅，这里只留日志）
            StackPanel lgBody;
            Border lgCard = Wui.Card("执行进度", out lgBody, null);
            _log = Wui.MonoInput(true);
            _log.IsReadOnly = true;
            _log.IsReadOnlyCaretVisible = false;
            _log.SetResourceReference(TextBox.BackgroundProperty, Wui.KCardSub);
            _log.SetResourceReference(TextBox.BorderBrushProperty, Wui.KDivider);
            _log.FontSize = Wui.SizeTiny;
            _log.MaxHeight = 150;
            lgBody.Children.Add(_log);
            body.Children.Add(lgCard);

            // 卡片统一间隙：与页面 AddCard 相同的 18px（更多功能页卡间不再紧贴）
            foreach (object o in body.Children)
            {
                Border c = o as Border;
                if (c != null && c.CornerRadius.TopLeft >= Wui.Radius.Card) c.Margin = new Thickness(0, 0, 0, Wui.Space.Md + 2);
            }

            // ---------------- 底部动作条
            Grid foot = new Grid();
            foot.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock tip = Wui.Wrap(Wui.Text("执行中点「取消」：当前阶段结束后停止后续阶段。", Wui.SizeTiny, false, Wui.KTextMut2));
            tip.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(tip);
            _cancelButton = Wui.Button("取消");
            _cancelButton.Padding = new Thickness(16, 7, 16, 8);
            _cancelButton.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _cancelButton.Click += delegate { OnCancelClick(); };
            Grid.SetColumn(_cancelButton, 1);
            foot.Children.Add(_cancelButton);
            _startButton = Wui.PrimaryButton(_wallpaperMode ? "开始换壁纸" : (_shortcutMode ? "开始创建" : "开始安装"));
            _startButton.Padding = new Thickness(20, 8, 20, 9);
            _startButton.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _startButton.Click += delegate { OnStartClick(); };
            Grid.SetColumn(_startButton, 2);
            foot.Children.Add(_startButton);
            body.Children.Add(foot);
            // 底部按钮显式居中
            _cancelButton.VerticalAlignment = VerticalAlignment.Center;
            _startButton.VerticalAlignment = VerticalAlignment.Center;
            tip.VerticalAlignment = VerticalAlignment.Center;

            LogLine(_wallpaperMode
                ? "向导已就绪，共 " + _candidates.Count + " 台计算机。勾好机器、选好图片后点「开始换壁纸」。"
                : _shortcutMode
                    ? "向导已就绪，共 " + _candidates.Count + " 台计算机。勾好机器、选好要快捷的程序后点「开始创建」。"
                    : "向导已就绪，共 " + _candidates.Count + " 台计算机。勾好机器与软件来源后点「开始安装」。");
            SetStatus(_s1, "等待", Wui.KTextMut);
            SetStatus(_s2, "等待", Wui.KTextMut);
            SetStatus(_s3, "等待", Wui.KTextMut);
            SetStatus(_s4, "等待", Wui.KTextMut);
            SetStatus(_s5, "等待", Wui.KTextMut);
            SetStatus(_s6, "等待", Wui.KTextMut);
            UpdateMachineCount();

            // 打开向导就自动查一遍机器现状：已经关过保护的，开始安装时会自动衔接
            Loaded += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { AutoCheckState(); }), DispatcherPriority.ApplicationIdle);
            };
        }

        private static void phRows(StepUi[] rows, int i, StackPanel host)
        {
            host.Children.Add(rows[i].Row);
        }

        private StepUi MakePhase(int number, string title)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 2, 0, 2);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock name = Wui.Text(number + "  " + title, Wui.SizeBody, false, Wui.KText);
            name.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(name);
            Border pill = Wui.Pill("等待", Wui.KTextMut, Wui.KCardSub);
            pill.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(pill, 1);
            g.Children.Add(pill);
            StepUi ui = new StepUi();
            ui.Pill = pill;
            // 整行包一层圆角软底：执行中蓝底、完成绿底（对齐本机安装页「安装四步」样式）
            Border rowCard = new Border();
            rowCard.CornerRadius = new CornerRadius(Wui.Radius.Control);
            rowCard.Padding = new Thickness(Wui.Space.Md, 4, Wui.Space.Md, 4);
            rowCard.Child = g;
            ui.RowCard = rowCard;
            ui.Row = rowCard;
            return ui;
        }

        private void BuildInstallControls(StackPanel host)
        {
            _srcDesc = Wui.Wrap(Wui.Text("", Wui.SizeCap, false, Wui.KTextMut));
            _srcDesc.LineHeight = 17;
            host.Children.Add(_srcDesc);

            // 模式 / 来源一行
            StackPanel modeRow = Wui.HStack();
            modeRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _modeInstall = Wui.Radio("安装包");
            _modeInstall.IsChecked = true;
            _modePortable = Wui.Radio("便携版（目录）");
            _modePortable.Margin = new Thickness(Wui.Space.Xl, 0, 0, 0);
            TextBlock srcL = Wui.Text("来源", Wui.SizeCap, false, Wui.KTextMut);
            srcL.Margin = new Thickness(Wui.Space.Xxl, 0, Wui.Space.Sm, 0);
            srcL.VerticalAlignment = VerticalAlignment.Center;
            _srcLocal = Wui.Radio("从教师机分发");
            _srcLocal.IsChecked = true;
            _srcRemote = Wui.Radio("文件已在学生机（电子教室等已传好）");
            _srcRemote.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            modeRow.Children.Add(_modeInstall);
            modeRow.Children.Add(_modePortable);
            modeRow.Children.Add(srcL);
            modeRow.Children.Add(_srcLocal);
            modeRow.Children.Add(_srcRemote);
            host.Children.Add(modeRow);

            // 安装包区（两行 Grid）
            _installRow = new Grid();
            _installRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            for (int i = 0; i < 4; i++) _installRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _installRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _installRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _installRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _installRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock l = Wui.Text("安装包", Wui.SizeBody, false, Wui.KText);
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            _installRow.Children.Add(l);
            _installer = Wui.Input();
            _installer.Width = 240;
            _installer.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(_installer, 1);
            _installRow.Children.Add(_installer);
            WinButton browse = Wui.Button("浏览…");
            browse.Padding = new Thickness(12, 5, 12, 6);
            browse.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            browse.Click += delegate
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择要安装到学生机的程序";
                dlg.Filter = "安装程序|*.exe;*.msi;*.bat;*.cmd|所有文件|*.*";
                if (dlg.ShowDialog(_owner) == true) _installer.Text = dlg.FileName;
            };
            Grid.SetColumn(browse, 2);
            _installRow.Children.Add(browse);
            _silent = Wui.Check("静默安装");
            _silent.IsChecked = true;
            _silent.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            _silent.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_silent, 3);
            _installRow.Children.Add(_silent);
            _wait = Wui.Check("等待安装完成");
            _wait.IsChecked = true;
            _wait.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            _wait.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_wait, 4);
            _installRow.Children.Add(_wait);

            TextBlock ddl = Wui.Text("放到学生机", Wui.SizeCap, false, Wui.KTextMut);
            ddl.VerticalAlignment = VerticalAlignment.Center;
            ddl.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Sm, 0);
            Grid.SetRow(ddl, 1);
            _installRow.Children.Add(ddl);
            _deployDir = Wui.Input(@"C:\Windows\Temp\UWFTeacher\deploy");
            _deployDir.Width = 240;
            _deployDir.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Lg, 0);
            Grid.SetRow(_deployDir, 1);
            Grid.SetColumn(_deployDir, 1);
            _installRow.Children.Add(_deployDir);

            TextBlock pl = Wui.Text("同时台数", Wui.SizeCap, false, Wui.KTextMut);
            pl.VerticalAlignment = VerticalAlignment.Center;
            pl.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Xs, 0);
            Grid.SetRow(pl, 1);
            Grid.SetColumn(pl, 2);
            _installRow.Children.Add(pl);
            _parallel = Wui.Input("4");
            _parallel.Width = 44;
            _parallel.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Lg, 0);
            _parallel.PreviewTextInput += delegate(object s, System.Windows.Input.TextCompositionEventArgs e)
            {
                int dummy;
                e.Handled = !int.TryParse(e.Text, out dummy);
            };
            Grid.SetRow(_parallel, 1);
            Grid.SetColumn(_parallel, 3);
            _installRow.Children.Add(_parallel);

            _interactive = Wui.Check("以登录用户运行");
            _interactive.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Lg, 0);
            _interactive.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(_interactive, 1);
            Grid.SetColumn(_interactive, 4);
            _installRow.Children.Add(_interactive);

            TextBlock eal = Wui.Text("附加参数（可选）", Wui.SizeCap, false, Wui.KTextMut);
            eal.VerticalAlignment = VerticalAlignment.Center;
            eal.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Sm, 0);
            Grid.SetRow(eal, 2);
            _installRow.Children.Add(eal);
            _extraArgs = Wui.Input();
            _extraArgs.Width = 240;
            _extraArgs.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            Grid.SetRow(_extraArgs, 2);
            Grid.SetColumn(_extraArgs, 1);
            _installRow.Children.Add(_extraArgs);
            host.Children.Add(_installRow);

            // 便携版区（两行）
            _portableRow = new Grid();
            _portableRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _portableRow.Visibility = Visibility.Collapsed;
            for (int i = 0; i < 6; i++) _portableRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _portableRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _portableRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _portableRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock dl = Wui.Text("目录", Wui.SizeBody, false, Wui.KText);
            dl.VerticalAlignment = VerticalAlignment.Center;
            dl.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            _portableRow.Children.Add(dl);
            _portDir = Wui.Input();
            _portDir.Width = 230;
            _portDir.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(_portDir, 1);
            _portableRow.Children.Add(_portDir);
            WinButton browseDir = Wui.Button("浏览…");
            browseDir.Padding = new Thickness(12, 5, 12, 6);
            browseDir.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            browseDir.Click += delegate
            {
                Forms.FolderBrowserDialog dlg = new Forms.FolderBrowserDialog();
                dlg.Description = "选择便携版软件的文件夹（会整个复制到学生机）";
                if (dlg.ShowDialog() == Forms.DialogResult.OK)
                {
                    _portDir.Text = dlg.SelectedPath;
                    try
                    {
                        string[] exes = Directory.GetFiles(dlg.SelectedPath, "*.exe");
                        if (exes.Length >= 1 && _portExe.Text.Trim().Length == 0) _portExe.Text = Path.GetFileName(exes[0]);
                    }
                    catch { }
                }
            };
            Grid.SetColumn(browseDir, 2);
            _portableRow.Children.Add(browseDir);
            TextBlock tl = Wui.Text("装到学生机", Wui.SizeCap, false, Wui.KTextMut);
            tl.VerticalAlignment = VerticalAlignment.Center;
            tl.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(tl, 3);
            _portableRow.Children.Add(tl);
            _portTarget = Wui.Input(@"C:\Program Files");
            _portTarget.Width = 200;
            Grid.SetColumn(_portTarget, 4);
            _portableRow.Children.Add(_portTarget);

            TextBlock el = Wui.Text("快捷启动程序", Wui.SizeCap, false, Wui.KTextMut);
            el.VerticalAlignment = VerticalAlignment.Center;
            el.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Sm, 0);
            Grid.SetRow(el, 1);
            _portableRow.Children.Add(el);
            _portExe = Wui.Input();
            _portExe.Width = 160;
            _portExe.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Sm, 0);
            Grid.SetRow(_portExe, 1);
            Grid.SetColumn(_portExe, 1);
            _portableRow.Children.Add(_portExe);
            WinButton browseExe = Wui.Button("选程序…");
            browseExe.Padding = new Thickness(12, 5, 12, 6);
            browseExe.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Lg, 0);
            browseExe.Click += delegate { BrowsePortableExe(); };
            Grid.SetRow(browseExe, 1);
            Grid.SetColumn(browseExe, 2);
            _portableRow.Children.Add(browseExe);
            TextBlock nl = Wui.Text("快捷方式名", Wui.SizeCap, false, Wui.KTextMut);
            nl.VerticalAlignment = VerticalAlignment.Center;
            nl.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Sm, 0);
            Grid.SetRow(nl, 1);
            Grid.SetColumn(nl, 3);
            _portableRow.Children.Add(nl);
            _portLink = Wui.Input();
            _portLink.Width = 130;
            _portLink.Margin = new Thickness(0, Wui.Space.Sm, Wui.Space.Lg, 0);
            Grid.SetRow(_portLink, 1);
            Grid.SetColumn(_portLink, 4);
            _portableRow.Children.Add(_portLink);
            _portDesktop = Wui.Check("公共桌面快捷方式");
            _portDesktop.IsChecked = true;
            _portDesktop.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            _portDesktop.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(_portDesktop, 1);
            Grid.SetColumn(_portDesktop, 5);
            _portableRow.Children.Add(_portDesktop);
            host.Children.Add(_portableRow);

            _modeInstall.Checked += delegate { SyncMode(); };
            _modePortable.Checked += delegate { SyncMode(); };
            _srcLocal.Checked += delegate { SyncMode(); };
            _srcRemote.Checked += delegate { SyncMode(); };
            SyncMode();
        }

        private void BrowsePortableExe()
        {
            string baseDir = (_portDir.Text ?? "").Trim();
            if (_srcLocal.IsChecked == true && Directory.Exists(baseDir))
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择要创建快捷启动的程序（在刚才选的目录里）";
                dlg.InitialDirectory = baseDir;
                dlg.Filter = "程序|*.exe;*.bat;*.cmd|所有文件|*.*";
                if (dlg.ShowDialog(_owner) == true)
                {
                    string full = dlg.FileName;
                    _portExe.Text = full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)
                        ? full.Substring(baseDir.Length).TrimStart('\\')
                        : Path.GetFileName(full);
                    if (_portLink.Text.Trim().Length == 0) _portLink.Text = Path.GetFileNameWithoutExtension(full);
                }
            }
            else if (_srcRemote.IsChecked == true && baseDir.Length > 0)
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "随便挑一个同名程序（只用于自动填相对文件名，路径按学生机目录算）";
                dlg.Filter = "程序|*.exe;*.bat;*.cmd|所有文件|*.*";
                if (dlg.ShowDialog(_owner) == true)
                {
                    _portExe.Text = Path.GetFileName(dlg.FileName);
                    if (_portLink.Text.Trim().Length == 0) _portLink.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
                }
            }
            else
            {
                Wui.Message(_owner, "提示", "请先选择/填写软件目录。");
            }
        }

        private void SyncMode()
        {
            bool portable = _modePortable.IsChecked == true;
            bool remote = _srcRemote.IsChecked == true;
            _installRow.Visibility = portable ? Visibility.Collapsed : Visibility.Visible;
            _portableRow.Visibility = portable ? Visibility.Visible : Visibility.Collapsed;
            _deployDir.IsEnabled = !remote;
            _portTarget.IsEnabled = !remote;
            if (portable)
            {
                _srcDesc.Text = remote
                    ? "目录已在学生机：填学生机上的目录路径，选好快捷启动的程序，本工具在公共桌面创建快捷方式。"
                    : "目录自动上传到学生机（默认 C:\\Program Files\\<目录名>），选好快捷启动的程序，公共桌面快捷方式全自动创建。";
            }
            else
            {
                _srcDesc.Text = remote
                    ? "文件已由电子教室传到学生机：填学生机上的完整路径，远程拉起安装（先切到该目录再运行，输出与退出码回传日志）。"
                    : "安装包自动上传并静默运行：参数按安装包类型自动选（Inno→/VERYSILENT、NSIS→/S、MSI→/quiet），识别不准可在「附加参数」改；输入法等按用户安装的软件请勾「以登录用户运行」。";
            }
            _srcDesc.Text += "  装前自动确认保护已关闭，未生效的机器会跳过。";
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
        }

        // ------------------------------------------------------------ 自动流程

        private void OnStartClick()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }
            string plan;
            if (_wallpaperMode) plan = PrepareWallpaperPlan();
            else if (_shortcutMode) plan = PrepareShortcutPlan();
            else plan = _modePortable.IsChecked == true ? PreparePortablePlan() : PrepareInstallerPlan();
            if (plan == null) return;
            if (!ConfirmStart(t, plan)) return;
            StartAuto();
        }

        private string PrepareWallpaperPlan()
        {
            string file = WallpaperPathProvider != null ? (WallpaperPathProvider() ?? "").Trim() : "";
            if (file.Length == 0) { Wui.Message(_owner, "提示", "请先在上方「壁纸来源」里选一张教师机上的图片。"); return null; }
            if (!File.Exists(file)) { Wui.Message(_owner, "提示", "图片不存在：" + file); return null; }
            return "图片：" + file + "\r\n适应方式：" + WallpaperStyleLabel(CurrentWallpaperStyle());
        }

        private int CurrentWallpaperStyle()
        {
            int i = WallpaperStyleProvider != null ? WallpaperStyleProvider() : 0;
            return i < 0 ? 0 : (i > 4 ? 4 : i);
        }

        private static string[] WallpaperStyleLabels()
        {
            return new string[]
            {
                "填充（铺满屏幕，比例不变，可能裁掉边缘）",
                "适应（完整显示，比例不变，可能留黑边）",
                "拉伸（铺满屏幕，比例可能变形）",
                "居中（按原图大小，四周可能露底）",
                "平铺（小图重复铺满屏幕）"
            };
        }

        private static string WallpaperStyleLabel(int index)
        {
            string[] a = WallpaperStyleLabels();
            return index >= 0 && index < a.Length ? a[index] : a[0];
        }

        private static string WallpaperStyleKey(int index)
        {
            switch (index)
            {
                case 1: return "fit";
                case 2: return "stretch";
                case 3: return "center";
                case 4: return "tile";
                default: return "fill";
            }
        }

        private string PrepareInstallerPlan()
        {
            bool remote = _srcRemote.IsChecked == true;
            string file = (_installer.Text ?? "").Trim();
            if (file.Length == 0)
            {
                Wui.Message(_owner, "提示", remote ? "请填写学生机上的安装包完整路径。" : "请选择一个安装包。");
                return null;
            }
            if (!remote && !File.Exists(file))
            {
                Wui.Message(_owner, "提示", "请选择一个存在的安装包。");
                return null;
            }
            InstallerInfo pkg = DetectInstaller(file);
            string args = "";
            if (_silent.IsChecked == true) args = pkg.SilentArgs;
            string extra = (_extraArgs.Text ?? "").Trim();
            if (extra.Length > 0) args = args.Length > 0 ? args + " " + extra : extra;
            string deployDir = (_deployDir.Text ?? "").Trim();
            if (deployDir.Length == 0) deployDir = @"C:\Windows\Temp\UWFTeacher\deploy";
            return (remote ? "学生机路径：" : "安装包：") + file +
                   "\r\n安装包类型：" + pkg.TypeName +
                   (remote ? "" : "\r\n放到学生机：" + deployDir) +
                   "\r\n安装方式：" + (args.Length > 0 ? "静默安装（参数 " + args + "）" : "不加静默参数（可能弹安装界面）") +
                   (_interactive.IsChecked == true ? "，以登录用户身份运行" : "") +
                   (_wait.IsChecked == true ? "，等待安装结束" : "，不等待安装结束");
        }

        private string PreparePortablePlan()
        {
            bool remote = _srcRemote.IsChecked == true;
            string dir = (_portDir.Text ?? "").Trim();
            string exeRel = (_portExe.Text ?? "").Trim().Replace('/', '\\').TrimStart('\\');
            string linkName = (_portLink.Text ?? "").Trim();
            bool desktop = _portDesktop.IsChecked == true;
            if (dir.Length == 0) { Wui.Message(_owner, "提示", remote ? "请填写学生机上的目录完整路径。" : "请选择便携版软件的文件夹。"); return null; }
            if (!remote && !Directory.Exists(dir)) { Wui.Message(_owner, "提示", "文件夹不存在：" + dir); return null; }
            if (exeRel.Length == 0) { Wui.Message(_owner, "提示", "请填写快捷启动程序（目录内的相对路径，如 MyApp.exe）。"); return null; }
            if (desktop && linkName.Length == 0) { Wui.Message(_owner, "提示", "请填写快捷方式名称。"); return null; }
            string targetParent = (_portTarget.Text ?? "").Trim();
            if (targetParent.Length == 0) targetParent = @"C:\Program Files";
            return (remote ? "学生机目录：" : "本地目录：") + dir +
                   (remote ? "" : "\r\n装到学生机：" + targetParent + "\\＜目录名＞") +
                   "\r\n快捷启动程序：" + exeRel +
                   (desktop ? "\r\n公共桌面快捷方式：" + linkName : "\r\n（不创建快捷方式）");
        }

        private bool ConfirmStart(List<Machine> t, string plan)
        {
            if (_wallpaperMode) return ConfirmWallpaperStart(t, plan);
            if (_shortcutMode) return ConfirmShortcutStart(t, plan);
            int n = t.Count;
            string text =
                "将自动连续执行 6 个阶段（中途不再逐步确认）：关保护 → 重启 → 等在线 → 分发安装 → 恢复还原 → 重启生效，目标 " + n + " 台。\r\n" +
                plan + "\r\n" +
                "重启期间机器离线 1–2 分钟，请确认没有学生正在使用；装完会自动恢复还原并重启。\r\n\r\n" +
                "确认开始？";
            return Wui.Confirm(_owner, "开始自动安装", text);
        }

        private bool ConfirmWallpaperStart(List<Machine> t, string plan)
        {
            int n = t.Count;
            string text =
                "将自动连续执行 6 个阶段（中途不再逐步确认）：关保护 → 重启 → 等在线 → 分发壁纸 → 恢复还原 → 重启生效，目标 " + n + " 台。\r\n" +
                plan + "\r\n" +
                "壁纸会在已登录的桌面会话里立即生效（没登录桌面会失败）；重启期间机器离线 1–2 分钟。\r\n\r\n" +
                "确认开始？";
            return Wui.Confirm(_owner, "开始自动换壁纸", text);
        }

        private bool ConfirmShortcutStart(List<Machine> t, string plan)
        {
            int n = t.Count;
            string text =
                "将自动连续执行 6 个阶段（中途不再逐步确认）：关保护 → 重启 → 等在线 → 创建快捷方式 → 恢复还原 → 重启生效，目标 " + n + " 台。\r\n" +
                plan + "\r\n" +
                "快捷方式写到公共桌面，所有账号都能看到；机器上没装对应程序会明确报错。\r\n\r\n" +
                "确认开始？";
            return Wui.Confirm(_owner, "开始自动创建快捷方式", text);
        }

        private void StartAuto()
        {
            _stopAuto = false;
            _autoPhase = 0;
            lock (_alreadyOffLock) _alreadyOff.Clear();
            LogLine("自动流程开始：目标 " + Checked().Count + " 台，依次执行 6 个阶段。");
            RunPhase(0);
        }

        private void RunPhase(int idx)
        {
            _autoPhase = idx;
            if (idx == 0)
                RunStep("暂停还原", delegate(Machine m) { return EnsureProtectionOff(m); }, _s1, delegate { AfterPhase(0); });
            else if (idx == 1)
                RunStep("重启", delegate(Machine m) { return RestartUnlessAlreadyOff(m); }, _s2, delegate { AfterPhase(1); });
            else if (idx == 2)
                RunStep("等待在线", delegate(Machine m) { return WaitOnlineResult(m); }, _s3, delegate { AfterPhase(2); });
            else if (idx == 3)
            {
                if (_wallpaperMode) DoWallpaper(delegate { AfterPhase(3); });
                else if (_shortcutMode) DoShortcut(delegate { AfterPhase(3); });
                else DoInstall(delegate { AfterPhase(3); });
            }
            else if (idx == 4)
                RunStep("恢复还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "enable", m.State); }, _s5, delegate { AfterPhase(4); });
            else if (idx == 5)
                RunStep("重启生效", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s6, delegate { AfterPhase(5); });
        }

        private void AfterPhase(int idx)
        {
            if (_stopAuto) { StopAuto("已取消", "已取消"); return; }
            if (_lastBad > 0) { StopAuto("阶段失败", "已停止"); return; }
            if (idx == 4)
            {
                // 恢复还原已排队：问老师现在就重启还是先保持关闭继续干别的活
                if (AskRestartNow()) { RunPhase(5); return; }
                DeferRestart();
                return;
            }
            if (idx >= 5) { FinishAuto(); return; }
            RunPhase(idx + 1);
        }

        /// <summary>恢复还原排队完成后：现在重启生效，还是先不重启（保护保持关闭，稍后机房总览统一重启）。</summary>
        private bool AskRestartNow()
        {
            return Wui.ConfirmChoice(_owner, "重启生效",
                "恢复还原已排队，重启后保护恢复。\r\n\r\n" +
                "「现在重启」：立即重启，保护马上恢复。\r\n" +
                "「一会重启」：先保持关闭，可继续换壁纸 / 快捷方式 / 装 / 卸软件（自动跳过前几步），全部做完后到「机房总览」点「重启」统一生效。",
                "现在重启", "一会重启");
        }

        /// <summary>「一会重启」：跳过第 6 阶段，保持保护关闭，稍后在机房总览重启。</summary>
        private void DeferRestart()
        {
            _autoPhase = -1;
            _lastDone = "恢复还原（待重启）";
            SetStatus(_s6, "已跳过（稍后重启生效）", Wui.KAmber);
            SetButtons(true);
            LogLine("已选择「一会重启」：恢复还原已排队，改动不会丢；期间可继续其他批量操作（会自动跳过关保护）。" +
                    "全部做完后到「机房总览」点「重启」统一生效。");
            Wui.Message(_owner, "流程完成（未重启）",
                "恢复还原已排队，还没重启生效。\r\n" +
                "可继续其他批量操作（自动跳过关保护和重启）；全部做完后到「机房总览」点「重启」统一生效。\r\n" +
                "注意：不重启期间，学生机上的改动会永久保存。");
        }

        private void StopAuto(string why, string restText)
        {
            int stopped = _autoPhase;
            _autoPhase = -1;
            StepUi[] all = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = stopped + 1; i < all.Length; i++) SetStatus(all[i], restText, Wui.KTextMut);
            SetButtons(true);
            LogLine("自动流程停止（" + why + "）：第 " + (stopped + 1) + " 个阶段之后的操作没有执行。");
            if (why == "阶段失败")
            {
                Wui.Message(_owner, "流程已停止",
                    "阶段【" + PhaseName(stopped) + "】有 " + _lastBad + " 台失败，自动流程已停止，后续阶段不会执行。\r\n\r\n" +
                    "可在下方日志查看失败原因；处理后再点「开始安装」。");
            }
        }

        private void FinishAuto()
        {
            _autoPhase = -1;
            _lastDone = "重启生效";
            SetButtons(true);
            RefreshStepState();
            if (_wallpaperMode)
            {
                LogLine("自动流程全部完成：学生机已重启并回到全盘还原状态，桌面壁纸已更换并保留。");
                Wui.Message(_owner, "换壁纸完成", "6 个阶段全部完成：学生机已回到全盘保护状态，桌面壁纸已更换并保留。");
            }
            else if (_shortcutMode)
            {
                LogLine("自动流程全部完成：学生机已重启并回到全盘还原状态，桌面快捷方式已创建并保留。");
                Wui.Message(_owner, "快捷方式完成", "6 个阶段全部完成：学生机已回到全盘保护状态，桌面快捷方式已创建并保留。");
            }
            else
            {
                LogLine("自动流程全部完成：学生机已重启并回到全盘保护状态，刚装的软件仍在。");
                Wui.Message(_owner, "安装完成", "6 个阶段全部完成：学生机已回到全盘保护状态，刚装的软件仍在。");
            }
        }

        private string PhaseName(int idx)
        {
            string[] names = new string[]
            {
                "关闭保护", "重启", "等待在线",
                _wallpaperMode ? "分发壁纸" : (_shortcutMode ? "创建快捷方式" : "分发安装"),
                "恢复还原", "重启生效"
            };
            return names[idx];
        }

        private void OnCancelClick()
        {
            if (_autoPhase < 0 && (_runner == null || !_runner.Running))
            {
                LogLine("当前没有正在执行的任务。");
                return;
            }
            _stopAuto = true;
            if (_runner != null) _runner.Cancel();
            LogLine("已请求取消：当前阶段结束后停止，不再执行后续阶段。");
        }

        /// <summary>
        /// 阶段 1 关闭保护：先看目标机此刻是不是本来就没在保护（已暂停还原 / 维修模式）。
        /// 这类机器不用再关一次，也不用重启，直接进第 3 阶段等待在线。
        /// </summary>
        private UwfResult EnsureProtectionOff(Machine m)
        {
            Beat("正在确认 " + m.Name + " 是否已经在暂停还原…");
            RemoteState st = Remote.Query(TargetFor(m), 20000);
            m.State = st;
            m.LastSeen = DateTime.Now;
            if (st != null && st.Ok && st.UwfPresent && !st.FilterCurrent)
            {
                lock (_alreadyOffLock) _alreadyOff.Add(m);
                PostLog("  · " + m.Name + " 本来就在暂停还原，跳过关闭保护和重启。");
                return SkipResult("已在暂停还原，跳过关闭保护");
            }
            return Remote.Action(TargetFor(m), "disable", m.State);
        }

        /// <summary>阶段 2 重启：上一阶段判定为已暂停还原的机器不用重启。</summary>
        private UwfResult RestartUnlessAlreadyOff(Machine m)
        {
            lock (_alreadyOffLock)
            {
                if (_alreadyOff.Contains(m))
                {
                    PostLog("  · " + m.Name + " 已在暂停还原，跳过重启，直接进入下一步。");
                    return SkipResult("已在暂停还原，跳过重启");
                }
            }
            return Remote.Action(TargetFor(m), "restart", m.State);
        }

        /// <summary>“什么都没做但算成功”的结果：ExitCode 默认 0，批量流程按成功统计。</summary>
        private static UwfResult SkipResult(string note)
        {
            UwfResult r = new UwfResult();
            r.Command = note;
            r.StdOut = note;
            return r;
        }

        private UwfResult WaitOnlineResult(Machine m)
        {
            Func<bool> cancelled = delegate { return _runner != null && _runner.Cancelled; };
            UwfResult r = new UwfResult();
            r.Command = "等待在线并确认保护已关闭";
            int maxAttempts = 14;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                if (cancelled())
                {
                    r.ExitCode = 1;
                    r.StdErr = "已取消";
                    return r;
                }
                RemoteState st = Remote.Query(TargetFor(m), 20000);
                m.State = st;
                m.LastSeen = DateTime.Now;
                if (st != null && st.Ok)
                {
                    m.StatusText = "正常";
                    bool ready = !st.UwfPresent || st.InMaintenance || !st.FilterCurrent;
                    if (ready) return r;
                    if (attempt == 1) PostLog("  · " + m.Name + " 在线，但保护还没关闭，继续等重启生效…");
                }
                else
                {
                    m.StatusText = "失败";
                    if (attempt == 1) PostLog("  · " + m.Name + " 还没上线，继续等待…");
                }
                if (attempt < maxAttempts) System.Threading.Thread.Sleep(15000);
            }
            r.ExitCode = 1;
            r.StdErr = "等待超时（约 7 分钟）：机器一直离线或保护未关闭（重启可能被阻止）";
            return r;
        }

        private void UpdateMachineCount()
        {
            int n = 0;
            foreach (KeyValuePair<Machine, CheckBox> kv in _checks)
            {
                if (kv.Value.IsChecked == true) n++;
            }
            _machineCount.Text = "已选 " + n + " / " + _candidates.Count + " 台";
        }

        private List<Machine> Checked()
        {
            List<Machine> list = new List<Machine>();
            foreach (Machine m in _candidates)
            {
                CheckBox c;
                if (_checks.TryGetValue(m, out c) && c.IsChecked == true) list.Add(m);
            }
            return list;
        }

        private void SetAll(bool on)
        {
            foreach (KeyValuePair<Machine, CheckBox> kv in _checks) kv.Value.IsChecked = on;
        }

        private void LogLine(string text)
        {
            if (_log == null) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            _log.ScrollToEnd();
            Log.Info("[远程安装] " + text);
        }

        private void PostLog(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!IsGone) LogLine(text);
            }));
        }

        private void Beat(string text)
        {
            SetProgressActivity(text);
        }

        private static string Mb(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            if (bytes >= 1024L * 1024L * 1024L) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            return (bytes / 1048576.0).ToString("0.0") + " MB";
        }

        private static string FmtDur(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + " 秒";
            int m = seconds / 60, s = seconds % 60;
            if (m < 60) return m + " 分 " + s.ToString("00") + " 秒";
            return (m / 60) + " 小时 " + (m % 60) + " 分";
        }

        private class InstallerInfo
        {
            public string TypeName = "未知";
            public string SilentArgs = "";
            public bool Known;
        }

        private static InstallerInfo DetectInstaller(string file)
        {
            InstallerInfo info = new InstallerInfo();
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".msi")
            {
                info.TypeName = "Windows Installer (MSI)";
                info.SilentArgs = "/quiet /norestart";
                info.Known = true;
                return info;
            }
            if (ext == ".bat" || ext == ".cmd")
            {
                info.TypeName = "批处理脚本";
                info.Known = true;
                return info;
            }

            string markers = ReadInstallerMarkers(file);
            if (markers.IndexOf("Inno Setup", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.TypeName = "Inno Setup";
                info.SilentArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
                info.Known = true;
            }
            else if (markers.IndexOf("Nullsoft", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.TypeName = "NSIS（Nullsoft）";
                info.SilentArgs = "/S";
                info.Known = true;
            }
            else if (markers.IndexOf("InstallShield", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.TypeName = "InstallShield";
                info.SilentArgs = "/s /v/qn";
                info.Known = true;
            }
            else if (markers.IndexOf("Advanced Installer", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.TypeName = "Advanced Installer";
                info.SilentArgs = "/quiet";
                info.Known = true;
            }
            else if (markers.IndexOf("Wise Installation", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.TypeName = "Wise";
                info.SilentArgs = "/s";
                info.Known = true;
            }
            else if (ext == ".exe")
            {
                info.SilentArgs = "/S";
            }
            return info;
        }

        private static string ReadInstallerMarkers(string file)
        {
            try
            {
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int head = (int)Math.Min(fs.Length, 2 * 1024 * 1024);
                    byte[] buf = new byte[head];
                    int read = fs.Read(buf, 0, head);
                    string s = System.Text.Encoding.ASCII.GetString(buf, 0, read);
                    if (fs.Length > head)
                    {
                        int tail = (int)Math.Min(fs.Length - head, 512 * 1024);
                        fs.Seek(-tail, SeekOrigin.End);
                        byte[] t = new byte[tail];
                        int tr = fs.Read(t, 0, tail);
                        s += System.Text.Encoding.ASCII.GetString(t, 0, tr);
                    }
                    return s;
                }
            }
            catch { return ""; }
        }

        private void SetStatus(StepUi step, string text, string colorKey)
        {
            if (step == null || step.Pill == null) return;
            TextBlock t = step.Pill.Tag as TextBlock;
            // 撤掉旋转指示。t 可能还嵌在 SetStatusRunning 建的 StackPanel 里，
            // 直接 Pill.Child = t 会抛“已是另一个元素的逻辑子元素”——异常发生在 FleetRunner.Finished
            // 里会被静默吞掉，流程链从此卡死，必须先把 t 从旧容器摘出来。
            if (t != null && !ReferenceEquals(step.Pill.Child, t))
            {
                Panel host = t.Parent as Panel;
                if (host != null) host.Children.Remove(t);
                step.Pill.Child = t;
            }
            if (colorKey == Wui.KGreen) Wui.PillSet(step.Pill, text, Wui.KGreen, Wui.KGreenSoft);
            else if (colorKey == Wui.KAmber) Wui.PillSet(step.Pill, text, Wui.KAmber, Wui.KAmberSoft);
            else if (colorKey == Wui.KAccent) Wui.PillSet(step.Pill, text, Wui.KAccent, Wui.KAccentSoft);
            else if (colorKey == Wui.KRed) Wui.PillSet(step.Pill, text, Wui.KRed, Wui.KRedSoft);
            else Wui.PillSet(step.Pill, text, Wui.KTextMut, Wui.KCardSub);
            SetRowBg(step, colorKey);
        }

        /// <summary>阶段行整行软底：颜色跟随状态（图三「安装四步」同款）。</summary>
        private void SetRowBg(StepUi step, string colorKey)
        {
            if (step == null || step.RowCard == null) return;
            string soft = null;
            if (colorKey == Wui.KGreen) soft = Wui.KGreenSoft;
            else if (colorKey == Wui.KAmber) soft = Wui.KAmberSoft;
            else if (colorKey == Wui.KAccent) soft = Wui.KAccentSoft;
            else if (colorKey == Wui.KRed) soft = Wui.KRedSoft;
            if (soft != null) step.RowCard.SetResourceReference(Border.BackgroundProperty, soft);
            else step.RowCard.Background = Brushes.Transparent;
        }

        private StepUi _runningStep;   // 当前执行中的阶段：Pill 显示旋转指示 + 完成/总数
        private int _runDone = -1, _runTotal;
        private string _runLabel = "执行中";   // 顶部胶囊的前缀文字（执行中 / 检测中）

        /// <summary>阶段进入执行态：Pill 变成 [◐旋转][执行中 0/N]。</summary>
        private void SetStatusRunning(StepUi step)
        {
            if (step == null || step.Pill == null) return;
            TextBlock t = step.Pill.Tag as TextBlock;
            if (t == null) return;
            // t 可能还嵌在上一轮旋转指示的 StackPanel 里，先摘出来再挂进新的指示条
            Panel host = t.Parent as Panel;
            if (host != null) host.Children.Remove(t);
            // 先断开 Pill 的直接子元素，否则报“已是另一个元素的逻辑子元素”
            step.Pill.Child = null;
            TextBlock sp = Wui.Spinner(Wui.SizeCap, Wui.KAccent);
            sp.Margin = new Thickness(0, 0, 5, 0);
            StackPanel p = Wui.HStack();
            p.Children.Add(sp);
            p.Children.Add(t);
            step.Pill.Child = p;
            _runningStep = step;
            _runDone = -1;
            _runTotal = 0;
            _runLabel = "执行中";
            if (step.RowCard != null) step.RowCard.SetResourceReference(Border.BackgroundProperty, Wui.KAccentSoft);
            RefreshRunningPill();
        }

        /// <summary>刷新执行中的 Pill 文本（阶段行 + 顶部进度条）。</summary>
        private void RefreshRunningPill()
        {
            bool hasCount = _runDone >= 0 && _runTotal > 0;
            string txt = hasCount ? _runLabel + " " + _runDone + " / " + _runTotal : _runLabel + "…";
            if (_busyPill != null) Wui.PillSet(_busyPill, txt, Wui.KAmber, Wui.KAmberSoft);
            if (_runningStep != null)
            {
                TextBlock t = _runningStep.Pill.Tag as TextBlock;
                if (t != null)
                {
                    t.Text = txt;
                    t.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAccent);
                }
            }
        }

        // ---------------------------------------------------------------- busy
        // 执行不再弹模态等待窗：进度直接显示在阶段行（旋转指示 + 完成/总数）和顶部进度条上。

        private void ShowBusy(string title, string text, int total)
        {
            SetBusyPill(true);
            SetProgressActivity(text);
        }

        private void UpdateBusy(int done, int total, string text)
        {
            if (done >= 0 && total > 0) { _runDone = done; _runTotal = total; }
            if (text != null) SetProgressActivity(text);
            RefreshRunningPill();
        }

        private void CloseBusy()
        {
            SetBusyPill(false);
            _runningStep = null;
        }

        private void SetBusyPill(bool running)
        {
            if (_busyPill == null) return;
            if (running) Wui.PillSet(_busyPill, _runLabel + "…", Wui.KAmber, Wui.KAmberSoft);
            else Wui.PillSet(_busyPill, "空闲", Wui.KTextMut, Wui.KCardSub);
        }

        /// <summary>执行一个批量阶段（非模态）：进度显示在阶段 Pill 上，完成后回调 done 续接下一阶段。</summary>
        private void RunStep(string title, Func<Machine, UwfResult> action, StepUi step, Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            SetStatusRunning(step);
            SetButtons(false);
            LogLine("开始" + title + "：" + targets.Count + " 台。");
            ShowBusy(title, "正在对 " + targets.Count + " 台计算机执行「" + title + "」。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = _settings.Parallel;
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在" + title + "：" + m.Name + "…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                UwfResult r = action(m);
                m.Busy = false;
                if (r.Ok)
                {
                    m.LastAction = title;
                    m.LastError = "";
                    if (m.State != null && m.State.Ok && m.State.UwfPresent)
                    {
                        if (title == "暂停还原") m.State.FilterNext = false;
                        else if (title == "恢复还原") m.State.FilterNext = true;
                    }
                    if (title == "重启" || title == "重启生效") m.State = null;
                }
                else
                {
                    m.LastError = Wui.Short(r.All, 200);
                }
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：" + title + (title == "等待在线" ? " 确认完成" : " 已提交")); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);   // 自动流程未结束时保持输入区锁定（阶段间隙 / 等在线期间不能改选）
                _runningStep = null;
                if (_stopAuto) SetStatus(step, "已取消", Wui.KAmber);
                else SetStatus(step, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine(title + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (title == "暂停还原") LogLine("关闭保护已提交，自动进入下一阶段：重启。");
                if (title == "重启") LogLine("重启命令已提交，自动进入下一阶段：等待机器重新上线（约 1–2 分钟）。");
                if (title == "恢复还原") LogLine("恢复还原已提交。");
                if (title == "重启生效") LogLine("全部完成。学生机已回到全盘保护状态，软件仍在。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = title;
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void CheckOnline(bool quiet)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            if (targets.Count == 0)
            {
                if (!quiet) Wui.Message(_owner, "提示", "请先勾选计算机。");
                return;
            }

            SetStatus(_s3, "检测中…", Wui.KAccent);
            // 自动检查（进页面时）不锁输入区：只是读状态，老师可以边等边勾选；顶部胶囊会显示「检测中…」
            if (!quiet) SetButtons(false);
            _runLabel = quiet ? "检测中" : "执行中";
            LogLine((quiet ? "自动检查" : "检测") + "在线状态：" + targets.Count + " 台。");
            ShowBusy(quiet ? "正在自动检查机器状态" : "正在检测在线状态",
                "正在连接 " + targets.Count + " 台计算机。离线机器每台要等到超时，请等待，不要重复点击。", targets.Count);

            int online = 0, guarded = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = _settings.Parallel;
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在连接 " + m.Name + "，读取 UWF 状态…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteState st = Remote.Query(TargetFor(m), 20000);
                m.State = st;
                m.StatusText = st.Ok ? "正常" : "失败";
                m.LastError = st.Ok ? "" : st.Error;
                m.LastSeen = DateTime.Now;
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.State != null && m.State.Ok)
                {
                    online++;
                    if (m.State.InMaintenance)
                    { if (!quiet) LogLine("  √ " + m.Name + " 在线，UWF 保护已关闭（可以安装）"); }
                    else if (m.State.UwfPresent)
                    {
                        guarded++;
                        if (!quiet)
                        {
                            bool volQueued = m.State.FilterCurrent && !m.State.HasProtectedVolume && m.State.HasProtectedVolumeNext;
                            LogLine(volQueued
                                ? "  ! " + m.Name + " 在线：过滤器开着，但 " + m.State.PendingVolumeText +
                                  " 的磁盘保护还在排队（当前会话未生效）——先再重启一次让保护真的生效"
                                : "  ! " + m.Name + " 在线，但仍在保护 —— 重启没真正生效，先别安装");
                        }
                    }
                    else
                    { if (!quiet) LogLine("  √ " + m.Name + " 在线（这台没有 UWF，安装内容会直接保存）"); }
                }
                else
                {
                    if (!quiet) LogLine("  … " + m.Name + " 还连不上");
                }
            };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                if (!quiet) SetButtons(true);
                _runLabel = "执行中";
                bool ready = online == targets.Count && guarded == 0;
                SetStatus(_s3, guarded > 0 ? "未关保护 " + guarded + " 台"
                                : (online == targets.Count ? "在线 " + online + " / " + targets.Count
                                    : "离线 " + (targets.Count - online) + " 台"),
                          ready ? Wui.KGreen : Wui.KAmber);
                LogLine((quiet ? "自动检查" : "检测") + "结束：在线 " + online + " 台，共 " + targets.Count + " 台" +
                        (guarded > 0 ? "，其中 " + guarded + " 台仍在保护。" : "。"));
                if (guarded > 0)
                    LogLine("注意：这些机器关闭保护没有生效（还在还原）。此时安装会写进 UWF 缓存，缓存写满后重启会黑屏、进不了桌面。");
                else if (online == targets.Count)
                    LogLine("UWF 保护已确认关闭，可以开始安装了。");
                else
                    LogLine("还没上线的机器：开始安装时会自动等待并逐台确认。");
                RefreshStepState();
                CloseBusy();
                if (!quiet && guarded > 0)
                {
                    Wui.Message(_owner, "UWF 保护还没关闭",
                        "有 " + guarded + " 台机器在线，但仍在 UWF 保护状态 —— 说明“关闭保护”还没真正生效（通常是重启没成功，比如有程序阻止了重启）。\r\n\r\n" +
                        "现在安装有风险：安装内容会全部写进 UWF 缓存，缓存写满后机器重启就会黑屏、进不了桌面。\r\n\r\n" +
                        "请先重启这些机器，等它们真的重启后再开始安装。\r\n\r\n" +
                        "另：如果日志里写着“磁盘保护还在排队（当前会话未生效）”，说明过滤器虽然开着、但磁盘保护还没生效——先用重启让它生效（用重启，不要关机再开机），再继续。");
                }
            };
            _runner.Start(targets);
        }

        private void AutoCheckState()
        {
            if (_runner != null && _runner.Running) return;
            CheckOnline(true);
        }

        private void RefreshStepState()
        {
            if (_autoPhase >= 0) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            int total = targets.Count;
            if (total == 0) return;

            int off = 0, queued = 0, on = 0, resumeQueued = 0, unknown = 0;
            foreach (Machine m in targets)
            {
                RemoteState st = m.State;
                if (st == null || !st.Ok) { unknown++; continue; }
                if (!st.UwfPresent) { off++; continue; }
                if (st.ServicingCurrent) { off++; continue; }
                if (!st.FilterCurrent && st.FilterNext) { resumeQueued++; continue; }
                if (!st.FilterCurrent) { off++; continue; }
                if (!st.FilterNext) { queued++; continue; }
                on++;
            }

            if (off == total)
                SetStatus(_s1, "保护已全部关闭", Wui.KGreen);
            else if (off + queued == total && queued > 0)
                SetStatus(_s1, "已排队关闭 " + queued + " 台，待重启", Wui.KAmber);
            else if (off > 0 || queued > 0)
                SetStatus(_s1, "已关闭 " + off + " / 排队 " + queued, Wui.KAmber);
            else if (unknown == total)
                SetStatus(_s1, "未检测", Wui.KTextMut);
            else
                SetStatus(_s1, "等待", Wui.KTextMut);

            if (queued > 0)
                SetStatus(_s2, "需重启生效 " + queued + " 台", Wui.KAmber);
            else if (off == total)
                SetStatus(_s2, "保护已关闭", Wui.KGreen);
            else
                SetStatus(_s2, "等待", Wui.KTextMut);

            if (unknown > 0)
                SetStatus(_s3, "未确认 " + unknown + " 台", Wui.KAmber);
            else if (off == total)
                SetStatus(_s3, "全部在线，保护已关", Wui.KGreen);
            else
                SetStatus(_s3, "等待", Wui.KTextMut);

            bool done = _lastDone == "重启生效";
            if (done)
            {
                SetStatus(_s5, "已恢复保护（完成）", Wui.KGreen);
                SetStatus(_s6, "已重启生效（完成）", Wui.KGreen);
            }
            else
            {
                if (resumeQueued > 0)
                    SetStatus(_s5, "已排队恢复 " + resumeQueued + " 台，等重启", Wui.KAmber);
                else if (off > 0)
                    SetStatus(_s5, "当前未还原 " + off + " 台，装完必须恢复", Wui.KAmber);
                else
                    SetStatus(_s5, "等待", Wui.KTextMut);

                SetStatus(_s6, "等待", Wui.KTextMut);
            }

            LogLine("自动判断进度：保护已关闭 " + off + " 台、排队关闭 " + queued + " 台、仍在保护 " + on +
                    " 台、排队恢复 " + resumeQueued + " 台、未确认 " + unknown + " 台。");
        }

        private string ProtectionBlock(Machine m)
        {
            RemoteState st = Remote.Query(TargetFor(m), 20000);
            m.State = st;
            if (st == null || !st.Ok)
                return "读不到 UWF 状态，已跳过安装" +
                       (st != null && st.Error.Length > 0 ? "（" + Wui.Short(st.Error, 80) + "）" : "。");
            if (!st.UwfPresent) return "";
            if (st.InMaintenance) return "";
            if (st.FilterCurrent && !st.FilterNext)
                return "关闭保护已排队但还没重启生效，已跳过安装。";
            return "仍在 UWF 保护状态（还没关闭保护），已跳过安装。";
        }

        private void DoInstall(Action done)
        {
            if (_modePortable.IsChecked == true) DoPortable(done);
            else DoInstaller(done);
        }

        /// <summary>壁纸模式的第 4 阶段：分发图片并在用户会话里设置桌面壁纸（机器此刻已确认暂停还原）。</summary>
        private void DoWallpaper(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            string file = WallpaperPathProvider != null ? (WallpaperPathProvider() ?? "").Trim() : "";
            if (file.Length == 0 || !File.Exists(file))
            {
                Wui.Message(_owner, "提示", "请先在上方「壁纸来源」里选一张教师机上存在的图片。");
                if (done != null) done();
                return;
            }
            string style = WallpaperStyleKey(CurrentWallpaperStyle());
            string fileName = Path.GetFileName(file);

            SetStatusRunning(_s4);
            SetButtons(false);
            BeginProgress("准备壁纸 " + fileName);
            LogLine("开始分发壁纸：" + fileName + " → " + targets.Count + " 台。");
            ShowBusy("正在分发并设置壁纸",
                "正在处理 " + targets.Count + " 台计算机（" + fileName + "）。复制图片、设置壁纸都要逐台进行，请等待。",
                targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "开始处理 " + m.Name + "：" + fileName + "…");
            };
            _runner.Work = delegate(Machine m)
            {
                Beat("正在检查 " + m.Name + " 的还原状态…（" + fileName + "）");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }

                Beat("正在分发壁纸到 " + m.Name + "…");
                UwfResult r = Remote.SetWallpaper(TargetFor(m), file, style, 150000,
                    delegate { return _runner != null && _runner.Cancelled; });
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                if (!r.Ok) PostLog("  × " + m.Name + "：" + m.LastError);
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：壁纸已设置"); }
                else { bad++; }
            };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("壁纸设置结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "分发壁纸";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        // ------------------------------------------------------------ 快捷方式模式

        private List<string> _scAppsKeys = new List<string>();

        private void BuildShortcutControls(StackPanel host)
        {
            TextBlock desc = Wui.Wrap(Wui.Text(
                "两种来源：① 扫描学生机已装程序和开始菜单，从列表里挑——装了 Python，主程序和 IDLE 这类子工具都能快捷到桌面；② 直接填学生机上的文件或目录完整路径。快捷方式统一写到公共桌面，所有账号可见。",
                Wui.SizeCap, false, Wui.KTextMut));
            desc.LineHeight = 17;
            host.Children.Add(desc);

            StackPanel modeRow = Wui.HStack();
            modeRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _scAppMode = Wui.Radio("从学生机已安装程序选");
            _scAppMode.IsChecked = true;
            _scAppMode.Checked += delegate { SwitchShortcutMode(); };
            _scPathMode = Wui.Radio("填学生机路径");
            _scPathMode.Margin = new Thickness(Wui.Space.Xl, 0, 0, 0);
            _scPathMode.Checked += delegate { SwitchShortcutMode(); };
            modeRow.Children.Add(_scAppMode);
            modeRow.Children.Add(_scPathMode);
            host.Children.Add(modeRow);

            // 已安装程序区：扫描按钮 + 程序下拉 + 快捷方式名称
            _scAppRow = new Grid();
            _scAppRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _scAppRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _scAppRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _scAppRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _scAppRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _scScanBtn = Wui.Button("扫描程序");
            _scScanBtn.Padding = new Thickness(12, 5, 12, 6);
            _scScanBtn.Click += delegate { RunAppsScan(); };
            _scAppRow.Children.Add(_scScanBtn);
            TextBlock appL = Wui.Text("程序", Wui.SizeBody, false, Wui.KText);
            appL.VerticalAlignment = VerticalAlignment.Center;
            appL.Margin = new Thickness(Wui.Space.Md, 0, Wui.Space.Xs, 0);
            Grid.SetColumn(appL, 1);
            _scAppRow.Children.Add(appL);
            _scApp = new Wui.Dropdown();
            _scApp.Items = new string[] { "（还没扫描）" };
            _scApp.Width = 260;
            _scApp.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            _scApp.HorizontalAlignment = HorizontalAlignment.Left;
            _scApp.SelectionChanged += delegate { UpdateShortcutNameFromApp(); };
            Grid.SetColumn(_scApp, 2);
            _scAppRow.Children.Add(_scApp);
            StackPanel nameWrap = Wui.HStack();
            TextBlock nameL = Wui.Text("快捷方式名称", Wui.SizeBody, false, Wui.KText);
            nameL.VerticalAlignment = VerticalAlignment.Center;
            nameWrap.Children.Add(nameL);
            _scName = Wui.Input();
            _scName.Width = 150;
            _scName.Margin = new Thickness(Wui.Space.Xs, 0, 0, 0);
            nameWrap.Children.Add(_scName);
            Grid.SetColumn(nameWrap, 3);
            _scAppRow.Children.Add(nameWrap);
            host.Children.Add(_scAppRow);
            _scScanStatus = Wui.Text("（先勾好机器，再点「扫描程序」）", Wui.SizeTiny, false, Wui.KTextMut);
            _scScanStatus.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            host.Children.Add(_scScanStatus);

            // 路径区：路径 + 名称 + 启动参数
            _scPathRow = new Grid();
            _scPathRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _scPathRow.Visibility = Visibility.Collapsed;
            _scPathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _scPathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid pr1 = new Grid();
            pr1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pr1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pr1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pr1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock pathL = Wui.Text("路径", Wui.SizeBody, false, Wui.KText);
            pathL.VerticalAlignment = VerticalAlignment.Center;
            pathL.Margin = new Thickness(0, 0, Wui.Space.Xs, 0);
            pr1.Children.Add(pathL);
            _scPath = Wui.Input();
            _scPath.Text = @"C:\Program Files\Python313\pythonw.exe";
            Grid.SetColumn(_scPath, 1);
            pr1.Children.Add(_scPath);
            TextBlock argL = Wui.Text("启动参数", Wui.SizeBody, false, Wui.KText);
            argL.VerticalAlignment = VerticalAlignment.Center;
            argL.Margin = new Thickness(Wui.Space.Md, 0, Wui.Space.Xs, 0);
            Grid.SetColumn(argL, 2);
            pr1.Children.Add(argL);
            _scArgs = Wui.Input();
            _scArgs.Width = 140;
            Grid.SetColumn(_scArgs, 3);
            pr1.Children.Add(_scArgs);
            Grid.SetColumn(pr1, 1);
            _scPathRow.Children.Add(pr1);

            Grid pr2 = new Grid();
            pr2.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            pr2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pr2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock nameL2 = Wui.Text("快捷方式名称", Wui.SizeBody, false, Wui.KText);
            nameL2.VerticalAlignment = VerticalAlignment.Center;
            nameL2.Margin = new Thickness(0, 0, Wui.Space.Xs, 0);
            pr2.Children.Add(nameL2);
            _scPathName = Wui.Input();
            _scPathName.Text = "";
            Grid.SetColumn(_scPathName, 1);
            pr2.Children.Add(_scPathName);
            Grid.SetRow(pr2, 1);
            _scPathRow.Children.Add(pr2);
            _scPathRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _scPathRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.Children.Add(_scPathRow);
        }

        private void SwitchShortcutMode()
        {
            if (_scAppRow == null) return;
            bool app = _scAppMode.IsChecked == true;
            _scAppRow.Visibility = app ? Visibility.Visible : Visibility.Collapsed;
            _scScanStatus.Visibility = app ? Visibility.Visible : Visibility.Collapsed;
            _scPathRow.Visibility = app ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateShortcutNameFromApp()
        {
            string n = SelectedAppName();
            if (n.Length > 0 && _scName != null) _scName.Text = n;
        }

        private string SelectedAppName()
        {
            int i = _scApp.SelectedIndex;
            return i >= 0 && i < _scAppsKeys.Count ? _scAppsKeys[i] : "";
        }

        /// <summary>当前模式下的快捷方式名称（两种模式各有一个名称框）。</summary>
        private string ShortcutNameText()
        {
            return _scAppMode != null && _scAppMode.IsChecked == true ? (_scName.Text ?? "") : (_scPathName.Text ?? "");
        }

        /// <summary>扫描勾选机器的可快捷程序：① 卸载注册表（主程序，取 DisplayIcon 里的 exe）；
        /// ② 开始菜单全部 .lnk（IDLE / 命令行这类子工具，注册表里没有）。各机器各存一份，
        /// 创建时用每台机器自己的目标路径与参数。开始菜单条目信息更全（带启动参数），同名时覆盖注册表条目。</summary>
        private void RunAppsScan()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先在上方勾选计算机。"); return; }

            SetButtons(false);
            _scScanBtn.IsEnabled = false;
            LogLine("开始扫描程序（已装程序 + 开始菜单）：" + targets.Count + " 台。");
            ShowBusy("正在扫描程序",
                "正在扫描 " + targets.Count + " 台计算机（卸载注册表 + 开始菜单快捷方式）。每台要起 PowerShell，请等待。",
                targets.Count);
            _scScanStatus.Text = "扫描中…";

            Dictionary<string, Dictionary<Machine, ScSrc>> found =
                new Dictionary<string, Dictionary<Machine, ScSrc>>(StringComparer.OrdinalIgnoreCase);
            int scanFail = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在扫描 " + m.Name + " 的程序…");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteTarget t = TargetFor(m);
                bool anyData = false;

                string err;
                List<Remote.RemoteAppInfo> apps = Remote.ScanInstalledApps(t, 120000, out err);
                if (apps != null && apps.Count > 0) anyData = true;
                if (apps != null)
                {
                    foreach (Remote.RemoteAppInfo a in apps)
                    {
                        if (a == null || a.Name.Length == 0) continue;
                        string exe = ExeFromIcon(a.Icon);
                        if (exe == null) continue;   // 拿不到 exe 主程序的条目做不了快捷方式，不进列表
                        ScSrc s = new ScSrc();
                        s.Target = exe;
                        try { s.WorkDir = Path.GetDirectoryName(exe); } catch { }
                        s.Icon = exe;
                        lock (_scAppsLock) AddScSrc(found, a.Name, m, s, false);
                    }
                }

                string err2;
                List<Remote.RemoteLinkInfo> links = Remote.ScanStartMenuLinks(t, 120000, out err2);
                if (links != null && links.Count > 0) anyData = true;
                // 每台都报出两路扫描各拿到多少条：扫不到 IDLE 这类子工具时，能从日志直接看出是哪一路的问题
                PostLog("  · " + m.Name + "：已装程序 " + (apps == null ? 0 : apps.Count) + " 条，开始菜单 " +
                        (links == null ? 0 : links.Count) + " 条" +
                        (err2.Length > 0 ? "（开始菜单扫描失败：" + Wui.Short(err2, 120) + "）" : "") +
                        (err.Length > 0 && (apps == null || apps.Count == 0) ? "（已装程序扫描失败：" + Wui.Short(err, 120) + "）" : ""));
                if (links != null)
                {
                    foreach (Remote.RemoteLinkInfo l in links)
                    {
                        if (l == null || l.Name.Length == 0) continue;
                        ScSrc s = new ScSrc();
                        s.Target = l.TargetPath;
                        s.Args = l.Args;
                        s.WorkDir = l.WorkDir;
                        if (s.WorkDir.Length == 0) { try { s.WorkDir = Path.GetDirectoryName(l.TargetPath); } catch { } }
                        s.Icon = l.TargetPath;
                        lock (_scAppsLock) AddScSrc(found, l.Name, m, s, true);
                    }
                }

                if (!anyData && (err.Length > 0 || err2.Length > 0))
                {
                    System.Threading.Interlocked.Increment(ref scanFail);
                    PostLog("  × " + m.Name + "：扫描失败（" + Wui.Short(err.Length > 0 ? err : err2, 120) + "）");
                }
            };
            _runner.Completed = delegate(Machine m) { };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                _scScanBtn.IsEnabled = true;
                lock (_scAppsLock)
                {
                    _scApps.Clear();
                    foreach (KeyValuePair<string, Dictionary<Machine, ScSrc>> kv in found)
                        _scApps[kv.Key] = kv.Value;
                    _scAppsKeys = new List<string>(_scApps.Keys);
                    _scAppsKeys.Sort(StringComparer.OrdinalIgnoreCase);
                    string[] items = new string[_scAppsKeys.Count];
                    for (int i = 0; i < _scAppsKeys.Count; i++)
                    {
                        string n = _scAppsKeys[i];
                        items[i] = n + "（" + _scApps[n].Count + " / " + targets.Count + " 台有）";
                    }
                    _scApp.Items = items.Length > 0 ? items : new string[] { "（没有扫到能快捷的程序）" };
                    _scApp.RenderItem = delegate(int idx)
                    {
                        return idx >= 0 && idx < _scAppsKeys.Count ? _scAppsKeys[idx] : "";
                    };
                    if (_scAppsKeys.Count > 0) _scApp.SetIndex(0);
                }
                int total = _scAppsKeys.Count;
                _scScanStatus.Text = total == 0
                    ? "没扫到可快捷的程序。可换用「填学生机路径」模式。"
                    : "扫描完成：去重后 " + total + " 个（主程序 + 开始菜单里的子工具如 IDLE）。选一个，快捷方式名称会自动带出。";
                LogLine("扫描结束：可快捷条目 " + total + " 个" + (scanFail > 0 ? "，" + scanFail + " 台扫描失败" : "") + "。");
                UpdateShortcutNameFromApp();
                CloseBusy();
            };
            _runner.Start(targets);
        }

        /// <summary>往扫描结果里合并一条；overwrite=true 时同名条目被覆盖（开始菜单条目优先）。</summary>
        private static void AddScSrc(Dictionary<string, Dictionary<Machine, ScSrc>> found,
            string name, Machine m, ScSrc s, bool overwrite)
        {
            Dictionary<Machine, ScSrc> per;
            if (!found.TryGetValue(name, out per))
            {
                per = new Dictionary<Machine, ScSrc>();
                found[name] = per;
            }
            if (!per.ContainsKey(m) || overwrite) per[m] = s;
        }

        /// <summary>DisplayIcon → 主程序 exe 路径：剥掉 ,0 图标序号和引号；不是 .exe 返回 null。</summary>
        private static string ExeFromIcon(string icon)
        {
            string s = (icon ?? "").Trim();
            if (s.Length == 0) return null;
            Match m = Regex.Match(s, @",\s*\d+\s*$");
            if (m.Success) s = s.Substring(0, m.Index);
            s = s.Trim().Trim('"').Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && s.Length > 3 && s[1] == ':') return s;
            return null;
        }

        private static string SafeLinkName(string name)
        {
            string s = (name ?? "").Trim();
            foreach (char c in new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) s = s.Replace(c, '_');
            return s.Length == 0 ? "快捷方式" : s;
        }

        private string PrepareShortcutPlan()
        {
            if (_scAppMode.IsChecked == true)
            {
                string name = SelectedAppName();
                if (name.Length == 0)
                {
                    Wui.Message(_owner, "提示", "请先点「扫描程序」，再从列表里选一个。");
                    return null;
                }
                return "程序：" + name + "（每台机器用自己的目标路径与参数）\r\n快捷方式名称：" + SafeLinkName(_scName.Text) + ".lnk";
            }
            string p = (_scPath.Text ?? "").Trim();
            if (p.Length == 0) { Wui.Message(_owner, "提示", "请填写学生机上的完整路径。"); return null; }
            string n2 = (_scPathName.Text ?? "").Trim();
            if (n2.Length == 0)
            {
                n2 = Path.GetFileNameWithoutExtension(p);
                _scPathName.Text = n2;
            }
            string args = (_scArgs.Text ?? "").Trim();
            return "目标：" + p + (args.Length > 0 ? "\r\n启动参数：" + args : "") + "\r\n快捷方式名称：" + SafeLinkName(n2) + ".lnk";
        }

        /// <summary>快捷方式模式的第 4 阶段：把选中的程序/路径快捷到每台机器的公共桌面。</summary>
        private void DoShortcut(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            bool appMode = _scAppMode.IsChecked == true;
            string appName = appMode ? SelectedAppName() : "";
            string fixedPath = appMode ? "" : (_scPath.Text ?? "").Trim();
            string fixedArgs = appMode ? "" : (_scArgs.Text ?? "").Trim();
            string linkName = SafeLinkName(ShortcutNameText());

            if (appMode && appName.Length == 0) { Wui.Message(_owner, "提示", "请先扫描并选择一个程序。"); if (done != null) done(); return; }
            if (!appMode && fixedPath.Length == 0) { Wui.Message(_owner, "提示", "请填写学生机上的完整路径。"); if (done != null) done(); return; }
            if (linkName.Length == 0) { Wui.Message(_owner, "提示", "请填写快捷方式名称。"); if (done != null) done(); return; }

            SetStatusRunning(_s4);
            SetButtons(false);
            BeginProgress("创建快捷方式 " + linkName);
            LogLine("开始创建快捷方式：「" + linkName + "」→ " + targets.Count + " 台的公共桌面。");
            ShowBusy("正在创建快捷方式",
                "正在处理 " + targets.Count + " 台计算机（" + linkName + "）。请等待。",
                targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "开始处理 " + m.Name + "：" + linkName + "…");
            };
            _runner.Work = delegate(Machine m)
            {
                Beat("正在检查 " + m.Name + " 的还原状态…（" + linkName + "）");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }

                RemoteTarget t = TargetFor(m);
                string targetPath, workDir = "", iconPath = "";
                string targetArgs = "";

                if (appMode)
                {
                    ScSrc src = null;
                    lock (_scAppsLock)
                    {
                        Dictionary<Machine, ScSrc> per;
                        if (_scApps.TryGetValue(appName, out per)) per.TryGetValue(m, out src);
                    }
                    if (src == null)
                    {
                        m.LastError = "这台机器上没找到「" + appName + "」（可能没装）";
                        PostLog("  × " + m.Name + "：" + m.LastError);
                        return;
                    }
                    targetPath = src.Target;
                    targetArgs = src.Args;
                    workDir = src.WorkDir;
                    iconPath = src.Icon;
                }
                else
                {
                    targetPath = fixedPath;
                    bool isFile = File.Exists(Remote.UncOf(t, targetPath));
                    bool isDir = !isFile && Directory.Exists(Remote.UncOf(t, targetPath));
                    if (!isFile && !isDir)
                    {
                        m.LastError = "学生机上不存在该路径：" + targetPath;
                        PostLog("  × " + m.Name + "：" + m.LastError);
                        return;
                    }
                    if (isFile && targetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        try { workDir = Path.GetDirectoryName(targetPath); } catch { }
                        iconPath = targetPath;
                    }
                }

                Remote.RemoteShortcut sc = new Remote.RemoteShortcut();
                sc.LinkPath = @"C:\Users\Public\Desktop\" + linkName + ".lnk";
                sc.TargetPath = targetPath;
                sc.Arguments = targetArgs ?? "";
                sc.WorkDir = workDir ?? "";
                sc.IconPath = iconPath ?? "";
                sc.Description = "由 UWFtool 创建";

                Beat("正在创建快捷方式：" + m.Name + "…");
                UwfResult r = Remote.CreateShortcut(t, sc);
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                if (!r.Ok) PostLog("  × " + m.Name + "：" + m.LastError);
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：快捷方式已创建"); }
                else { bad++; }
            };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("快捷方式创建结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "创建快捷方式";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void DoInstaller(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            bool remote = _srcRemote.IsChecked == true;
            string file = (_installer.Text ?? "").Trim();
            if (file.Length == 0)
            {
                Wui.Message(_owner, "提示", remote ? "请填写学生机上的安装包完整路径。" : "请选择一个安装包。");
                if (done != null) done();
                return;
            }
            if (!remote && !File.Exists(file))
            {
                Wui.Message(_owner, "提示", "请选择一个存在的安装包。");
                if (done != null) done();
                return;
            }
            InstallerInfo pkg = DetectInstaller(file);
            string args = "";
            if (_silent.IsChecked == true) args = pkg.SilentArgs;
            string extra = (_extraArgs.Text ?? "").Trim();
            if (extra.Length > 0) args = args.Length > 0 ? args + " " + extra : extra;
            bool wait = _wait.IsChecked == true;
            bool interactive = _interactive.IsChecked == true;
            string deployDir = (_deployDir.Text ?? "").Trim();
            if (deployDir.Length == 0) deployDir = @"C:\Windows\Temp\UWFTeacher\deploy";

            SetStatusRunning(_s4);
            SetButtons(false);
            BeginProgress("准备安装 " + Path.GetFileName(file));
            LogLine("开始" + (remote ? "远程安装" : "分发安装包") + "：" + Path.GetFileName(file) + " → " + targets.Count + " 台。");
            LogLine("安装包类型：" + pkg.TypeName + (args.Length > 0 ? "，静默参数：" + args : "，不加静默参数"));
            if (_silent.IsChecked == true && !pkg.Known)
                LogLine("提示：没能识别这个安装包的类型，暂按 NSIS 习惯用 /S。装不上时：去掉「静默安装」重试，或在「附加参数」里填它认的参数（Inno 系用 /VERYSILENT），或勾「以登录用户运行」。");
            if (!interactive)
                LogLine("提示：输入法、浏览器插件这类“按用户安装”的软件，要勾「以登录用户运行」才装得到学生账号下。");
            ShowBusy("正在分发并安装",
                "正在处理 " + targets.Count + " 台计算机（" + Path.GetFileName(file) + "）。下方会实时显示复制进度和安装耗时，请等待。",
                targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            int parallel = ParallelValue();
            _runner.Parallelism = Math.Max(1, Math.Min(parallel, targets.Count));
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "开始处理 " + m.Name + "：" + Path.GetFileName(file) + "…");
            };
            long pkgSize = 0;
            if (!remote)
            {
                try { pkgSize = new FileInfo(file).Length; } catch { }
                try
                {
                    DriveInfo di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(file)));
                    if (di.DriveType == DriveType.Network)
                        LogLine("提示：安装包放在网络盘（" + di.Name + "）上，复制时会经教师机中转，速度取决于两端网络，大文件请耐心等进度。");
                }
                catch { }
                if (pkgSize > 300L * 1024 * 1024 && parallel > 4)
                    LogLine("安装包较大（" + Mb(pkgSize) + "）且同时台数 " + parallel + "，带宽会被分摊；想更快传完可调小到 2–4 台。");
                else
                    LogLine("本次同时处理 " + _runner.Parallelism + " 台（「同时台数」可在上方软件来源卡调整，最多 8 台）。");
            }

            _runner.Work = delegate(Machine m)
            {
                RemoteTarget t = TargetFor(m);
                string fileName = Path.GetFileName(file);

                Beat("正在检查 " + m.Name + " 的 UWF 状态…（" + fileName + "）");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }

                string remotePath = file;
                if (!remote)
                {
                    long size = pkgSize;
                    PostLog("  · " + m.Name + " 开始复制安装包（" + Mb(size) + "）→ " + deployDir);
                    Beat("正在复制安装包到 " + m.Name + "：" + Mb(size) + "，大文件要几分钟，请等待…");

                    DateTime copyStart = DateTime.Now;
                    string err;
                    remotePath = Remote.PushFileTo(t, file, deployDir, out err,
                        delegate(long doneBytes, long total)
                        {
                            double sec = Math.Max(0.5, (DateTime.Now - copyStart).TotalSeconds);
                            double mbps = doneBytes / 1048576.0 / sec;
                            string percent = total > 0 ? "（" + (doneBytes * 100 / total) + "%）" : "";
                            string left = "";
                            if (total > 0 && mbps > 0.05)
                                left = "，约剩 " + FmtDur((int)((total - doneBytes) / 1048576.0 / mbps));
                            Beat("复制到 " + m.Name + "：" + Mb(doneBytes) + " / " + Mb(total) + percent +
                                 "，" + mbps.ToString("0.0") + " MB/s" + left);
                        });

                    if (remotePath == null)
                    {
                        m.LastError = err;
                        PostLog("  × " + m.Name + " 复制安装包失败：" + err);
                        return;
                    }
                    PostLog("  · " + m.Name + " 安装包已复制完成（" + Mb(size) + "，用时 " +
                            FmtDur((int)(DateTime.Now - copyStart).TotalSeconds) + "）");
                }

                string cmd = BuildInstallCommand(remotePath, file, args);
                string workDir = deployDir;
                if (remote)
                {
                    try { workDir = Path.GetDirectoryName(remotePath); } catch { }
                    if (string.IsNullOrEmpty(workDir)) workDir = @"C:\";
                }

                Func<bool> cancelled = delegate { return _runner != null && _runner.Cancelled; };
                Action<int> beat = delegate(int sec)
                {
                    string hint = sec >= 120
                        ? "（学生机上毫无动静多半是：静默参数不被支持，或是输入法这类要装到用户账号的软件——点取消，去掉「静默安装」或勾「以登录用户运行」重试）"
                        : "";
                    Beat("正在安装 " + m.Name + "：已用 " + FmtDur(sec) + "，最多等 30 分钟…" + hint);
                };

                Beat("正在启动安装程序：" + m.Name + "…");
                DateTime runStart = DateTime.Now;
                UwfResult r;

                if (interactive)
                {
                    string reportId;
                    uint outerPid;
                    string perr;
                    if (!Remote.StartInstallInteractive(t, cmd, workDir, out reportId, out outerPid, out perr))
                    {
                        m.LastError = "启动安装程序失败：" + (string.IsNullOrEmpty(perr) ? "学生机没有返回结果" : perr);
                        PostLog("  × " + m.Name + " " + m.LastError);
                        return;
                    }
                    PostLog("  · " + m.Name + " 安装程序已启动（以登录用户身份，界面会出现在学生机上）：" + fileName);
                    if (!wait)
                    {
                        m.LastError = "";
                        m.LastAction = "安装 " + fileName;
                        PostLog("  · " + m.Name + " 已后台启动，不等待安装结束（安装是否成功请到机器上看）");
                        return;
                    }
                    Beat("正在安装 " + m.Name + "：安装程序已启动，等待结束…");
                    r = Remote.WaitInstall(t, reportId, outerPid, 1800000, beat, cancelled);
                }
                else
                {
                    uint pid;
                    string perr;
                    if (!Remote.StartProcess(t, cmd, out perr, out pid))
                    {
                        m.LastError = "启动安装程序失败：" + (string.IsNullOrEmpty(perr) ? "学生机没有返回进程号" : perr);
                        PostLog("  × " + m.Name + " " + m.LastError);
                        return;
                    }
                    PostLog("  · " + m.Name + " 安装程序已启动（PID " + pid + "）：" + fileName);
                    if (!wait)
                    {
                        m.LastError = "";
                        m.LastAction = "安装 " + fileName;
                        PostLog("  · " + m.Name + " 已后台启动，不等待安装结束（安装是否成功请到机器上看）");
                        return;
                    }
                    Beat("正在安装 " + m.Name + "：安装程序已启动，等待结束…");
                    r = Remote.WaitProcess(t, pid, 1800000, beat, cancelled);
                }

                int runSeconds = (int)(DateTime.Now - runStart).TotalSeconds;
                if (r.ExitCode == -15)
                {
                    m.LastError = "已取消";
                    PostLog("  · " + m.Name + " 已取消（学生机上的安装进程已结束）");
                    return;
                }
                if (r.TimedOut)
                {
                    m.LastError = Wui.Short(r.StdErr, 200);
                    PostLog("  × " + m.Name + " 等待超时（已等 " + FmtDur(runSeconds) + "）：" + m.LastError);
                    return;
                }
                if (r.ExitCode != 0 && r.StdErr.Length > 0 && string.IsNullOrEmpty(r.StdOut))
                {
                    m.LastError = Wui.Short(r.StdErr, 200);
                    PostLog("  × " + m.Name + " 启动方式有问题（用时 " + FmtDur(runSeconds) + "）：" + m.LastError);
                    return;
                }

                string output = (r.StdOut ?? "").Trim();
                if (output.Length > 0)
                {
                    foreach (string line in output.Replace("\r", "").Split('\n'))
                    {
                        string s = line.TrimEnd();
                        if (s.Length > 0) PostLog("      " + Wui.Short(s, 200));
                    }
                }

                if (r.ExitCode != 0)
                {
                    m.LastError = "安装包返回非 0 退出码 " + r.ExitCode + (output.Length > 0 ? "：" + Wui.Short(output, 120) : "") +
                                  "（多数是静默参数不对或缺少运行库）";
                    PostLog("  × " + m.Name + " " + m.LastError + "，用时 " + FmtDur(runSeconds));
                    return;
                }

                m.LastError = "";
                m.LastAction = "安装 " + fileName;
                PostLog("  · " + m.Name + " 安装包正常退出（退出码 0，用时 " + FmtDur(runSeconds) + "）" +
                        (output.Length == 0 ? "（安装包没有输出任何文字）" : ""));
                if (runSeconds < 20)
                    PostLog("    提示：结束得很快，可能只是引导器退出了（真正的安装在子进程里继续）。以学生机上看到的结果为准。");
            };
            _runner.Completed = delegate(Machine m)
            {
                _finishedTargets++;
                UpdateProgress(_finishedTargets, targets.Count, "已处理 " + _finishedTargets + " / " + targets.Count + " 台");
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + " 已" + (wait ? "安装程序退出" : "启动安装")); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                FinishProgress("安装结束：成功 " + ok + " 台，失败 " + bad + " 台");
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("安装结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：处理后再重新点「开始安装」。");
                else LogLine("安装阶段结束，接下来自动恢复还原并重启生效。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "安装";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void DoPortable(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            bool remote = _srcRemote.IsChecked == true;
            string dir = (_portDir.Text ?? "").Trim();
            string exeRel = (_portExe.Text ?? "").Trim().Replace('/', '\\').TrimStart('\\');
            string linkName = (_portLink.Text ?? "").Trim();
            bool desktop = _portDesktop.IsChecked == true;

            if (dir.Length == 0) { Wui.Message(_owner, "提示", remote ? "请填写学生机上的目录完整路径。" : "请选择便携版软件的文件夹。"); if (done != null) done(); return; }
            if (!remote && !Directory.Exists(dir)) { Wui.Message(_owner, "提示", "文件夹不存在：" + dir); if (done != null) done(); return; }
            if (exeRel.Length == 0) { Wui.Message(_owner, "提示", "请填写快捷启动程序（目录内的相对路径，如 MyApp.exe）。"); if (done != null) done(); return; }
            if (desktop && linkName.Length == 0) { Wui.Message(_owner, "提示", "请填写快捷方式名称。"); if (done != null) done(); return; }
            string targetParent = (_portTarget.Text ?? "").Trim();
            if (targetParent.Length == 0) targetParent = @"C:\Program Files";
            // 便携版在学生机上的完整目录：学生机已有目录=填的路径；本机复制=目标父目录\源目录名。
            // 部署成功后记住它，卸载向导直接预填（保证安装/卸载用同一个目录）。
            string srcName = dir.TrimEnd('\\', '/');
            int li = Math.Max(srcName.LastIndexOf('\\'), srcName.LastIndexOf('/'));
            string portFullDir = remote ? dir : targetParent.TrimEnd('\\') + "\\" + (li >= 0 ? srcName.Substring(li + 1) : srcName);

            SetStatusRunning(_s4);
            SetButtons(false);
            BeginProgress("准备部署便携版");
            LogLine("开始部署便携版 → " + targets.Count + " 台。");
            ShowBusy("正在部署便携版", "正在把目录复制到 " + targets.Count + " 台计算机并创建快捷方式，大目录会比较久，请等待。",
                     targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            int parallel = ParallelValue();
            _runner.Parallelism = Math.Max(1, Math.Min(parallel, targets.Count));
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "开始部署到 " + m.Name + "…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteTarget t = TargetFor(m);
                Beat("正在检查 " + m.Name + " 的 UWF 状态…");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }
                string baseDir = dir;
                if (!remote)
                {
                    Beat("正在复制目录到 " + m.Name + "：大目录要几分钟，请等待…");
                    PostLog("  · " + m.Name + " 开始复制目录 " + dir + " → " + targetParent);
                    DateTime copyStart = DateTime.Now;
                    string err;
                    baseDir = Remote.PushDirectory(t, dir, targetParent, out err, delegate(int files, long bytes)
                    {
                        Beat("复制目录到 " + m.Name + "：" + files + " 个文件、" + Mb(bytes) + "…");
                    });
                    if (baseDir == null)
                    {
                        m.LastError = err;
                        PostLog("  × " + m.Name + " 复制目录失败：" + err);
                        return;
                    }
                    PostLog("  · " + m.Name + " 目录已复制完成（用时 " +
                            FmtDur((int)(DateTime.Now - copyStart).TotalSeconds) + "）");
                }
                string exe = baseDir.TrimEnd('\\') + "\\" + exeRel;
                if (desktop)
                {
                    Remote.RemoteShortcut sc = new Remote.RemoteShortcut();
                    sc.LinkPath = @"C:\Users\Public\Desktop\" + linkName + ".lnk";
                    sc.TargetPath = exe;
                    sc.WorkDir = baseDir;
                    sc.Description = linkName;
                    UwfResult r = Remote.CreateShortcut(t, sc);
                    if (!r.Ok)
                    {
                        m.LastError = Wui.Short(r.All, 200);
                        return;
                    }
                }
                m.LastError = "";
                m.LastAction = "部署 " + linkName;
            };
            _runner.Completed = delegate(Machine m)
            {
                _finishedTargets++;
                UpdateProgress(_finishedTargets, targets.Count, "已处理 " + _finishedTargets + " / " + targets.Count + " 台");
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + " 已部署" + (desktop ? "，快捷方式在公共桌面" : "")); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                FinishProgress("部署结束：成功 " + ok + " 台，失败 " + bad + " 台");
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("便携版部署结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：处理后再重新点「开始安装」。");
                else LogLine("部署阶段结束，接下来自动恢复还原并重启生效。");
                if (ok > 0)
                {
                    _settings.PortDir = portFullDir;
                    SettingsStore.Save(_settings);
                }
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "安装";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private string BuildInstallCommand(string remotePath, string localFile, string args)
        {
            if (localFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                return "msiexec.exe /i \"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
            if (localFile.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || localFile.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                return "cmd.exe /c \"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
            return "\"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
        }

        private int ParallelValue()
        {
            int v;
            if (int.TryParse((_parallel.Text ?? "").Trim(), out v))
            {
                if (v < 1) return 1;
                if (v > 8) return 8;
                return v;
            }
            return 4;
        }

        private void BeginProgress(string text)
        {
            _finishedTargets = 0;
            _progressText.Text = text;
        }

        private void SetProgressActivity(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!IsGone) _progressText.Text = text;
            }));
        }

        private void UpdateProgress(int value, int total, string text)
        {
            _progressText.Text = text;
            UpdateBusy(value, total, null);
        }

        private void FinishProgress(string text)
        {
            _progressText.Text = text;
        }

        private void SetButtons(bool enabled)
        {
            if (_startButton != null) _startButton.IsEnabled = enabled;
            // 执行期间整张输入卡变灰：机器勾选、来源设置都不能改
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
            if (_inputCard2 != null) _inputCard2.IsEnabled = enabled;
            if (RunningChanged != null) RunningChanged(enabled);
        }
    }
}
