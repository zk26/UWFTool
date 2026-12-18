using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>
    /// 远程卸载流程面板：先扫描所选机器上已安装的程序（读卸载注册表，不碰 Win32_Product），
    /// 勾选要卸载的程序后走与远程安装一致的流程：关闭保护 → 重启 → 等上线 → 远程卸载 → 恢复还原 → 重启生效。
    /// 支持「已安装程序 / 便携版（目录）」双模式。原来是弹窗向导，现在嵌进「更多功能 / 卸载软件」页。
    /// </summary>
    public class WUninstallWizard : Grid
    {
        private readonly List<Machine> _candidates = new List<Machine>();
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;

        private UniformGrid _machineList;
        private readonly Dictionary<Machine, CheckBox> _checks = new Dictionary<Machine, CheckBox>();
        private TextBox _log;
        private TextBlock _progressText;
        private int _finishedTargets;
        private WinButton _scanButton;
        private TextBlock _scanStatus;
        private TextBlock _selectedAppsLabel;
        private TextBox _filter;
        private StackPanel _appList;
        private CheckBox _silent;
        private TextBox _extraArgs;
        private CheckBox _wait;

        private class AppEntry
        {
            public string Name = "";
            public string Version = "";
            public List<Machine> Machines = new List<Machine>();
            public Dictionary<Machine, Remote.RemoteAppInfo> Infos = new Dictionary<Machine, Remote.RemoteAppInfo>();
        }
        private readonly Dictionary<Machine, List<Remote.RemoteAppInfo>> _scanResults =
            new Dictionary<Machine, List<Remote.RemoteAppInfo>>();
        private readonly List<AppEntry> _appEntries = new List<AppEntry>();
        private readonly object _scanLock = new object();
        private bool _scanned;
        private readonly Dictionary<AppEntry, CheckBox> _appChecks = new Dictionary<AppEntry, CheckBox>();

        private RadioButton _modeInstalled, _modePort;
        private StackPanel _installedOnly;
        private StackPanel _portOnly;
        private TextBox _portDir;

        private StepUi _s1, _s2, _s3, _s4, _s5, _s6;
        private FleetRunner _runner;
        private string _lastDone = "";

        private TextBlock _machineCount;
        private Border _busyPill;
        private WinButton _startButton, _cancelButton;

        /// <summary>自动流程（含等待重启 / 等在线间隙）是否正在执行：主窗用它拦截切页、关窗。</summary>
        public bool IsRunning { get { return _flowRunning || (_runner != null && _runner.Running); } }

        /// <summary>执行中的输入卡（目标机器 / 卸载目标）：变灰禁止修改。</summary>
        private Border _inputCard1, _inputCard2;

        private bool _flowRunning;
        private bool _flowCancel;
        private int _stageBad;
        private bool _onlineReady;
        private int _onlineGuarded;
        private bool _flowPortable;
        private string _flowPortDir = "";

        private StepUi _runningStep;   // 当前执行中的阶段：Pill 显示旋转指示 + 完成/总数
        private int _runDone = -1, _runTotal;
        private string _runLabel = "执行中";   // 顶部胶囊的前缀文字（执行中 / 检测中）

        /// <summary>本轮流程里“本来就已经暂停还原”的机器：不用再关保护，也不用重启。</summary>
        private readonly HashSet<Machine> _alreadyOff = new HashSet<Machine>();
        private readonly object _alreadyOffLock = new object();

        private class StepUi
        {
            public FrameworkElement Row;
            public Border RowCard;      // 整行软底（执行中蓝 / 完成绿），与「安装四步」样式一致
            public Border Pill;
            public TextBlock Detail;
        }

        private bool _gone;
        private bool IsGone { get { return _gone; } }

        private readonly Window _owner;

        /// <summary>整个流程面板的内容（目标机器 / 卸载目标 / 执行阶段 / 进度 / 按钮），嵌进页面用。</summary>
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
                chk.Checked += delegate { UpdateMachineCount(); RefreshStepState(); };
                chk.Unchecked += delegate { UpdateMachineCount(); RefreshStepState(); };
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

        public WUninstallWizard(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory)
        {
            _owner = owner;
            _settings = settings;
            _targetFactory = targetFactory;

            // 嵌在页面里的流程面板：Body 由各卡片纵向排好，直接放进页面的滚动栈
            // （页面外层已有滚动容器，这里不能再包一层 Scroll——嵌套 ScrollViewer 会吞滚轮事件）
            Body = new StackPanel();
            Body.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            Children.Add(Body);

            BuildFlow(Body);
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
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
            StackPanel selBtns = Wui.HStack();
            selBtns.VerticalAlignment = VerticalAlignment.Center;
            WinButton all = Wui.Button("全选");
            all.Padding = new Thickness(10, 4, 10, 5);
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

            // ---------------- 已装程序 / 卸载目标卡
            StackPanel apBody;
            Border apCard = Wui.Card("卸载目标", out apBody, null);
            _inputCard2 = apCard;
            BuildScanControls(apBody);
            body.Children.Add(apCard);

            // ---------------- 执行阶段卡
            StackPanel stBody;
            Border stCard = Wui.Card("执行阶段", out stBody, null);
            _s1 = MakeStage(1, "关还原", "排队关闭学生机的 UWF 保护，重启后才生效；卸完必须恢复还原。");
            _s2 = MakeStage(2, "重启", "让关闭保护生效；重启后机器离线 1–2 分钟。");
            _s3 = MakeStage(3, "等在线", "确认所有机器在线且保护已关闭，才能开始卸载。");
            _s4 = MakeStage(4, "卸载", "还没有扫描：先点「扫描已安装程序」，再勾选要卸载的程序。");
            _s5 = MakeStage(5, "恢复还原", "重新开启 UWF 保护：重启后卸掉的软件不会再回来。");
            _s6 = MakeStage(6, "重启生效", "最后一步：重启让恢复保护生效，全部完成。");
            StepUi[] stages = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = 0; i < stages.Length; i++)
            {
                stages[i].Row.Margin = new Thickness(0, 2, 0, 2);
                stBody.Children.Add(stages[i].Row);
            }
            body.Children.Add(stCard);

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

            // ---------------- 执行日志卡（状态行已挪到页顶横幅，这里只留日志）
            StackPanel lgBody;
            Border lgCard = Wui.Card("执行进度", out lgBody, null);
            _log = Wui.MonoInput(true);
            _log.IsReadOnly = true;
            _log.SetResourceReference(TextBox.BackgroundProperty, Wui.KCardSub);
            _log.SetResourceReference(TextBox.BorderBrushProperty, Wui.KDivider);
            _log.FontSize = Wui.SizeTiny;
            _log.MaxHeight = 120;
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
            _progressText0(foot);
            _cancelButton = Wui.Button("取消");
            _cancelButton.Padding = new Thickness(16, 7, 16, 8);
            _cancelButton.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _cancelButton.Click += delegate
            {
                if (!_flowRunning) { LogLine("当前没有正在执行的任务。"); return; }
                _flowCancel = true;
                if (_runner != null && _runner.Running) _runner.Cancel();
            };
            Grid.SetColumn(_cancelButton, 1);
            foot.Children.Add(_cancelButton);
            _startButton = Wui.PrimaryButton("开始卸载");
            _startButton.Padding = new Thickness(20, 8, 20, 9);
            _startButton.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _startButton.Click += delegate { StartFlow(); };
            Grid.SetColumn(_startButton, 2);
            foot.Children.Add(_startButton);
            body.Children.Add(foot);
            // 底部按钮显式居中
            _cancelButton.VerticalAlignment = VerticalAlignment.Center;
            _startButton.VerticalAlignment = VerticalAlignment.Center;

            LogLine("向导已就绪，共 " + _candidates.Count + " 台计算机。先点“扫描已安装程序”。");
            SetStatus(_s1, "未开始", Wui.KTextMut);
            SetStatus(_s2, "未开始", Wui.KTextMut);
            SetStatus(_s3, "未开始", Wui.KTextMut);
            SetStatus(_s4, "待扫描", Wui.KTextMut);
            SetStatus(_s5, "未开始", Wui.KTextMut);
            SetStatus(_s6, "未开始", Wui.KTextMut);
            UpdateMachineCount();

            Loaded += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { AutoCheckState(); }), DispatcherPriority.ApplicationIdle);
            };
        }

        private void _progressText0(Grid foot)
        {
            TextBlock tip = Wui.Text("执行中点「取消」会在当前阶段结束后停止。", Wui.SizeTiny, false, Wui.KTextMut2);
            tip.TextTrimming = TextTrimming.CharacterEllipsis;
            tip.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(tip);
        }

        private StepUi MakeStage(int number, string name, string detail)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 2, 0, 2);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock n = Wui.Text(number + "  " + name, Wui.SizeBody, true, Wui.KText);
            n.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(n);
            Border pill = Wui.Pill("等待", Wui.KTextMut, Wui.KCardSub);
            pill.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(pill, 1);
            g.Children.Add(pill);
            TextBlock st = Wui.Wrap(Wui.Text(detail, Wui.SizeTiny, false, Wui.KTextMut2));
            st.LineHeight = 15;
            st.VerticalAlignment = VerticalAlignment.Center;
            st.Margin = new Thickness(Wui.Space.Xl, 0, 0, 0);
            Grid.SetColumn(st, 2);
            g.Children.Add(st);
            StepUi ui = new StepUi();
            // 整行包一层圆角软底：执行中蓝底、完成绿底（对齐本机安装页「安装四步」样式）
            Border rowCard = new Border();
            rowCard.CornerRadius = new CornerRadius(Wui.Radius.Control);
            rowCard.Padding = new Thickness(Wui.Space.Md, 4, Wui.Space.Md, 4);
            rowCard.Child = g;
            ui.RowCard = rowCard;
            ui.Row = rowCard;
            ui.Pill = pill;
            ui.Detail = st;
            return ui;
        }

        // ---------------------------------------------------------------- 卸载目标卡

        private void BuildScanControls(StackPanel host)
        {
            // 模式单选行
            StackPanel modeRow = Wui.HStack();
            modeRow.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            _modeInstalled = Wui.Radio("已安装程序");
            _modeInstalled.IsChecked = true;
            _modePort = Wui.Radio("便携版（目录）");
            _modePort.Margin = new Thickness(Wui.Space.Xl, 0, 0, 0);
            modeRow.Children.Add(_modeInstalled);
            modeRow.Children.Add(_modePort);
            host.Children.Add(modeRow);
            _modeInstalled.Checked += delegate { ApplyUninstallMode(); };
            _modePort.Checked += delegate { ApplyUninstallMode(); };

            // 已安装程序模式专属区
            _installedOnly = Wui.VStack();
            Grid scanRow = new Grid();
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _scanButton = Wui.PrimaryButton("扫描已安装程序");
            _scanButton.Padding = new Thickness(14, 6, 14, 7);
            scanRow.Children.Add(_scanButton);
            _scanButton.Click += delegate { DoScan(); };
            _scanStatus = Wui.Text("未扫描", Wui.SizeCap, false, Wui.KTextMut);
            _scanStatus.VerticalAlignment = VerticalAlignment.Center;
            _scanStatus.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(_scanStatus, 1);
            scanRow.Children.Add(_scanStatus);
            _selectedAppsLabel = Wui.Text("已选 0 个程序", Wui.SizeCap, false, Wui.KAccent);
            _selectedAppsLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_selectedAppsLabel, 3);
            scanRow.Children.Add(_selectedAppsLabel);
            _installedOnly.Children.Add(scanRow);

            Grid filterRow = new Grid();
            filterRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock fl = Wui.Text("筛选", Wui.SizeCap, false, Wui.KTextMut);
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            filterRow.Children.Add(fl);
            _filter = Wui.Input();
            _filter.Width = 220;
            _filter.TextChanged += delegate { RebuildAppList(); };
            Grid.SetColumn(_filter, 1);
            filterRow.Children.Add(_filter);
            WinButton allApps = Wui.Button("全选");
            allApps.Padding = new Thickness(10, 4, 10, 5);
            allApps.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            allApps.Click += delegate { SetAllApps(true); };
            Grid.SetColumn(allApps, 2);
            filterRow.Children.Add(allApps);
            WinButton noneApps = Wui.Button("全不选");
            noneApps.Padding = new Thickness(10, 4, 10, 5);
            noneApps.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            noneApps.Click += delegate { SetAllApps(false); };
            Grid.SetColumn(noneApps, 3);
            filterRow.Children.Add(noneApps);
            _installedOnly.Children.Add(filterRow);

            // 程序列表（表头 + 可滚动行）
            Grid appHead = new Grid();
            appHead.Margin = new Thickness(Wui.Space.Md, Wui.Space.Md, Wui.Space.Md, Wui.Space.Xs);
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            appHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            string[] heads = { "", "程序名", "版本", "装在几台", "卸载方式" };
            for (int i = 1; i < heads.Length; i++)
            {
                TextBlock h = Wui.Text(heads[i], Wui.SizeTiny, true, Wui.KTextMut);
                Grid.SetColumn(h, i);
                appHead.Children.Add(h);
            }
            _installedOnly.Children.Add(appHead);

            ScrollViewer sv = new ScrollViewer();
            sv.MaxHeight = 160;
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _appList = Wui.VStack();
            Border listCard = Wui.PanelCard(_appList);
            listCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            sv.Content = listCard;
            _installedOnly.Children.Add(sv);

            // 卸载选项一行
            StackPanel optRow = Wui.HStack();
            optRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _silent = Wui.Check("静默卸载");
            _silent.IsChecked = true;
            _wait = Wui.Check("等待卸载完成");
            _wait.IsChecked = true;
            _wait.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            TextBlock eal = Wui.Text("附加参数（可选）", Wui.SizeCap, false, Wui.KTextMut);
            eal.Margin = new Thickness(Wui.Space.Xl, 0, Wui.Space.Sm, 0);
            eal.VerticalAlignment = VerticalAlignment.Center;
            _extraArgs = Wui.Input();
            _extraArgs.Width = 150;
            TextBlock hint = Wui.Text("识别不出类型时补，NSIS 系常用 /S", Wui.SizeTiny, false, Wui.KTextMut2);
            hint.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            optRow.Children.Add(_silent);
            optRow.Children.Add(_wait);
            optRow.Children.Add(eal);
            optRow.Children.Add(_extraArgs);
            optRow.Children.Add(hint);
            _installedOnly.Children.Add(optRow);
            host.Children.Add(_installedOnly);

            // 便携版（目录）模式：目录输入行 + 不可恢复说明
            _portOnly = Wui.VStack();
            _portOnly.Visibility = Visibility.Collapsed;
            Grid portRow = new Grid();
            portRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            portRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock pl = Wui.Text("学生机目录", Wui.SizeBody, false, Wui.KText);
            pl.VerticalAlignment = VerticalAlignment.Center;
            pl.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            portRow.Children.Add(pl);
            _portDir = Wui.Input();
            // 预填上次成功部署/卸载的便携版目录（安装向导成功后记住），减少手填出错
            if (_settings.PortDir.Length > 0) _portDir.Text = _settings.PortDir;
            Grid.SetColumn(_portDir, 1);
            portRow.Children.Add(_portDir);
            _portOnly.Children.Add(portRow);

            TextBlock portHint = Wui.Wrap(Wui.Text(
                "重要：所有选中主机的便携版目录必须完全相同（含盘符与路径分隔符），目录不一致的主机会删不到或删错位置；执行将删除整个目录，不可恢复。",
                Wui.SizeCap, true, Wui.KAmber));
            portHint.LineHeight = 17;
            portHint.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _portOnly.Children.Add(portHint);
            host.Children.Add(_portOnly);

            ApplyUninstallMode();
        }

        private void ApplyUninstallMode()
        {
            bool portable = _modePort != null && _modePort.IsChecked == true;
            if (_installedOnly != null) _installedOnly.Visibility = portable ? Visibility.Collapsed : Visibility.Visible;
            if (_portOnly != null) _portOnly.Visibility = portable ? Visibility.Visible : Visibility.Collapsed;
            if (_s4 != null)
            {
                if (portable) SetStatus(_s4, "待执行", Wui.KTextMut);
                else if (!_scanned) SetStatus(_s4, "待扫描", Wui.KTextMut);
            }
        }

        private static bool LooksLikeAbsolutePath(string dir)
        {
            if (dir.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            if (dir.Length < 3) return false;
            if (!char.IsLetter(dir[0]) || dir[1] != ':') return false;
            return dir[2] == '\\' || dir[2] == '/';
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

        private List<AppEntry> SelectedApps()
        {
            List<AppEntry> list = new List<AppEntry>();
            foreach (KeyValuePair<AppEntry, CheckBox> kv in _appChecks)
            {
                if (kv.Value.IsChecked == true && kv.Value.Visibility == Visibility.Visible) list.Add(kv.Key);
            }
            return list;
        }

        private void LogLine(string text)
        {
            if (_log == null) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            _log.ScrollToEnd();
            Log.Info("[远程卸载] " + text);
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

        private static string FmtDur(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + " 秒";
            int m = seconds / 60, s = seconds % 60;
            if (m < 60) return m + " 分 " + s.ToString("00") + " 秒";
            return (m / 60) + " 小时 " + (m % 60) + " 分";
        }

        private void SetStatus(StepUi step, string text, string colorKey)
        {
            if (step == null) return;
            if (step.Detail != null)
            {
                step.Detail.Text = text;
                step.Detail.SetResourceReference(TextBlock.ForegroundProperty, colorKey == Wui.KTextMut ? Wui.KTextMut2 : colorKey);
            }
            if (step.Pill != null)
            {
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
                string pillText;
                if (colorKey == Wui.KAccent) pillText = "执行中";
                else if (colorKey == Wui.KGreen) pillText = "完成";
                else if (colorKey == Wui.KTextMut) pillText = "等待";
                else pillText = "失败";
                string fg = colorKey == Wui.KTextMut ? Wui.KTextMut : colorKey;
                string bg = colorKey == Wui.KAccent ? Wui.KAccentSoft
                          : colorKey == Wui.KGreen ? Wui.KGreenSoft
                          : colorKey == Wui.KTextMut ? Wui.KCardSub
                          : Wui.KRedSoft;
                if (colorKey == Wui.KAmber) { fg = Wui.KAmber; bg = Wui.KAmberSoft; pillText = "失败"; }
                Wui.PillSet(step.Pill, pillText, fg, bg);
            }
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

        private void SetDetailOnly(StepUi step, string text, string colorKey)
        {
            if (step == null || step.Detail == null) return;
            step.Detail.Text = text;
            step.Detail.SetResourceReference(TextBlock.ForegroundProperty, colorKey == Wui.KTextMut ? Wui.KTextMut2 : colorKey);
        }

        /// <summary>阶段进入执行态：Pill 变成 [◐旋转][执行中 d / t]，明细行显示提示文字。</summary>
        private void SetStatusRunning(StepUi step, string detailText)
        {
            if (step != null && step.Pill != null)
            {
                TextBlock t = step.Pill.Tag as TextBlock;
                if (t != null)
                {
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
                }
                _runningStep = step;
                _runDone = -1;
                _runTotal = 0;
                _runLabel = "执行中";
                if (step.RowCard != null) step.RowCard.SetResourceReference(Border.BackgroundProperty, Wui.KAccentSoft);
                RefreshRunningPill();
            }
            if (step != null && step.Detail != null && detailText != null) SetDetailOnly(step, detailText, Wui.KAccent);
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

        // ---------------------------------------------------------------- 自动流程

        private void StartFlow()
        {
            if (_flowRunning) return;
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            bool portable = _modePort.IsChecked == true;
            string portDir = "";
            List<AppEntry> chosen;
            if (portable)
            {
                portDir = (_portDir.Text ?? "").Trim().TrimEnd('\\', '/');
                if (portDir.Length == 0)
                {
                    Wui.Message(_owner, "提示", "请填写学生机上的便携版目录完整路径（如 D:\\绿色软件\\XXX）。");
                    return;
                }
                if (!LooksLikeAbsolutePath(portDir))
                {
                    Wui.Message(_owner, "提示", "目录必须填写学生机上的完整绝对路径：含盘符（如 D:\\绿色软件\\XXX）或以 \\\\ 开头的 UNC 路径。");
                    return;
                }
                if (!ConfirmPortableFlow(targets, portDir)) return;
            }
            else
            {
                chosen = SelectedApps();
                if (!_scanned || chosen.Count == 0) { Wui.Message(_owner, "提示", "请先扫描并勾选要卸载的程序。"); return; }
                if (!ConfirmFlow(targets, chosen)) return;
            }

            _flowRunning = true;
            _flowCancel = false;
            _flowPortable = portable;
            _flowPortDir = portDir;
            lock (_alreadyOffLock) _alreadyOff.Clear();
            SetButtons(false);
            ResetStages();

            // 异步流程链：每个阶段跑完在回调里判断成败，再续接下一阶段（不再用模态弹窗阻塞）
            Stage1();
        }

        private void Stage1()
        {
            RunStep("暂停还原", delegate(Machine m) { return EnsureProtectionOff(m); }, _s1, delegate
            {
                if (!StagePassed(_s1, "暂停还原")) { EndFlow(); return; }
                Stage2();
            });
        }

        private void Stage2()
        {
            RunStep("重启", delegate(Machine m) { return RestartUnlessAlreadyOff(m); }, _s2, delegate
            {
                if (!StagePassed(_s2, "重启")) { EndFlow(); return; }
                WaitOnlineStage(delegate(bool onlineOk)
                {
                    if (!onlineOk) { EndFlow(); return; }
                    Stage4();
                });
            });
        }

        private void Stage4()
        {
            if (_flowPortable)
            {
                DoPortableUninstall(FlowTargets(), _flowPortDir, delegate
                {
                    if (!StagePassed(_s4, "删除便携版目录")) { EndFlow(); return; }
                    Stage5();
                });
            }
            else
            {
                DoUninstall(delegate
                {
                    if (!StagePassed(_s4, "远程卸载")) { EndFlow(); return; }
                    Stage5();
                });
            }
        }

        private void Stage5()
        {
            RunStep("恢复还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "enable", m.State); }, _s5, delegate
            {
                if (!StagePassed(_s5, "恢复还原")) { EndFlow(); return; }

                // 恢复还原已排队：问老师现在就重启还是先保持关闭继续干别的活
                if (!AskRestartNow()) { DeferRestart(); return; }

                RunStep("重启生效", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s6, delegate
                {
                    if (!StagePassed(_s6, "重启生效")) { EndFlow(); return; }
                    EndFlow();
                });
            });
        }

        private List<Machine> FlowTargets()
        {
            List<Machine> targets = Checked();
            return targets.Count > 0 ? targets : _candidates;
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
            SetStatus(_s6, "已跳过（稍后重启生效）", Wui.KAmber);
            LogLine("已选择「一会重启」：恢复还原已排队，改动不会丢；期间可继续其他批量操作（会自动跳过关保护）。" +
                    "全部做完后到「机房总览」点「重启」统一生效。");
            EndFlow();
            Wui.Message(_owner, "流程完成（未重启）",
                "恢复还原已排队，还没重启生效。\r\n" +
                "可继续其他批量操作（自动跳过关保护和重启）；全部做完后到「机房总览」点「重启」统一生效。\r\n" +
                "注意：不重启期间，学生机上的改动会永久保存。");
        }

        /// <summary>
        /// 阶段 1 关闭保护：本来就没在保护的机器（已暂停还原 / 维修模式）不用再关一次，
        /// 也不用重启，直接进第 3 阶段等待在线。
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

        /// <summary>“什么都没做但算成功”的结果：ExitCode 默认 0，流程按成功统计。</summary>
        private static UwfResult SkipResult(string note)
        {
            UwfResult r = new UwfResult();
            r.Command = note;
            r.StdOut = note;
            return r;
        }

        private void ResetStages()
        {
            SetStatus(_s1, "未开始", Wui.KTextMut);
            SetStatus(_s2, "未开始", Wui.KTextMut);
            SetStatus(_s3, "未开始", Wui.KTextMut);
            SetStatus(_s4, _modePort.IsChecked == true ? "待执行" : (_scanned ? "待执行" : "待扫描"), Wui.KTextMut);
            SetStatus(_s5, "未开始", Wui.KTextMut);
            SetStatus(_s6, "未开始", Wui.KTextMut);
        }

        private bool StagePassed(StepUi step, string title)
        {
            if (IsGone) return false;
            if (HandleBusyCancelled(title, step)) return false;
            if (_flowCancel)
            {
                SetStatus(step, "已取消", Wui.KAmber);
                LogLine("已取消：自动流程在「" + title + "」之后停止。");
                return false;
            }
            if (_stageBad > 0)
            {
                Wui.Message(_owner, "流程已停止",
                    "「" + title + "」阶段有 " + _stageBad + " 台失败，自动流程已停止。\r\n\r\n" +
                    "详情见日志；处理后可以重新点「开始卸载」。");
                return false;
            }
            return true;
        }

        private void WaitOnlineStage(Action<bool> done)
        {
            WaitOnlineAttempt(1, done);
        }

        private void WaitOnlineAttempt(int attempt, Action<bool> done)
        {
            _onlineReady = false;
            _onlineGuarded = 0;
            CheckOnline(false, delegate
            {
                if (IsGone) { done(false); return; }
                if (_flowCancel) { SetStatus(_s3, "已取消", Wui.KAmber); done(false); return; }
                if (_onlineReady) { done(true); return; }
                if (_onlineGuarded > 0)
                {
                    SetStatus(_s3, "仍有 " + _onlineGuarded + " 台在保护，已停止", Wui.KAmber);
                    done(false);
                    return;
                }
                if (attempt == 20)
                {
                    SetStatus(_s3, "等待超时，已停止", Wui.KAmber);
                    Wui.Message(_owner, "等在线超时",
                        "等待机器上线超时：多轮检测后仍未全部在线，自动流程已停止。\r\n\r\n" +
                        "请确认这些机器已开机、网络可达后，重新点「开始卸载」。");
                    done(false);
                    return;
                }
                SetStatus(_s3, "还有机器未上线，20 秒后自动重试（第 " + attempt + " / 20 次）", Wui.KAccent);
                SleepCancellable(20, delegate
                {
                    if (_flowCancel || IsGone)
                    {
                        if (!IsGone) SetStatus(_s3, "已取消", Wui.KAmber);
                        done(false);
                        return;
                    }
                    WaitOnlineAttempt(attempt + 1, done);
                });
            });
        }

        /// <summary>流程阶段之间的可取消等待：DispatcherTimer 每 0.5 秒检查一次取消标记，到点回调（不阻塞界面）。</summary>
        private void SleepCancellable(int seconds, Action done)
        {
            int ticks = Math.Max(1, seconds * 2);
            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(500);
            timer.Tick += delegate
            {
                ticks--;
                if (ticks <= 0 || _flowCancel || IsGone)
                {
                    timer.Stop();
                    if (done != null) done();
                }
            };
            timer.Start();
        }

        private void EndFlow()
        {
            _flowRunning = false;
            _flowCancel = false;
            SetButtons(true);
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

        // ---------------------------------------------------------------- 扫描

        private void DoScan()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            SetButtons(false);
            _scanStatus.Text = "扫描中…";
            LogLine("开始扫描已安装程序：" + targets.Count + " 台。");
            ShowBusy("扫描已安装程序", "正在读取 " + targets.Count + " 台计算机的已安装程序（读卸载注册表，约几秒一台），请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = _settings.Parallel;
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在扫描 " + m.Name + " 的已安装程序…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                string err;
                List<Remote.RemoteAppInfo> apps = Remote.ScanInstalledApps(TargetFor(m), 120000, out err);
                lock (_scanLock)
                {
                    _scanResults[m] = apps;
                }
                m.LastError = (apps.Count == 0 && err.Length > 0) ? err : "";
                if (m.LastError.Length == 0)
                {
                    m.LastAction = "扫描程序";
                    m.LastSeen = DateTime.Now;
                }
            };
            _runner.Completed = delegate(Machine m)
            {
                _finishedTargets++;
                UpdateBusy(_finishedTargets, targets.Count, null);
                List<Remote.RemoteAppInfo> got;
                _scanResults.TryGetValue(m, out got);
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：扫到 " + (got != null ? got.Count : 0) + " 个程序"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                _scanStatus.Text = bad > 0 ? "完成（失败 " + bad + " 台）" : "完成";
                AggregateApps();
                RebuildAppList();
                LogLine("扫描结束：成功 " + ok + " 台，失败 " + bad + " 台，合计 " + _appEntries.Count + " 个不同程序。" +
                        "请勾选要卸载的程序，然后点底部「开始卸载」。");
                if (bad > 0) LogLine("失败的机器读不到卸载注册表：多为账号 / 权限 / 网络问题，可先到总览页做“连接体检”。");
                CloseBusy();
            };
            _runner.Start(targets);
        }

        private void AggregateApps()
        {
            _appEntries.Clear();
            Dictionary<string, AppEntry> byName = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            lock (_scanLock)
            {
                foreach (Machine m in _candidates)
                {
                    List<Remote.RemoteAppInfo> apps;
                    if (!_scanResults.TryGetValue(m, out apps) || apps == null) continue;
                    foreach (Remote.RemoteAppInfo a in apps)
                    {
                        if (a.Name.Length == 0) continue;
                        AppEntry e;
                        if (!byName.TryGetValue(a.Name, out e))
                        {
                            e = new AppEntry();
                            e.Name = a.Name;
                            e.Version = a.Version;
                            byName[a.Name] = e;
                            _appEntries.Add(e);
                        }
                        if (e.Version.Length == 0 && a.Version.Length > 0) e.Version = a.Version;
                        e.Machines.Add(m);
                        e.Infos[m] = a;
                    }
                }
            }
            _appEntries.Sort(delegate(AppEntry x, AppEntry y)
            {
                return string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            _scanned = _appEntries.Count > 0;
        }

        /// <summary>按筛选词重建程序列表，保留已勾选状态。</summary>
        private void RebuildAppList()
        {
            if (_appList == null) return;
            HashSet<string> checkedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AppEntry e in SelectedApps()) checkedNames.Add(e.Name);
            _appChecks.Clear();
            _appList.Children.Clear();

            string kw = (_filter.Text ?? "").Trim();
            foreach (AppEntry e in _appEntries)
            {
                if (kw.Length > 0 && e.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                CheckBox chk = Wui.Check("");
                chk.IsChecked = checkedNames.Contains(e.Name);
                chk.VerticalAlignment = VerticalAlignment.Center;
                chk.Checked += delegate { UpdateSelectedAppsLabel(); };
                chk.Unchecked += delegate { UpdateSelectedAppsLabel(); };
                _appChecks[e] = chk;

                Grid row = new Grid();
                row.Margin = new Thickness(0, 1, 0, 1);
                // 整行可点：点程序名、点行内空白都能勾选/取消
                row.Background = Brushes.Transparent;
                row.Cursor = System.Windows.Input.Cursors.Hand;
                row.MouseLeftButtonDown += delegate { chk.IsChecked = chk.IsChecked != true; };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                chk.Margin = new Thickness(0, 0, 4, 0);
                row.Children.Add(chk);
                TextBlock name = Wui.Text(e.Name, Wui.SizeBody, false, Wui.KText);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                TextBlock ver = Wui.Text(e.Version.Length > 0 ? e.Version : "—", Wui.SizeTiny, false, Wui.KTextMut);
                ver.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(ver, 2);
                row.Children.Add(ver);
                TextBlock cnt = Wui.Text(e.Machines.Count + " 台", Wui.SizeTiny, false, Wui.KTextMut);
                cnt.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(cnt, 3);
                row.Children.Add(cnt);
                Remote.RemoteAppInfo first = null;
                foreach (Remote.RemoteAppInfo v in e.Infos.Values) { first = v; break; }
                TextBlock how = Wui.Text(DescribeUninstall(first), Wui.SizeTiny, false, Wui.KTextMut);
                how.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(how, 4);
                row.Children.Add(how);
                _appList.Children.Add(row);
            }
            UpdateSelectedAppsLabel();
        }

        private static string DescribeUninstall(Remote.RemoteAppInfo info)
        {
            if (info == null) return "—";
            if (info.WindowsInstaller) return "MSI";
            if (System.Text.RegularExpressions.Regex.IsMatch(info.UninstallString ?? "", @"unins\d{3,}\.exe", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return "Inno";
            if (info.QuietUninstallString.Length > 0) return "自带静默";
            if (info.UninstallString.Length > 0) return "常规";
            return "无命令";
        }

        private void SetAllApps(bool on)
        {
            foreach (KeyValuePair<AppEntry, CheckBox> kv in _appChecks)
            {
                if (kv.Value.Visibility == Visibility.Visible) kv.Value.IsChecked = on;
            }
        }

        private void UpdateSelectedAppsLabel()
        {
            _selectedAppsLabel.Text = "已选 " + SelectedApps().Count + " 个程序";
        }

        // ---------------------------------------------------------------- busy
        // 执行不再弹模态等待窗：进度直接显示在阶段行（旋转指示 + 完成/总数）和顶部进度条上。

        private void ShowBusy(string title, string text, int total)
        {
            SetBusyPill(true);
            if (text != null) SetProgressActivity(text);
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

        private bool HandleBusyCancelled(string what, StepUi step)
        {
            if (_runner == null || !_runner.Running) return false;
            SetButtons(true);
            if (step != null) SetStatus(step, "已取消（收尾中）", Wui.KAmber);
            LogLine("已请求取消「" + what + "」，正在结束已经发出的操作；界面已解锁。");
            return true;
        }

        // ---------------------------------------------------------------- steps

        private void RunStep(string title, Func<Machine, UwfResult> action, StepUi step, Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            SetStatusRunning(step, null);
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
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：" + title + " 已提交"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total)
            {
                UpdateBusy(doneCount, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(!_flowRunning);   // 自动流程未结束时保持输入区锁定
                _stageBad = bad;
                SetStatus(step, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine(title + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (title == "暂停还原") LogLine("下一步：自动重启所选机器，让关闭保护生效。");
                if (title == "重启") LogLine("重启命令已提交。自动流程会等 1–2 分钟机器上线，并确认“保护已关闭”后才开始卸载。");
                if (title == "恢复还原") LogLine("下一步：自动重启生效，让保护重新开启。");
                if (title == "重启生效") LogLine("全部完成。学生机已回到全盘保护状态。");
                _lastDone = title;
                RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void CheckOnline(bool quiet, Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            if (targets.Count == 0)
            {
                if (!quiet) Wui.Message(_owner, "提示", "请先勾选计算机。");
                if (done != null) done();
                return;
            }

            if (quiet) SetDetailOnly(_s3, "检测中…", Wui.KAccent);
            else SetStatus(_s3, "检测中…", Wui.KAccent);
            // 自动检查（进页面时）不锁输入区：只是读状态，老师可以边等边勾选；顶部胶囊会显示「检测中…」
            // 流程执行中（等在线阶段）：保持锁定，老师不能中途改选目标或程序
            if (!quiet) SetButtons(!_flowRunning);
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
                    { if (!quiet) LogLine("  √ " + m.Name + " 在线，UWF 保护已关闭（可以卸载）"); }
                    else if (m.State.UwfPresent)
                    {
                        guarded++;
                        if (!quiet) LogLine("  ! " + m.Name + " 在线，但仍在保护 —— 重启没真正生效，先别卸载");
                    }
                    else
                    { if (!quiet) LogLine("  √ " + m.Name + " 在线（这台没有 UWF，直接卸载即可）"); }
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
                if (!quiet) SetButtons(!_flowRunning);
                _runLabel = "执行中";
                bool ready = online == targets.Count && guarded == 0;
                _onlineReady = ready;
                _onlineGuarded = guarded;
                string checkText = "在线 " + online + " / " + targets.Count + (guarded > 0 ? " · 未关保护 " + guarded : "");
                if (quiet) SetDetailOnly(_s3, checkText, ready ? Wui.KGreen : Wui.KAmber);
                else SetStatus(_s3, checkText, ready ? Wui.KGreen : Wui.KAmber);
                LogLine((quiet ? "自动检查" : "检测") + "结束：在线 " + online + " 台，共 " + targets.Count + " 台" +
                        (guarded > 0 ? "，其中 " + guarded + " 台仍在保护。" : "。"));
                if (guarded > 0)
                    LogLine("注意：这些机器关闭保护没有生效（还在还原）。此时卸载会在重启后“复活”，等于白卸。");
                else if (online == targets.Count)
                    LogLine("UWF 保护已确认关闭，可以开始卸载了。");
                else
                    LogLine("还没上线的机器：自动流程每 20 秒重试一次；长时间不在线就检查它是否停在登录界面或网络没通。");
                RefreshStepState();
                CloseBusy();
                if (!quiet && guarded > 0)
                {
                    Wui.Message(_owner, "UWF 保护还没关闭",
                        "有 " + guarded + " 台机器在线，但仍在 UWF 保护状态 —— 说明“关闭保护”还没真正生效（通常是重启没成功，比如有程序阻止了重启）。\r\n\r\n" +
                        "保护状态下卸载：卸载内容只写进 UWF 缓存，重启后软件原样回来。\r\n\r\n" +
                        "请重启这些机器，等它们真的重启后再重新开始卸载。");
                }
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void AutoCheckState()
        {
            if (_runner != null && _runner.Running) return;
            CheckOnline(true, null);
        }

        private void RefreshStepState()
        {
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
                SetDetailOnly(_s1, "已全部关闭保护（不用再关）", Wui.KGreen);
            else if (off + queued == total && queued > 0)
                SetDetailOnly(_s1, "已排队关闭 " + queued + " 台，等重启生效", Wui.KAmber);
            else if (off > 0 || queued > 0)
                SetDetailOnly(_s1, "已关闭 " + off + " / 排队 " + queued + "，共 " + total + " 台", Wui.KAmber);
            else if (unknown == total)
                SetDetailOnly(_s1, "未检测", Wui.KTextMut);
            else
                SetDetailOnly(_s1, "未开始", Wui.KTextMut);

            if (queued > 0)
                SetDetailOnly(_s2, "需重启生效 " + queued + " 台", Wui.KAmber);
            else if (off == total)
                SetDetailOnly(_s2, "已生效（不用再重启）", Wui.KGreen);
            else
                SetDetailOnly(_s2, "待关闭保护后重启", Wui.KTextMut);

            if (unknown > 0)
                SetDetailOnly(_s3, "未确认 " + unknown + " 台", Wui.KAmber);
            else if (off == total)
                SetDetailOnly(_s3, "已确认全部保护已关闭，可直接卸载", Wui.KGreen);
            else
                SetDetailOnly(_s3, "待重启后确认在线", Wui.KTextMut);

            bool done = _lastDone == "重启生效";
            if (done)
            {
                SetDetailOnly(_s5, "已恢复保护（完成）", Wui.KGreen);
                SetDetailOnly(_s6, "已重启生效（完成）", Wui.KGreen);
            }
            else
            {
                if (resumeQueued > 0)
                    SetDetailOnly(_s5, "已排队恢复 " + resumeQueued + " 台，等重启", Wui.KAmber);
                else if (off > 0)
                    SetDetailOnly(_s5, "当前未还原 " + off + " 台，卸完必须恢复", Wui.KAmber);
                else
                    SetDetailOnly(_s5, "待卸载完成", Wui.KTextMut);

                SetDetailOnly(_s6, resumeQueued > 0 ? "待重启生效" : (off > 0 ? "待恢复还原" : "待卸载完成"), Wui.KTextMut);
            }
        }

        private string ProtectionBlock(Machine m)
        {
            RemoteState st = Remote.Query(TargetFor(m), 20000);
            m.State = st;
            if (st == null || !st.Ok)
                return "读不到 UWF 状态，已跳过卸载" +
                       (st != null && st.Error.Length > 0 ? "（" + Wui.Short(st.Error, 80) + "）" : "。");
            if (!st.UwfPresent) return "";
            if (st.InMaintenance) return "";
            if (st.FilterCurrent && !st.FilterNext)
                return "关闭保护已排队但还没重启生效，已跳过卸载。请先重启机器再卸载。";
            return "仍在 UWF 保护状态（还没关闭保护），已跳过卸载。请先关闭保护并等机器真的重启。";
        }

        private void DoUninstall(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }
            List<AppEntry> chosen = SelectedApps();
            if (chosen.Count == 0) { Wui.Message(_owner, "提示", "请先扫描并勾选要卸载的程序。"); if (done != null) done(); return; }

            StringBuilder names = new StringBuilder();
            for (int i = 0; i < chosen.Count && i < 8; i++) names.Append(i > 0 ? "、" : "").Append(chosen[i].Name);
            if (chosen.Count > 8) names.Append(" 等 " + chosen.Count + " 个");

            SetStatusRunning(_s4, "卸载中…");
            SetButtons(false);
            // Work 在后台线程跑，CheckBox/TextBox 等 WPF 对象只能在 UI 线程读，先取好值带进去
            bool silent = _silent.IsChecked == true;
            string extraArgs = _extraArgs.Text ?? "";
            BeginProgress("准备卸载 " + chosen.Count + " 个程序");
            LogLine("开始远程卸载：" + names + " → " + targets.Count + " 台。");
            ShowBusy("正在远程卸载", "正在逐台卸载所选程序（每台的卸载命令按扫描结果执行），请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = Math.Max(1, Math.Min(_settings.Parallel, targets.Count));
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "开始卸载 " + m.Name + " 的 " + chosen.Count + " 个程序…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteTarget t = TargetFor(m);

                Beat("正在检查 " + m.Name + " 的 UWF 状态…");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }

                StringBuilder errs = new StringBuilder();
                Func<bool> cancelled = delegate { return _runner != null && _runner.Cancelled; };
                foreach (AppEntry app in chosen)
                {
                    if (cancelled()) break;
                    Remote.RemoteAppInfo info;
                    if (!app.Infos.TryGetValue(m, out info))
                    {
                        PostLog("  · " + m.Name + " 未安装「" + app.Name + "」，跳过");
                        continue;
                    }
                    string cmd = Remote.BuildUninstallCommand(info, silent, extraArgs);
                    if (cmd.Length == 0)
                    {
                        PostLog("  × " + m.Name + " 「" + app.Name + "」注册表里没有卸载命令，只能手动删");
                        errs.AppendLine("「" + app.Name + "」没有卸载命令");
                        continue;
                    }

                    Beat("正在卸载 " + m.Name + "：「" + app.Name + "」…");
                    PostLog("  · " + m.Name + " 开始卸载「" + app.Name + "」：" + Wui.Short(cmd, 120));
                    DateTime runStart = DateTime.Now;

                    uint pid;
                    string perr;
                    if (!Remote.StartProcess(t, cmd, out perr, out pid))
                    {
                        string e = "「" + app.Name + "」启动卸载程序失败：" + (string.IsNullOrEmpty(perr) ? "学生机没有返回进程号" : perr);
                        PostLog("  × " + m.Name + " " + e);
                        errs.AppendLine(e);
                        continue;
                    }

                    UwfResult r = Remote.WaitProcess(t, pid, 1800000,
                        delegate(int sec)
                        {
                            Beat("正在卸载 " + m.Name + "：「" + app.Name + "」已用 " + FmtDur(sec) + "，最多等 30 分钟…");
                        },
                        cancelled);

                    int runSeconds = (int)(DateTime.Now - runStart).TotalSeconds;
                    if (r.ExitCode == -15)
                    {
                        PostLog("  · " + m.Name + " 已取消（「" + app.Name + "」的卸载进程已结束）");
                        return;
                    }
                    if (r.TimedOut)
                    {
                        string e = "「" + app.Name + "」等待超时（已等 " + FmtDur(runSeconds) + "）：" + Wui.Short(r.StdErr, 160);
                        PostLog("  × " + m.Name + " " + e);
                        errs.AppendLine(e);
                        continue;
                    }

                    if (r.ExitCode == 3010 || r.ExitCode == 1641 || r.ExitCode == 1605)
                    {
                        PostLog("  √ " + m.Name + " 「" + app.Name + "」卸载完成（退出码 " + r.ExitCode +
                                (r.ExitCode == 3010 ? "，需要重启生效" : r.ExitCode == 1641 ? "，已触发重启" : "，这台本来就没装") +
                                "，用时 " + FmtDur(runSeconds) + "）");
                        continue;
                    }
                    if (r.ExitCode != 0)
                    {
                        string e = "「" + app.Name + "」卸载程序返回非 0 退出码 " + r.ExitCode +
                                   (r.All.Trim().Length > 0 ? "：" + Wui.Short(r.All, 120) : "") + "，用时 " + FmtDur(runSeconds);
                        PostLog("  × " + m.Name + " " + e);
                        errs.AppendLine(e);
                        continue;
                    }

                    PostLog("  √ " + m.Name + " 「" + app.Name + "」卸载完成（退出码 0，用时 " + FmtDur(runSeconds) + "）");
                }

                m.LastError = errs.ToString().Trim();
                if (m.LastError.Length == 0) m.LastAction = "卸载 " + chosen.Count + " 个程序";
            };
            _runner.Completed = delegate(Machine m)
            {
                _finishedTargets++;
                UpdateProgress(_finishedTargets, targets.Count, "已处理 " + _finishedTargets + " / " + targets.Count + " 台");
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + " 卸载完成"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(!_flowRunning);
                _stageBad = bad;
                FinishProgress("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台");
                SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：关保护重启后再重新开始。");
                LogLine("下一步：自动恢复还原，然后重启生效。");
                _lastDone = "卸载";
                RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        /// <summary>阶段 4（便携版模式）：逐台删除学生机上的便携版目录（rd /s /q，不可恢复），
        /// 并尽力删除安装向导创建的公共桌面同名快捷方式（删除失败不影响阶段成败）。</summary>
        private void DoPortableUninstall(List<Machine> targets, string dir, Action done)
        {
            SetStatusRunning(_s4, "删除中…");
            SetButtons(false);
            BeginProgress("准备删除便携版目录");
            LogLine("开始卸载便携版：" + dir + " → " + targets.Count + " 台。");
            ShowBusy("正在卸载便携版", "正在逐台删除学生机上的整个目录（不可恢复），大目录要几分钟，请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(delegate { return !IsGone; });
            _runner.Parallelism = Math.Max(1, Math.Min(_settings.Parallel, targets.Count));
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在删除 " + m.Name + " 的目录…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteTarget t = TargetFor(m);

                Beat("正在检查 " + m.Name + " 的 UWF 状态…");
                string block = ProtectionBlock(m);
                if (block.Length > 0) { m.LastError = block; return; }

                Beat("正在删除 " + m.Name + " 的目录…");
                PostLog("  · " + m.Name + " 开始删除目录：" + dir);
                UwfResult r = Remote.Exec(t, "cmd /c rd /s /q \"" + dir + "\"", 600000);

                string name = PortableDirName(dir);
                if (name.Length > 0)
                {
                    Remote.Exec(t, "cmd /c del /f /q \"C:\\Users\\Public\\Desktop\\" + name + ".lnk\"", 60000);
                }

                if (r.TimedOut)
                {
                    m.LastError = "删除目录超时" + (r.All.Trim().Length > 0 ? "：" + Wui.Short(r.All, 160) : "");
                    PostLog("  × " + m.Name + " " + m.LastError);
                    return;
                }
                if (r.ExitCode != 0 && NotFoundOutput(r.All))
                {
                    PostLog("  √ " + m.Name + " 目录本来就不存在（视为已卸载）；若该主机实际装有便携版，请核对目录是否与填写的一致");
                    m.LastError = "";
                    m.LastAction = "删除 " + dir;
                    return;
                }
                if (!r.Ok)
                {
                    m.LastError = "删除目录失败（退出码 " + r.ExitCode + "）" +
                                  (r.All.Trim().Length > 0 ? "：" + Wui.Short(r.All, 160) : "");
                    PostLog("  × " + m.Name + " " + m.LastError);
                    return;
                }
                m.LastError = "";
                m.LastAction = "删除 " + dir;
            };
            _runner.Completed = delegate(Machine m)
            {
                _finishedTargets++;
                UpdateProgress(_finishedTargets, targets.Count, "已处理 " + _finishedTargets + " / " + targets.Count + " 台");
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + " 目录已删除"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(!_flowRunning);
                _stageBad = bad;
                FinishProgress("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台");
                SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("便携版卸载结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：关保护重启后再重新开始。");
                LogLine("若某台提示找不到路径或删错位置，很可能是该主机的便携版目录与填写的不一致，请逐台确认目录后再重试。");
                if (ok > 0 && _settings.PortDir != dir)
                {
                    _settings.PortDir = dir;
                    SettingsStore.Save(_settings);
                }
                _lastDone = "卸载";
                RefreshStepState();
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private static bool NotFoundOutput(string all)
        {
            string s = (all ?? "").ToLowerInvariant();
            return s.Contains("找不到") || s.Contains("找不到文件") || s.Contains("cannot find") ||
                   s.Contains("the system cannot find") || s.Contains("没有这个");
        }

        private static string PortableDirName(string dir)
        {
            string s = (dir ?? "").TrimEnd('\\', '/');
            int i = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            return i >= 0 && i < s.Length - 1 ? s.Substring(i + 1) : s;
        }

        // ---------------------------------------------------------------- 确认

        private bool ConfirmFlow(List<Machine> targets, List<AppEntry> chosen)
        {
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < chosen.Count && i < 8; i++) names.Append(i > 0 ? "、" : "").Append(chosen[i].Name);
            if (chosen.Count > 8) names.Append(" 等 " + chosen.Count + " 个");

            return Wui.Confirm(_owner, "开始远程卸载",
                "将自动连续执行 6 个阶段：关保护 → 重启 → 等在线 → 卸载 → 恢复还原 → 重启生效，目标 " + targets.Count + " 台。\r\n" +
                "卸载：" + names + "（机器上没装的自动跳过）\r\n" +
                "卸载方式：" + (_silent.IsChecked == true ? "静默卸载（参数按类型自动补）" : "不加静默参数（可能弹界面等人点）") +
                (_wait.IsChecked == true ? "，等待卸载完成" : "，不等待卸载完成") + "\r\n" +
                "重启期间机器离线 1–2 分钟，请确认没有学生正在使用；卸完会自动恢复还原并重启。\r\n\r\n" +
                "确定开始？");
        }

        private bool ConfirmPortableFlow(List<Machine> targets, string dir)
        {
            return Wui.Confirm(_owner, "开始卸载便携版",
                "将自动连续执行 6 个阶段：关保护 → 重启 → 等在线 → 卸载 → 恢复还原 → 重启生效，目标 " + targets.Count + " 台。\r\n" +
                "将删除学生机上的整个目录：" + dir + "（目录内所有内容不可恢复）\r\n" +
                "注意：所有选中主机的目录必须完全相同（含盘符与路径分隔符），不一致的主机会删不到或删错位置；同时尽力删除同名桌面快捷方式。\r\n" +
                "卸完会自动恢复还原并重启。确定开始？");
        }

        // ---------------------------------------------------------------- 杂项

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
            // 执行期间整张输入卡变灰：机器勾选、卸载目标设置都不能改
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
            if (_inputCard2 != null) _inputCard2.IsEnabled = enabled;
        }
    }
}
