using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // 「更多功能 / 执行命令」：批量命令执行（Shell）。输入一条命令，勾选的学生机
    // 各自以 SYSTEM 身份执行（cmd /c），每台机器的退出码和输出回显到本页日志。
    // SYSTEM 进程跑在 session 0，带窗口的程序（打开网页等）默认看不见；
    // 勾「以登录用户运行」走计划任务 Interactive 令牌，窗口出现在学生机桌面。
    // 不带 6 阶段流程：老师自己决定命令是否需要先关还原。
    public partial class WShell
    {
        private WCmdRunner _cmdPage;

        private Grid BuildCmdPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _cmdPage = new WCmdRunner(this, _settings, TargetFor, delegate { return !_closed; });
            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            AddCard(stack, StatusBanner(_cmdPage.StatusRow));
            stack.Children.Add(_cmdPage);
            return page;
        }
    }

    /// <summary>批量命令执行面板：勾机器 → 输命令 → 逐台执行回显输出。</summary>
    public class WCmdRunner : Grid
    {
        private readonly Window _owner;
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;
        private readonly Func<bool> _alive;

        public StackPanel Body;
        public Grid StatusRow;

        private readonly List<Machine> _candidates = new List<Machine>();
        private readonly Dictionary<Machine, CheckBox> _checks = new Dictionary<Machine, CheckBox>();
        private TextBlock _machineCount;
        private UniformGrid _machineList;           // 四列铺开显示
        private TextBox _cmdBox;
        private TextBox _timeout;
        private System.Windows.Controls.RadioButton _cmdRadio;
        private System.Windows.Controls.RadioButton _psRadio;
        private CheckBox _interactive;
        private WinButton _runButton;
        private Border _inputCard1;
        private TextBox _log;
        private TextBlock _progressText;
        private Border _busyPill;
        private FleetRunner _runner;
        private int _runDone = -1, _runTotal;
        private readonly List<WinButton> _quickButtons = new List<WinButton>();
        private StackPanel _quickRows;
        private WrapPanel _flow;
        private WinButton _btnAddCustom;

        public bool IsRunning { get { return _runner != null && _runner.Running; } }

        public WCmdRunner(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory, Func<bool> alive)
        {
            _owner = owner;
            _settings = settings;
            _targetFactory = targetFactory;
            _alive = alive;

            Body = new StackPanel();
            // 卡片间距统一由 AddCard 控制，卡内不再叠加底部边距
            Children.Add(Body);
            BuildFlow(Body);
        }

        /// <summary>切到本页时刷新候选机器：带总览勾选的机器（没勾就带全部，默认不预选）。</summary>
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
                chk.VerticalAlignment = VerticalAlignment.Center;
                _checks[m] = chk;
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(chk);
                TextBlock nm = Wui.Text(m.DisplayName + "（" + m.Name + "）", Wui.SizeBody, false, Wui.KText);
                nm.TextTrimming = TextTrimming.CharacterEllipsis;
                nm.VerticalAlignment = VerticalAlignment.Center;
                nm.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                Grid.SetColumn(nm, 1);
                row.Children.Add(nm);
                Border wrap = new Border();
                wrap.Padding = new Thickness(4, 5, 4, 5);
                wrap.Background = Brushes.Transparent;
                wrap.Cursor = System.Windows.Input.Cursors.Hand;
                wrap.MouseLeftButtonDown += delegate { chk.IsChecked = chk.IsChecked != true; };
                wrap.Child = row;
                _machineList.Children.Add(wrap);
            }
            UpdateMachineCount();
        }

        private void BuildFlow(StackPanel body)
        {
            // ---------------- 目标机器卡
            StackPanel mcBody;
            Border mcCard = Wui.Card("目标机器", out mcBody, null);
            Grid mcHead = new Grid();
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _machineCount = Wui.Text("已选 0 / 0 台", Wui.SizeCap, false, Wui.KAccent);
            _machineCount.VerticalAlignment = VerticalAlignment.Center;
            mcHead.Children.Add(_machineCount);
            StackPanel selBtns = Wui.HStack();
            WinButton all = Wui.Button("全选");
            all.Padding = new Thickness(10, 4, 10, 5);
            all.Click += delegate { SetAll(true); };
            selBtns.Children.Add(all);
            WinButton none = Wui.Button("全不选");
            none.Padding = new Thickness(10, 4, 10, 5);
            none.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            none.Click += delegate { SetAll(false); };
            selBtns.Children.Add(none);
            Grid.SetColumn(selBtns, 1);
            mcHead.Children.Add(selBtns);
            mcBody.Children.Add(mcHead);
            ScrollViewer mSv = new ScrollViewer();
            mSv.MaxHeight = 160;
            mSv.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            mSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _machineList = new UniformGrid { Columns = 4 };   // 机器多时四列铺开，列表可滚动；内容由 SetCandidates 填充
            Border mListCard = Wui.PanelCard(_machineList);
            mListCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            mSv.Content = mListCard;
            mcBody.Children.Add(mSv);
            body.Children.Add(mcCard);
            _inputCard1 = mcCard;

            // ---------------- 命令卡
            StackPanel cBody;
            Border cCard = Wui.Card("要执行的命令", out cBody, null);
            TextBlock tip = Wui.Wrap(Wui.Text(
                "以 SYSTEM 身份在学生机后台执行（CMD 或 PowerShell），输出和退出码逐台回显在下方日志。打开网页等带窗口的程序默认看不见，需要显示窗口请勾「以登录用户运行」（要求学生机当前已登录）。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip.LineHeight = 17;
            cBody.Children.Add(tip);
            _cmdBox = Wui.Input();
            _cmdBox.AcceptsReturn = true;
            _cmdBox.Height = 90;
            _cmdBox.VerticalContentAlignment = VerticalAlignment.Top;
            _cmdBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _cmdBox.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            cBody.Children.Add(_cmdBox);
            Grid optRow = new Grid();
            optRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock tl = Wui.Text("超时（秒）", Wui.SizeBody, false, Wui.KText);
            tl.VerticalAlignment = VerticalAlignment.Center;
            tl.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            optRow.Children.Add(tl);
            _timeout = Wui.Input("300");
            _timeout.Width = 60;
            Grid.SetColumn(_timeout, 1);
            optRow.Children.Add(_timeout);
            TextBlock rl = Wui.Text("运行方式", Wui.SizeBody, false, Wui.KText);
            rl.VerticalAlignment = VerticalAlignment.Center;
            rl.Margin = new Thickness(Wui.Space.Lg, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(rl, 2);
            optRow.Children.Add(rl);
            StackPanel modeRow = Wui.HStack();
            _cmdRadio = Wui.Radio("CMD");
            _cmdRadio.IsChecked = true;
            _psRadio = Wui.Radio("PowerShell");
            _psRadio.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            modeRow.Children.Add(_cmdRadio);
            modeRow.Children.Add(_psRadio);
            _interactive = Wui.Check("以登录用户运行");
            _interactive.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            modeRow.Children.Add(_interactive);
            modeRow.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(modeRow, 3);
            optRow.Children.Add(modeRow);
            _runButton = Wui.PrimaryButton("执行命令");
            _runButton.Padding = new Thickness(20, 8, 20, 9);
            _runButton.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_runButton, 4);
            optRow.Children.Add(_runButton);
            _runButton.Click += delegate { OnRunClick(); };
            cBody.Children.Add(optRow);
            body.Children.Add(cCard);

            // ---------------- 快捷操作卡：常用动作一键下发（打开网页/弹窗提醒/程序/重启资源管理器）
            BuildQuickCard(body);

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
            _log.MaxHeight = 240;
            lgBody.Children.Add(_log);
            body.Children.Add(lgCard);

            // 卡片统一间隙：与页面 AddCard 相同的 18px（更多功能页卡间不再紧贴）
            foreach (object o in body.Children)
            {
                Border c = o as Border;
                if (c != null && c.CornerRadius.TopLeft >= Wui.Radius.Card) c.Margin = new Thickness(0, 0, 0, Wui.Space.Md + 2);
            }
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
        }

        private void UpdateMachineCount()
        {
            int n = 0;
            foreach (KeyValuePair<Machine, CheckBox> kv in _checks)
                if (kv.Value.IsChecked == true) n++;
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

        private void OnRunClick()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }
            string cmd = (_cmdBox.Text ?? "").Trim();
            if (cmd.Length == 0) { Wui.Message(_owner, "提示", "请先输入要执行的命令。"); return; }
            int sec;
            if (!int.TryParse((_timeout.Text ?? "").Trim(), out sec)) sec = 300;
            sec = Math.Max(5, Math.Min(600, sec));
            bool ps = _psRadio != null && _psRadio.IsChecked == true;
            bool inter = _interactive != null && _interactive.IsChecked == true;

            string text =
                "将在 " + t.Count + " 台学生机上" + (inter ? "以登录用户身份" : "以 SYSTEM 身份") +
                "执行（" + (ps ? "PowerShell" : "CMD") + "，超时 " + sec + " 秒）：\r\n\r\n  " +
                Wui.Short(cmd, 300) + "\r\n\r\n命令对每台机器都会执行，确认无误后再继续。确认执行？";
            if (!Wui.Confirm(_owner, "执行命令", text)) return;

            SetButtons(false);
            Wui.PillSet(_busyPill, "执行中…", Wui.KAmber, Wui.KAmberSoft);
            SetProgressActivity("正在执行命令：" + t.Count + " 台");
            LogLine("执行命令（" + t.Count + " 台，" + (ps ? "PowerShell" : "CMD") + (inter ? "，以登录用户运行" : "") + "，超时 " + sec + " 秒）：" + cmd);

            // CMD 直接拼命令行；PowerShell 走 -Command，绕过执行策略且不加载用户配置
            string command = ps ? "powershell -NoProfile -ExecutionPolicy Bypass -Command " + cmd : "cmd /c " + cmd;
            Dictionary<Machine, UwfResult> results = new Dictionary<Machine, UwfResult>();
            int ok = 0, bad = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在执行命令：" + m.Name + "…（共 " + t.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteTarget tg = TargetFor(m);
                UwfResult r;
                if (inter)
                {
                    // 以登录用户身份跑：计划任务 Interactive 令牌，窗口出现在学生机桌面
                    string reportId, perr;
                    uint outerPid;
                    if (Remote.StartInstallInteractive(tg, command, null, out reportId, out outerPid, out perr))
                        // _alive 是“窗口还在=true”，WaitInstall 的 cancelled 是“要取消=true”，必须取反
                        r = Remote.WaitInstall(tg, reportId, outerPid, sec * 1000, null, delegate { return !_alive(); });
                    else
                    {
                        r = new UwfResult();
                        r.ExitCode = -1;
                        r.StdErr = perr;
                    }
                }
                else
                {
                    r = Remote.Exec(tg, command, sec * 1000);
                }
                results[m] = r;
                m.Busy = false;
                m.LastAction = "执行命令";
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                m.State = null;
            };
            // FleetRunner 的 Completed / Finished 都 Post 回 UI 线程，直接操作日志
            _runner.Completed = delegate(Machine m)
            {
                UwfResult r;
                if (!results.TryGetValue(m, out r)) return;
                if (r.Ok)
                {
                    ok++;
                    LogLine("  √ " + m.Name + "（退出码 " + r.ExitCode + "）");
                }
                else
                {
                    bad++;
                    LogLine("  × " + m.Name + "：" + Wui.Short(r.All, 200));
                }
                string output = ((r.StdOut ?? "") + " " + (r.StdErr ?? "")).Trim();
                if (output.Length > 0)
                {
                    string[] lines = output.Replace("\r\n", "\n").Split('\n');
                    int shown = Math.Min(8, lines.Length);
                    for (int i = 0; i < shown; i++) LogLine("    | " + Wui.Short(lines[i], 120));
                    if (lines.Length > shown) LogLine("    | …（还有 " + (lines.Length - shown) + " 行输出）");
                }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(true);
                Wui.PillSet(_busyPill, "空闲", Wui.KTextMut, Wui.KCardSub);
                SetProgressActivity("执行结束：成功 " + ok + " 台，失败 " + bad + " 台");
                LogLine("命令执行结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                // 执行完弹窗告知结果：成功/失败一眼可见，不用翻日志
                if (bad == 0)
                {
                    Wui.Message(_owner, "执行成功", "命令已在 " + ok + " 台学生机上执行成功。");
                }
                else
                {
                    string detail = "";
                    foreach (KeyValuePair<Machine, UwfResult> kv in results)
                    {
                        if (kv.Value.Ok) continue;
                        if (detail.Length > 0) detail += "\r\n";
                        detail += kv.Key.Name + "：" + Wui.Short(kv.Value.All, 160);
                    }
                    Wui.Message(_owner, "执行失败",
                        "命令执行结束：成功 " + ok + " 台，失败 " + bad + " 台。" +
                        (detail.Length > 0 ? "\r\n\r\n" + detail : ""));
                }
            };
            _runner.Start(t);
        }

        private void SetButtons(bool enabled)
        {
            _runButton.IsEnabled = enabled;
            foreach (WinButton b in _quickButtons) b.IsEnabled = enabled;
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
        }

        private void LogLine(string text)
        {
            if (_log == null) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            _log.ScrollToEnd();
            Log.Info("[执行命令] " + text);
        }

        private void SetProgressActivity(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate { _progressText.Text = text; }));
        }

        private void UpdateBusy(int done, int total, string text)
        {
            if (done >= 0 && total > 0) { _runDone = done; _runTotal = total; }
            if (text != null) SetProgressActivity(text);
            bool hasCount = _runDone >= 0 && _runTotal > 0;
            if (_busyPill != null)
                Wui.PillSet(_busyPill, hasCount ? "执行中 " + _runDone + " / " + _runTotal : "执行中…", Wui.KAmber, Wui.KAmberSoft);
        }

        // ==================================================================== 快捷操作
        // 常用动作一键下发：复用上方勾选的学生机，执行结果回显在下方日志。
        // 都需要窗口出现在学生机桌面，统一走「以登录用户运行」（计划任务 Interactive 令牌）。

        private void BuildQuickCard(StackPanel body)
        {
            // 手工拼卡片：标题行右侧放「＋ 自定义」入口（与目标机器卡全选/全不选同一位置语言）
            Border card = new Border();
            card.CornerRadius = new CornerRadius(Wui.Radius.Card);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            card.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            card.Padding = new Thickness(Wui.Space.Xl, Wui.Space.Lg + 4, Wui.Space.Xl, Wui.Space.Lg + 4);

            StackPanel root = new StackPanel();
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Margin = new Thickness(0, 0, 0, Wui.Space.Md + 2);
            TextBlock title = Wui.Text("快捷操作", Wui.SizeH2, true, Wui.KText);
            title.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(title);
            _btnAddCustom = Wui.Button("＋ 自定义");
            _btnAddCustom.Padding = new Thickness(10, 4, 12, 5);
            _btnAddCustom.Click += delegate { QuickCustomDialog(); };
            _quickButtons.Add(_btnAddCustom);
            Grid.SetColumn(_btnAddCustom, 1);
            head.Children.Add(_btnAddCustom);
            root.Children.Add(head);

            StackPanel qBody = new StackPanel();
            _quickRows = new StackPanel();
            _quickRows.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            qBody.Children.Add(_quickRows);
            root.Children.Add(qBody);
            card.Child = root;
            body.Children.Add(card);
            RefreshQuickRow();
        }

        /// <summary>重建快捷按钮区：紫色细边框的系统卡固定最前（不可改动），自定义按钮接在后面流动；
        /// 排序走右键菜单（上移/下移/删除），按钮区最多约 6 行、超出滚动。</summary>
        private void RefreshQuickRow()
        {
            if (_quickRows == null) return;
            _quickRows.Children.Clear();
            _quickButtons.Remove(_btnAddCustom);
            _quickButtons.Clear();
            _quickButtons.Add(_btnAddCustom);

            // 系统按钮淡粉底、固定最前不可改动；自定义按钮默认白底，接在后面
            _flow = new WrapPanel();
            AddQuick(_flow, "打开网页", delegate { QuickOpenWeb(); });
            AddQuick(_flow, "弹窗提醒", delegate { QuickMsg(); });
            AddQuick(_flow, "打开程序", delegate { QuickProgram(); });
            AddQuick(_flow, "重启资源管理器", delegate { QuickExplorer(); });
            foreach (CustomQuick q in _settings.CustomQuicks) AddCustomQuick(_flow, q);

            // 最多约 6 行，放不下出滚动条
            ScrollViewer sv = new ScrollViewer();
            sv.MaxHeight = 248;
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Content = _flow;
            _quickRows.Children.Add(sv);
        }

        /// <summary>系统内置按钮：淡粉底与自定义白底区分，位置固定最前。</summary>
        private void AddQuick(WrapPanel row, string text, Action run)
        {
            WinButton b = Wui.Button(text);
            b.Padding = new Thickness(14, 6, 14, 7);
            b.Margin = new Thickness(0, 0, Wui.Space.Md, Wui.Space.Md);
            b.SetResourceReference(WinButton.BackgroundProperty, Wui.KRedSoft);
            b.Click += delegate { run(); };
            _quickButtons.Add(b);
            row.Children.Add(b);
        }

        /// <summary>自定义命令按钮：左键点击执行、右键菜单排序/删除。</summary>
        private void AddCustomQuick(WrapPanel row, CustomQuick q)
        {
            WinButton b = Wui.Button(q.Name);
            b.Padding = new Thickness(14, 6, 14, 7);
            b.Margin = new Thickness(0, 0, Wui.Space.Md, Wui.Space.Md);
            b.ToolTip = q.Command;
            b.Click += delegate { RunCustomAction(q); };
            // 右键菜单：上移 / 下移 / 删除（标准控件，稳定可靠）
            b.MouseRightButtonUp += delegate
            {
                ContextMenu menu = new ContextMenu();
                MenuItem up = new MenuItem { Header = "上移" };
                MenuItem down = new MenuItem { Header = "下移" };
                MenuItem del = new MenuItem { Header = "删除" };
                up.Click += delegate
                {
                    List<CustomQuick> cs = _settings.CustomQuicks;
                    int i = cs.IndexOf(q);
                    if (i > 0) { cs.RemoveAt(i); cs.Insert(i - 1, q); SettingsStore.Save(_settings); RefreshQuickRow(); }
                };
                down.Click += delegate
                {
                    List<CustomQuick> cs = _settings.CustomQuicks;
                    int i = cs.IndexOf(q);
                    if (i >= 0 && i < cs.Count - 1) { cs.RemoveAt(i); cs.Insert(i + 1, q); SettingsStore.Save(_settings); RefreshQuickRow(); }
                };
                del.Click += delegate
                {
                    if (!Wui.Confirm(_owner, "删除自定义", "删除自定义快捷「" + q.Name + "」？")) return;
                    _settings.CustomQuicks.Remove(q);
                    SettingsStore.Save(_settings);
                    RefreshQuickRow();
                };
                List<CustomQuick> cur = _settings.CustomQuicks;
                int curIdx = cur.IndexOf(q);
                up.IsEnabled = curIdx > 0;
                down.IsEnabled = curIdx >= 0 && curIdx < cur.Count - 1;
                menu.Items.Add(up);
                menu.Items.Add(down);
                menu.Items.Add(new Separator());
                menu.Items.Add(del);
                menu.PlacementTarget = b;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            _quickButtons.Add(b);
            row.Children.Add(b);
        }

        // ---------------- 自定义快捷：名字 + 命令 + 执行方式 + 是否以登录用户运行，保存后成为卡内一个按钮
        private void QuickCustomDialog()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "自定义快捷", out body, 500, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, _owner);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("名字（按钮上显示，最多 9 个字）", Wui.SizeCap, false, Wui.KTextMut));
            TextBox name = Wui.Input();
            name.MaxLength = 9;
            name.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            p.Children.Add(name);
            TextBlock cmdLab = Wui.Text("命令", Wui.SizeCap, false, Wui.KTextMut);
            cmdLab.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(cmdLab);
            TextBox cmd = Wui.Input();
            cmd.AcceptsReturn = true;
            cmd.Height = 80;
            cmd.VerticalContentAlignment = VerticalAlignment.Top;
            cmd.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            cmd.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            p.Children.Add(cmd);
            StackPanel mode = Wui.HStack();
            mode.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock ml = Wui.Text("执行方式", Wui.SizeBody, false, Wui.KText);
            ml.VerticalAlignment = VerticalAlignment.Center;
            ml.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            mode.Children.Add(ml);
            System.Windows.Controls.RadioButton rCmd = Wui.Radio("CMD");
            rCmd.IsChecked = true;
            System.Windows.Controls.RadioButton rPs = Wui.Radio("PowerShell");
            rPs.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            mode.Children.Add(rCmd);
            mode.Children.Add(rPs);
            CheckBox inter = Wui.Check("以登录用户运行");
            inter.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            mode.Children.Add(inter);
            p.Children.Add(mode);
            TextBlock hint = Wui.Text("保存后加到卡片末尾，右键按钮可上移/下移/删除。", Wui.SizeCap, false, Wui.KTextMut);
            hint.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(hint);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 8);
            cancel.Click += delegate { w.Close(); };
            WinButton ok = Wui.PrimaryButton("保存");
            ok.Padding = new Thickness(16, 7, 16, 8);
            ok.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            ok.Click += delegate
            {
                string n = (name.Text ?? "").Trim();
                string c = (cmd.Text ?? "").Trim();
                if (n.Length == 0) { name.Focus(); return; }
                if (c.Length == 0) { cmd.Focus(); return; }
                CustomQuick q = new CustomQuick();
                q.Name = n;
                q.Command = c;
                q.PowerShell = rPs.IsChecked == true;
                q.Interactive = inter.IsChecked == true;
                _settings.CustomQuicks.Add(q);
                SettingsStore.Save(_settings);
                RefreshQuickRow();
                w.Close();
            };
            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            p.Children.Add(btns);
            body.Children.Add(p);

            name.Focus();
            w.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) w.Close();
            };
            w.ShowDialog();
        }

        /// <summary>执行自定义快捷：与「执行命令」同规则拼命令，执行前确认并预览命令。</summary>
        private void RunCustomAction(CustomQuick q)
        {
            string command = q.PowerShell ? "powershell -NoProfile -ExecutionPolicy Bypass -Command " + q.Command : "cmd /c " + q.Command;
            RunQuickFlow(q.Name, delegate(int n)
            {
                return "将在 " + n + " 台学生机上" + (q.Interactive ? "以登录用户身份" : "以 SYSTEM 身份") +
                    "执行「" + q.Name + "」：\r\n\r\n  " + Wui.Short(q.Command, 300) + "\r\n\r\n确认执行？";
            }, delegate(Machine m)
            {
                if (q.Interactive) return RunInteractive(m, command, 300);
                return Remote.Exec(TargetFor(m), command, 300 * 1000);
            });
        }

        /// <summary>快捷操作通用流程：确认 → 逐台执行 work → 日志逐台回显成功/失败原因。</summary>
        private void RunQuickFlow(string label, Func<int, string> confirmText, Func<Machine, UwfResult> work)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }
            if (confirmText != null && !Wui.Confirm(_owner, label, confirmText(t.Count))) return;

            SetButtons(false);
            Wui.PillSet(_busyPill, "执行中…", Wui.KAmber, Wui.KAmberSoft);
            SetProgressActivity("正在" + label + "：" + t.Count + " 台");
            LogLine(label + "（" + t.Count + " 台）");

            Dictionary<Machine, UwfResult> results = new Dictionary<Machine, UwfResult>();
            int ok = 0, bad = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, label + "：" + m.Name + "…（共 " + t.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                UwfResult r = work(m);
                results[m] = r;
                m.Busy = false;
                m.LastAction = label;
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                m.State = null;
            };
            _runner.Completed = delegate(Machine m)
            {
                UwfResult r;
                if (!results.TryGetValue(m, out r)) return;
                string extra = (r.StdOut ?? "").Trim();
                if (r.Ok)
                {
                    ok++;
                    LogLine("  √ " + m.Name + (extra.Length > 0 ? "（" + Wui.Short(extra, 160) + "）" : ""));
                }
                else
                {
                    bad++;
                    LogLine("  × " + m.Name + "：" + Wui.Short(r.All, 200));
                }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(true);
                Wui.PillSet(_busyPill, "空闲", Wui.KTextMut, Wui.KCardSub);
                SetProgressActivity(label + "结束：成功 " + ok + " 台，失败 " + bad + " 台");
                LogLine(label + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
            };
            _runner.Start(t);
        }

        /// <summary>单机交互执行：计划任务以登录用户身份跑 batch（窗口出现在学生机桌面），等待退出码。</summary>
        private UwfResult RunInteractive(Machine m, string batch, int timeoutSec)
        {
            RemoteTarget tg = TargetFor(m);
            string reportId, perr;
            uint outerPid;
            if (!Remote.StartInstallInteractive(tg, batch, null, out reportId, out outerPid, out perr))
            {
                UwfResult er = new UwfResult();
                er.ExitCode = -1;
                er.StdErr = perr;
                return er;
            }
            // 同上：把存活委托取反成取消委托，否则交互执行会被立刻判定为已取消
            return Remote.WaitInstall(tg, reportId, outerPid, timeoutSec * 1000, null, delegate { return !_alive(); });
        }

        // ---------------- 打开网页：先探测浏览器和登录用户，没装所选浏览器就改用系统默认浏览器打开
        private void QuickOpenWeb()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "打开网页", out body, 460, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, _owner);

            string url = null;
            bool useChrome = false;
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("没装所选浏览器的机器会改用系统默认浏览器打开。", Wui.SizeCap, false, Wui.KTextMut));
            TextBox input = Wui.Input("http://");
            input.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(input);
            StackPanel br = Wui.HStack();
            br.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock bl = Wui.Text("浏览器", Wui.SizeBody, false, Wui.KText);
            bl.VerticalAlignment = VerticalAlignment.Center;
            bl.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            br.Children.Add(bl);
            System.Windows.Controls.RadioButton edge = Wui.Radio("Edge");
            edge.IsChecked = true;
            System.Windows.Controls.RadioButton chrome = Wui.Radio("Chrome");
            chrome.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            br.Children.Add(edge);
            br.Children.Add(chrome);
            p.Children.Add(br);

            Action confirm = delegate
            {
                string u = (input.Text ?? "").Trim();
                if (u.Length == 0) return;
                url = u;
                useChrome = chrome.IsChecked == true;
                w.Close();
            };
            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 8);
            cancel.Click += delegate { w.Close(); };
            WinButton ok = Wui.PrimaryButton("打开");
            ok.Padding = new Thickness(16, 7, 16, 8);
            ok.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            ok.Click += delegate { confirm(); };
            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            p.Children.Add(btns);
            body.Children.Add(p);

            input.Focus();
            input.SelectAll();
            w.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) w.Close();
                if (e.Key == System.Windows.Input.Key.Enter) confirm();
            };
            w.ShowDialog();
            if (url == null) return;

            url = url.Replace("\"", "");
            if (url.IndexOf("://", StringComparison.Ordinal) < 0) url = "http://" + url;
            string target = url.Replace("%", "%%");   // 进批处理脚本，% 要翻倍才不被当成变量
            string browserName = useChrome ? "Chrome" : "Edge";
            bool wantChrome = useChrome;

            RunQuickFlow("打开网页", null, delegate(Machine m)
            {
                // 1) 探测：登录用户 + 两款浏览器装没装（SYSTEM 身份，秒级）
                UwfResult det = Remote.Exec(TargetFor(m), WebDetectCmd(), 30000);
                if (!det.Ok)
                {
                    UwfResult f = new UwfResult();
                    f.ExitCode = det.ExitCode;
                    f.StdErr = "探测浏览器失败：" + Wui.Short(det.All, 200);
                    return f;
                }
                string so = det.StdOut ?? "";
                if (DetectVal(so, "USER=").Length == 0)
                {
                    UwfResult f = new UwfResult();
                    f.ExitCode = -1;
                    f.StdErr = "学生机当前没有登录的用户，网页窗口弹不出来。";
                    return f;
                }
                bool hasEdge = DetectVal(so, "EDGE=") == "1";
                bool hasChrome = DetectVal(so, "CHROME=") == "1";
                bool fallback = (wantChrome && !hasChrome) || (!wantChrome && !hasEdge);

                // 2) 打开：两段路径兜底，最后 else 用系统默认浏览器
                string launch;
                if (wantChrome)
                    launch =
                        "if exist \"%ProgramFiles%\\Google\\Chrome\\Application\\chrome.exe\" (start \"\" \"%ProgramFiles%\\Google\\Chrome\\Application\\chrome.exe\" \"" + target + "\")" +
                        " else if exist \"%ProgramFiles(x86)%\\Google\\Chrome\\Application\\chrome.exe\" (start \"\" \"%ProgramFiles(x86)%\\Google\\Chrome\\Application\\chrome.exe\" \"" + target + "\")" +
                        " else (start \"\" \"" + target + "\")";
                else
                    launch =
                        "if exist \"%ProgramFiles(x86)%\\Microsoft\\Edge\\Application\\msedge.exe\" (start \"\" \"%ProgramFiles(x86)%\\Microsoft\\Edge\\Application\\msedge.exe\" \"" + target + "\")" +
                        " else if exist \"%ProgramFiles%\\Microsoft\\Edge\\Application\\msedge.exe\" (start \"\" \"%ProgramFiles%\\Microsoft\\Edge\\Application\\msedge.exe\" \"" + target + "\")" +
                        " else (start \"\" \"" + target + "\")";
                UwfResult r = RunInteractive(m, launch, 60);
                if (r.Ok && fallback) r.StdOut = "未找到 " + browserName + "，已改用系统默认浏览器打开。";
                return r;
            });
        }

        /// <summary>浏览器与登录用户探测命令（PowerShell 单行，输出 USER=/EDGE=/CHROME= 三行）。</summary>
        private static string WebDetectCmd()
        {
            return
                "powershell -NoProfile -Command " +
                "\"$u=(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).UserName; " +
                "Write-Output ('USER='+$u); " +
                "$e=(Test-Path (${env:ProgramFiles(x86)}+'\\Microsoft\\Edge\\Application\\msedge.exe')) -or (Test-Path ($env:ProgramFiles+'\\Microsoft\\Edge\\Application\\msedge.exe')); " +
                "Write-Output ('EDGE='+[int]$e); " +
                "$c=(Test-Path ($env:ProgramFiles+'\\Google\\Chrome\\Application\\chrome.exe')) -or (Test-Path (${env:ProgramFiles(x86)}+'\\Google\\Chrome\\Application\\chrome.exe')); " +
                "Write-Output ('CHROME='+[int]$c)\"";
        }

        private static string DetectVal(string output, string key)
        {
            if (output == null) return "";
            foreach (string line in output.Replace("\r\n", "\n").Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return t.Substring(key.Length).Trim();
            }
            return "";
        }

        // ---------------- 弹窗提醒：在学生机桌面弹「老师提醒你」消息框，可带图片
        private void QuickMsg()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "弹窗提醒", out body, 520, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, _owner);

            string title = "老师提醒你";
            string text = "";
            string image = "";
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("标题（学生机窗口顶部显示，留空用「老师提醒你」）", Wui.SizeCap, false, Wui.KTextMut));
            TextBox titleBox = Wui.Input("老师提醒你");
            titleBox.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            p.Children.Add(titleBox);
            TextBlock msgLab = Wui.Text("提醒内容", Wui.SizeCap, false, Wui.KTextMut);
            msgLab.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(msgLab);
            TextBox input = Wui.Input();
            input.AcceptsReturn = true;
            input.Height = 80;
            input.VerticalContentAlignment = VerticalAlignment.Top;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            input.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            p.Children.Add(input);

            // ---------------- 图片选择 + 预览
            Image preview = new Image();
            preview.MaxWidth = 300;
            preview.MaxHeight = 180;
            preview.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.Stretch = Stretch.Uniform;
            preview.Visibility = Visibility.Collapsed;

            StackPanel imgRow = Wui.HStack();
            imgRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock imgLab = Wui.Text("配图", Wui.SizeBody, false, Wui.KText);
            imgLab.VerticalAlignment = VerticalAlignment.Center;
            imgLab.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            imgRow.Children.Add(imgLab);
            TextBox imgPath = Wui.Input();
            imgPath.IsReadOnly = true;
            imgPath.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            imgRow.Children.Add(imgPath);
            WinButton pickImg = Wui.Button("选图片…");
            pickImg.Click += delegate
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择提醒配图";
                dlg.Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif|所有文件|*.*";
                if (dlg.ShowDialog(w) == true)
                {
                    imgPath.Text = dlg.FileName;
                    LoadMsgPreview(preview, dlg.FileName);
                }
            };
            imgRow.Children.Add(pickImg);
            p.Children.Add(imgRow);
            p.Children.Add(preview);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 8);
            cancel.Click += delegate { w.Close(); };
            WinButton ok = Wui.PrimaryButton("发送");
            ok.Padding = new Thickness(16, 7, 16, 8);
            ok.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            ok.Click += delegate
            {
                title = (titleBox.Text ?? "").Trim();
                if (title.Length == 0) title = "老师提醒你";
                text = (input.Text ?? "").Trim();
                if (text.Length == 0) { input.Focus(); return; }
                image = (imgPath.Text ?? "").Trim();
                if (image.Length > 0 && !File.Exists(image)) { Wui.Message(w, "提示", "选中的图片不存在，请重新选择。"); return; }
                w.Close();
            };
            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            p.Children.Add(btns);
            body.Children.Add(p);

            input.Focus();
            w.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) w.Close();
            };
            w.ShowDialog();
            if (text.Length == 0) return;
            bool hasImg = image.Length > 0;
            RunQuickFlow("弹窗提醒", delegate(int n) { return "将在 " + n + " 台学生机桌面弹出「" + title + "」提醒框" + (hasImg ? "（含配图）" : "") + "，确认执行？"; },
                delegate(Machine m)
                {
                    return Remote.ShowTeacherMsg(TargetFor(m), title, text, hasImg ? image : null, 120000, delegate { return !_alive(); });
                });
        }

        private void LoadMsgPreview(Image preview, string path)
        {
            preview.Source = null;
            preview.Visibility = Visibility.Collapsed;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;   // 加载完释放文件句柄，不影响后面分发
                bmp.UriSource = new Uri(path);
                bmp.DecodePixelWidth = 600;
                bmp.EndInit();
                bmp.Freeze();
                preview.Source = bmp;
                preview.Visibility = Visibility.Visible;
            }
            catch
            {
                // 打不开的图仍允许发送，学生机端会自动忽略
            }
        }

        // ---------------- 打开程序：内置程序 + 扫描学生机已有程序（缓存到设置，下次直接用）
        private void QuickProgram()
        {
            string[] names = { "记事本", "计算器", "画图" };
            string[] cmds = { "start \"\" notepad", "start \"\" calc", "start \"\" mspaint" };

            Window w = new Window();
            Grid body;
            Wui.Frame(w, "打开程序", out body, 460, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, _owner);
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("在勾选的学生机桌面打开：", Wui.SizeBody, false, Wui.KText));

            // 内置程序固定最前：三个一排（窗口太窄时才会折行）
            WrapPanel row = new WrapPanel();
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                WinButton b = Wui.Button(names[i]);
                b.Padding = new Thickness(16, 7, 16, 8);
                b.Margin = new Thickness(0, 0, Wui.Space.Sm, Wui.Space.Sm);
                b.Click += delegate { w.Close(); LaunchProgram(names[idx], cmds[idx]); };
                row.Children.Add(b);
            }
            p.Children.Add(row);

            // 已扫描并缓存的程序：超过 5 个就出现滚动条，不用每次重扫
            if (_settings.ProgramQuicks.Count > 0)
            {
                TextBlock cachedLab = Wui.Text("已扫描的程序（点开即用，不用再扫）", Wui.SizeCap, false, Wui.KTextMut);
                cachedLab.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
                p.Children.Add(cachedLab);
                StackPanel list = new StackPanel();
                foreach (ProgramQuick q in _settings.ProgramQuicks)
                {
                    WinButton b = Wui.Button(q.Name);
                    b.Padding = new Thickness(0, 7, 0, 8);
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
                    b.ToolTip = q.Command;
                    b.Click += delegate { w.Close(); LaunchProgram(q.Name, q.Command); };
                    list.Children.Add(b);
                }
                ScrollViewer sv = new ScrollViewer();
                sv.MaxHeight = 210;   // 约 5 个按钮的高度，再多就滚动
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                sv.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
                sv.Content = list;
                p.Children.Add(sv);
            }

            // 扫描入口：把学生机上的程序扫出来，选一个加入上面的列表（下次直接用）
            WinButton scan = Wui.Button("扫描学生机已有程序…");
            scan.Padding = new Thickness(0, 7, 0, 8);
            scan.HorizontalAlignment = HorizontalAlignment.Stretch;
            scan.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            p.Children.Add(scan);

            // 扫描中的状态行：转圈 + 文字，避免点了没反应
            StackPanel statusRow = new StackPanel();
            statusRow.Orientation = Orientation.Horizontal;
            statusRow.Visibility = Visibility.Collapsed;
            statusRow.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            TextBlock sp = Wui.Spinner(Wui.SizeCap, Wui.KAccent);
            sp.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            sp.VerticalAlignment = VerticalAlignment.Center;
            statusRow.Children.Add(sp);
            TextBlock statusText = Wui.Text("正在扫描学生机程序…", Wui.SizeCap, false, Wui.KTextMut);
            statusText.VerticalAlignment = VerticalAlignment.Center;
            statusRow.Children.Add(statusText);
            p.Children.Add(statusRow);

            scan.Click += delegate { ScanAndPickProgram(w, scan, statusRow); };
            TextBlock hint = Wui.Text("扫描只在第一台勾选的学生机上进行，选中的程序会记住，下次不用再扫。", Wui.SizeCap, false, Wui.KTextMut);
            hint.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            hint.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(hint);

            body.Children.Add(p);
            w.ShowDialog();
        }

        /// <summary>扫描第一台勾选学生机的开始菜单程序，弹出列表让老师选一个：点程序名直接执行，点右侧图标添加到快捷操作。</summary>
        private void ScanAndPickProgram(Window owner, WinButton scanBtn, StackPanel statusRow)
        {
            Machine m = FirstChecked();
            if (m == null) { Wui.Message(owner, "提示", "请先勾选一台计算机，用它来扫描学生机程序。"); return; }

            // 扫描是远程操作，可能几秒到几十秒：后台跑，不冻结界面；按钮变灰 + 转圈，让老师知道点了
            scanBtn.IsEnabled = false;
            scanBtn.Content = "正在扫描，请稍候…";
            statusRow.Visibility = Visibility.Visible;
            owner.Cursor = System.Windows.Input.Cursors.Wait;
            RemoteTarget tg = TargetFor(m);
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                string err;
                List<Remote.RemoteLinkInfo> links = Remote.ScanStartMenuLinks(tg, 60000, out err);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    owner.Cursor = System.Windows.Input.Cursors.Arrow;
                    scanBtn.IsEnabled = true;
                    scanBtn.Content = "扫描学生机已有程序…";
                    statusRow.Visibility = Visibility.Collapsed;
                    OnProgramScanned(owner, m, links, err);
                }));
            });
        }

        /// <summary>扫描结果回到 UI 线程：报错或弹选择窗口。</summary>
        private void OnProgramScanned(Window owner, Machine m, List<Remote.RemoteLinkInfo> links, string err)
        {
            if (links == null || links.Count == 0)
            {
                Wui.Message(owner, "扫描结果", err.Length > 0 ? "扫描失败：" + err : "没有在学生机上扫描到程序。");
                return;
            }

            Window picker = new Window();
            Grid pbody;
            Wui.Frame(picker, "选择要打开的程序", out pbody, 460, 0, false);
            picker.SizeToContent = SizeToContent.Height;
            Wui.Center(picker, owner);
            StackPanel pp = new StackPanel();
            pp.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            pp.Children.Add(Wui.Text("在「" + m.DisplayName + "」上扫描到 " + links.Count + " 个程序，点程序名直接打开，点右侧 ＋ 添加到快捷操作：", Wui.SizeCap, false, Wui.KTextMut));
            ScrollViewer sv = new ScrollViewer();
            sv.MaxHeight = 300;
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            StackPanel list = new StackPanel();
            bool added = false;   // 有程序被加入快捷操作：关掉后重开主弹窗刷新列表
            foreach (Remote.RemoteLinkInfo l in links)
            {
                // 启动命令：start "" "<exe>" <args>；路径加引号，参数原样
                string cmd = "start \"\" \"" + l.TargetPath + "\"";
                if (l.Args.Length > 0) cmd += " " + l.Args;

                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);

                // 程序名：点它直接执行（不加到快捷）
                WinButton b = Wui.Button(l.Name);
                b.Padding = new Thickness(0, 7, 0, 8);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.ToolTip = l.TargetPath;
                b.Click += delegate
                {
                    picker.Close();
                    owner.Close();   // 关掉「打开程序」主弹窗，直接开始下发
                    LaunchProgram(l.Name, cmd);
                };
                row.Children.Add(b);

                // 右侧图标按钮：添加到快捷操作（记住路径，下次直接用）
                WinButton add = Wui.Button("");
                add.Content = Wui.Icon("plus", Wui.KAccent, 14);
                add.Padding = new Thickness(9, 7, 9, 7);
                add.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
                add.ToolTip = "添加到快捷操作";
                add.Click += delegate
                {
                    _settings.ProgramQuicks.RemoveAll(delegate(ProgramQuick x) { return x.Name == l.Name; });
                    ProgramQuick q = new ProgramQuick();
                    q.Name = l.Name;
                    q.Command = cmd;
                    _settings.ProgramQuicks.Add(q);
                    SettingsStore.Save(_settings);
                    added = true;
                    add.IsEnabled = false;
                    add.Content = Wui.Icon("check", Wui.KGreen, 14);
                    add.ToolTip = "已添加到快捷操作";
                };
                Grid.SetColumn(add, 1);
                row.Children.Add(add);
                list.Children.Add(row);
            }
            sv.Content = list;
            pp.Children.Add(sv);
            WinButton close = Wui.Button("关闭");
            close.Padding = new Thickness(16, 7, 16, 8);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            close.Click += delegate { picker.Close(); };
            pp.Children.Add(close);
            pbody.Children.Add(pp);
            picker.ShowDialog();
            // 有程序被加入快捷操作：关掉主弹窗再重开一次，让「已扫描的程序」列表立即显示新项
            if (added && owner.IsVisible)
            {
                owner.Close();
                QuickProgram();
            }
        }

        /// <summary>取第一台勾选的学生机；没勾就返回 null（扫描需要一台机器做模板）。</summary>
        private Machine FirstChecked()
        {
            foreach (Machine m in _candidates)
            {
                CheckBox c;
                if (_checks.TryGetValue(m, out c) && c.IsChecked == true) return m;
            }
            return null;
        }

        /// <summary>在勾选的学生机上打开程序（以登录用户身份，窗口出现在学生机桌面）。</summary>
        private void LaunchProgram(string name, string command)
        {
            RunQuickFlow("打开" + name, null,
                delegate(Machine m) { return RunInteractive(m, command, 60); });
        }

        // ---------------- 重启资源管理器：桌面卡死/任务栏消失时救急
        private void QuickExplorer()
        {
            RunQuickFlow("重启资源管理器", delegate(int n) { return "将在 " + n + " 台学生机上重启资源管理器，桌面会闪一下，未保存的文件夹窗口会关闭。确认执行？"; },
                delegate(Machine m) { return RunInteractive(m, "taskkill.exe /f /im explorer.exe & start explorer.exe", 60); });
        }
    }
}
