using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        private StackPanel _machineList;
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
            _machineList = new StackPanel();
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
                        r = Remote.WaitInstall(tg, reportId, outerPid, sec * 1000, null, _alive);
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
            };
            _runner.Start(t);
        }

        private void SetButtons(bool enabled)
        {
            _runButton.IsEnabled = enabled;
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
    }
}
