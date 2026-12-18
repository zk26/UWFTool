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
    // 「更多功能 / 改静态IP」：老师端给每台学生机设置固定 IP。
    // 流程独立于安装/卸载的 6 阶段（改完 IP 机器会失联，不能共用同一次重启）：
    // 关保护 → 重启 → 等在线 → 分发改IP脚本（脚本自动改IP、排队恢复保护并重启、删脚本）→ 等新IP上线。
    public partial class WShell
    {
        private WIpWizard _ipFlow;

        private Grid BuildIpPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _ipFlow = new WIpWizard(this, _settings, TargetFor,
                delegate { FleetStore.Save(_fleet); },        // 连接地址跟着新IP更新后落盘
                delegate { return !_closed; });               // 主窗关了就丢弃迟到回调
            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            AddCard(stack, StatusBanner(_ipFlow.StatusRow));
            stack.Children.Add(_ipFlow);
            return page;
        }
    }

    /// <summary>改静态IP流程面板：5 阶段，改完自动重启并恢复还原，最后按新IP确认上线。</summary>
    public class WIpWizard : Grid
    {
        private class StepUi
        {
            public FrameworkElement Row;
            public Border RowCard;      // 整行软底（执行中蓝 / 完成绿），与「安装四步」样式一致
            public Border Pill;
        }

        private readonly Window _owner;
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;
        private readonly Action _fleetChanged;
        private readonly Func<bool> _alive;

        /// <summary>整个流程面板的内容（参数 / 机器 / 阶段 / 日志 / 按钮），嵌进页面用。</summary>
        public readonly StackPanel Body;

        /// <summary>进度状态行（大号状态文字 + 空闲/执行中胶囊）：页面把它挂到页标题下方的醒目横幅里。</summary>
        public Grid StatusRow;

        private readonly List<Machine> _candidates = new List<Machine>();
        private readonly Dictionary<Machine, CheckBox> _checks = new Dictionary<Machine, CheckBox>();
        private readonly Dictionary<Machine, TextBox> _ipBoxes = new Dictionary<Machine, TextBox>();
        // 自动检查抓到的「当前IP」：按机器存（行重建时直接回显）
        private readonly Dictionary<Machine, string> _curIp = new Dictionary<Machine, string>();
        private readonly object _curIpLock = new object();
        private readonly Dictionary<Machine, TextBlock> _curIpLabels = new Dictionary<Machine, TextBlock>();
        private TextBlock _machineCount;
        private StackPanel _machineList;
        private TextBox _mask, _gw, _dns;
        private Border _inputCard1, _inputCard2;
        private WinButton _startButton, _cancelButton;
        private TextBox _log;
        private TextBlock _progressText;
        private Border _busyPill;

        private StepUi _s1, _s2, _s3, _s4, _s5;
        private StepUi _runningStep;
        private int _runDone = -1, _runTotal;
        private string _runLabel = "执行中";
        private FleetRunner _runner;
        private int _autoPhase = -1;
        private bool _stopAuto;
        private int _lastOk, _lastBad;

        private readonly HashSet<Machine> _alreadyOff = new HashSet<Machine>();
        private readonly object _alreadyOffLock = new object();
        // 连接地址原本是 IP、且已按新IP上线的机器：地址要跟着改并落盘
        private readonly List<Machine> _renamed = new List<Machine>();
        private readonly object _renamedLock = new object();

        // 开始执行时在 UI 线程拍下的参数快照（后台线程不能读控件）
        private Dictionary<Machine, string> _ipMap = new Dictionary<Machine, string>();
        private int _plen;
        private string _gwText = "";
        private string _dnsText = "";

        /// <summary>自动流程（含等待新IP上线间隙）是否正在执行：主窗用它拦截切页、关窗。</summary>
        public bool IsRunning { get { return _autoPhase >= 0 || (_runner != null && _runner.Running); } }

        public WIpWizard(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory,
            Action fleetChanged, Func<bool> alive)
        {
            _owner = owner;
            _settings = settings;
            _targetFactory = targetFactory;
            _fleetChanged = fleetChanged;
            _alive = alive;

            Body = new StackPanel();
            // 卡片间距统一由 AddCard 控制，卡内不再叠加底部边距
            Children.Add(Body);
            BuildFlow(Body);
        }

        /// <summary>切到本页时刷新候选机器：带总览勾选的机器（没勾就带全部，默认不预选）。新IP输入框预填当前连接地址（是 IP 时）。</summary>
        public void SetCandidates(List<Machine> machines, bool preselectChecked)
        {
            if (_runner != null && _runner.Running) return;
            _candidates.Clear();
            _candidates.AddRange(machines);
            _checks.Clear();
            _ipBoxes.Clear();
            _curIpLabels.Clear();
            _machineList.Children.Clear();
            foreach (Machine m in _candidates)
            {
                CheckBox chk = Wui.Check("");
                chk.IsChecked = preselectChecked;
                chk.Checked += delegate { UpdateMachineCount(); };
                chk.Unchecked += delegate { UpdateMachineCount(); };
                chk.VerticalAlignment = VerticalAlignment.Center;
                _checks[m] = chk;

                TextBox ip = Wui.Input();
                ip.Width = 160;
                ip.TextAlignment = TextAlignment.Center;
                // 预填：连接地址本身是 IP 直接用；否则用自动检查抓到的当前IP
                string known;
                if (IsIp(m.Name)) ip.Text = m.Name;
                else if (_curIp.TryGetValue(m, out known) && IsIp(known)) ip.Text = known;
                ip.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                ip.VerticalAlignment = VerticalAlignment.Center;
                _ipBoxes[m] = ip;

                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(chk);
                StackPanel nm = new StackPanel();
                nm.VerticalAlignment = VerticalAlignment.Center;
                nm.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                TextBlock t1 = Wui.Text(m.DisplayName, Wui.SizeBody, false, Wui.KText);
                t1.TextTrimming = TextTrimming.CharacterEllipsis;
                nm.Children.Add(t1);
                // 第二行：连接地址 + 当前IP（自动检查后回填，离线/查不到显示 未知）
                string cur;
                bool hasIp = _curIp.TryGetValue(m, out cur) && cur.Length > 0;
                TextBlock t2 = Wui.Text(m.Name + (hasIp ? "  ·  当前IP " + cur : ""), Wui.SizeTiny, false, Wui.KTextMut);
                t2.TextTrimming = TextTrimming.CharacterEllipsis;
                nm.Children.Add(t2);
                _curIpLabels[m] = t2;
                Grid.SetColumn(nm, 1);
                row.Children.Add(nm);
                Grid.SetColumn(ip, 2);
                row.Children.Add(ip);

                Border wrap = new Border();
                wrap.Padding = new Thickness(4, 3, 4, 3);
                wrap.Background = Brushes.Transparent;
                wrap.Cursor = System.Windows.Input.Cursors.Hand;
                wrap.MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
                {
                    // 点输入框不算切勾选
                    if (e.OriginalSource is TextBoxBase) return;
                    chk.IsChecked = chk.IsChecked != true;
                };
                wrap.Child = row;
                _machineList.Children.Add(wrap);
            }
            UpdateMachineCount();
        }

        private void BuildFlow(StackPanel body)
        {
            // ---------------- 网络参数卡
            StackPanel pBody;
            Border pCard = Wui.Card("网络参数（所有机器统一）", out pBody, null);
            Grid prow = new Grid();
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            prow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddLabel(prow, 0, "子网掩码");
            _mask = Wui.Input();
            _mask.Text = "255.255.255.0";
            _mask.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_mask, 1);
            prow.Children.Add(_mask);
            AddLabel(prow, 2, "默认网关");
            _gw = Wui.Input();
            _gw.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_gw, 3);
            prow.Children.Add(_gw);
            AddLabel(prow, 4, "DNS");
            _dns = Wui.Input();
            _dns.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(_dns, 5);
            prow.Children.Add(_dns);
            TextBlock dnsHint = Wui.Text("留空不改 DNS；多个用逗号分隔", Wui.SizeTiny, false, Wui.KTextMut);
            dnsHint.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            pBody.Children.Add(prow);
            pBody.Children.Add(dnsHint);
            body.Children.Add(pCard);
            _inputCard1 = pCard;

            // ---------------- 目标机器与新IP卡
            StackPanel mcBody;
            Border mcCard = Wui.Card("目标机器与新IP", out mcBody, null);
            Grid mcHead = new Grid();
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mcHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _machineCount = Wui.Text("已选 0 / 0 台", Wui.SizeCap, false, Wui.KAccent);
            _machineCount.VerticalAlignment = VerticalAlignment.Center;
            mcHead.Children.Add(_machineCount);
            StackPanel btns = Wui.HStack();
            btns.VerticalAlignment = VerticalAlignment.Center;
            WinButton gen = Wui.Button("按网关生成新IP");
            gen.Padding = new Thickness(10, 4, 10, 5);
            gen.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            gen.Click += delegate { AutoFillIp(); };
            btns.Children.Add(gen);
            WinButton all = Wui.Button("全选");
            all.Padding = new Thickness(10, 4, 10, 5);
            all.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            all.Click += delegate { SetAll(true); };
            btns.Children.Add(all);
            WinButton none = Wui.Button("全不选");
            none.Padding = new Thickness(10, 4, 10, 5);
            none.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            none.Click += delegate { SetAll(false); };
            btns.Children.Add(none);
            Grid.SetColumn(btns, 2);
            mcHead.Children.Add(btns);
            mcBody.Children.Add(mcHead);

            ScrollViewer mSv = new ScrollViewer();
            mSv.MaxHeight = 220;
            mSv.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            mSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _machineList = new StackPanel();
            Border mListCard = Wui.PanelCard(_machineList);
            mListCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            mSv.Content = mListCard;
            mcBody.Children.Add(mSv);
            body.Children.Add(mcCard);
            _inputCard2 = mcCard;

            // ---------------- 执行阶段卡
            StackPanel phBody;
            Border phCard = Wui.Card("执行阶段", out phBody, null);
            _s1 = MakePhase(1, "关闭保护（暂停还原）");
            _s2 = MakePhase(2, "重启机器");
            _s3 = MakePhase(3, "等待在线，确认保护已关");
            _s4 = MakePhase(4, "分发改IP脚本（改完自动重启）");
            _s5 = MakePhase(5, "等待新IP上线（完成）");
            StepUi[] rows = { _s1, _s2, _s3, _s4, _s5 };
            foreach (StepUi s in rows) phBody.Children.Add(s.Row);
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
            TextBlock tip = Wui.Wrap(Wui.Text("改完原IP失效；脚本会自动恢复还原保护并重启。", Wui.SizeTiny, false, Wui.KTextMut2));
            tip.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(tip);
            _cancelButton = Wui.Button("取消");
            _cancelButton.Padding = new Thickness(16, 7, 16, 8);
            _cancelButton.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _cancelButton.VerticalAlignment = VerticalAlignment.Center;
            _cancelButton.Click += delegate { OnCancelClick(); };
            Grid.SetColumn(_cancelButton, 1);
            foot.Children.Add(_cancelButton);
            _startButton = Wui.PrimaryButton("开始改IP");
            _startButton.Padding = new Thickness(20, 8, 20, 9);
            _startButton.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _startButton.VerticalAlignment = VerticalAlignment.Center;
            _startButton.Click += delegate { OnStartClick(); };
            Grid.SetColumn(_startButton, 2);
            foot.Children.Add(_startButton);
            body.Children.Add(foot);

            SetStatus(_s1, "等待", Wui.KTextMut);
            SetStatus(_s2, "等待", Wui.KTextMut);
            SetStatus(_s3, "等待", Wui.KTextMut);
            SetStatus(_s4, "等待", Wui.KTextMut);
            SetStatus(_s5, "等待", Wui.KTextMut);

            Loaded += delegate
            {
                Dispatcher.BeginInvoke(new Action(AutoCheck), DispatcherPriority.ApplicationIdle);
            };
        }

        private static void AddLabel(Grid g, int col, string text)
        {
            TextBlock l = Wui.Text(text, Wui.SizeBody, false, Wui.KText);
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(l, col);
            g.Children.Add(l);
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

        // ------------------------------------------------------------ 选择 / 生成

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

        /// <summary>按网关前缀 + 当前IP尾号批量生成新IP（网关没填就用各自当前IP的前三段；查不到IP的按顺序编号）。</summary>
        private void AutoFillIp()
        {
            string gw = _gw.Text.Trim();
            string gwPrefix = IsIp(gw) ? Prefix3(gw) : "";
            int seq = 2;
            foreach (Machine m in _candidates)
            {
                TextBox b;
                if (!_ipBoxes.TryGetValue(m, out b)) continue;
                string old = m.Name;
                lock (_curIpLock)
                {
                    string ip;
                    if (_curIp.TryGetValue(m, out ip) && IsIp(ip)) old = ip;   // 优先用查到的真实IP
                }
                string tail;
                string prefix = gwPrefix;
                if (IsIp(old))
                {
                    tail = old.Substring(old.LastIndexOf('.') + 1);
                    if (prefix.Length == 0) prefix = Prefix3(old);
                }
                else
                {
                    tail = seq.ToString();
                    seq++;
                }
                if (prefix.Length > 0) b.Text = prefix + tail;
            }
        }

        // ------------------------------------------------------------ 校验

        private static bool IsIp(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string[] p = text.Trim().Split('.');
            if (p.Length != 4) return false;
            foreach (string s in p)
            {
                int n;
                if (!int.TryParse(s, out n) || n < 0 || n > 255) return false;
            }
            return true;
        }

        private static string Prefix3(string ip)
        {
            int i = ip.LastIndexOf('.');
            return i > 0 ? ip.Substring(0, i + 1) : "";
        }

        /// <summary>掩码 → 前缀长度（255.255.255.0 → 24）；无效返回 -1。1 必须全在高位（出现 0 之后不能再出现 1）。</summary>
        private static int MaskToPrefix(string mask)
        {
            if (!IsIp(mask)) return -1;
            int bits = 0;
            bool zeroSeen = false;
            foreach (string s in mask.Split('.'))
            {
                int v = int.Parse(s);
                for (int i = 7; i >= 0; i--)
                {
                    if ((v & (1 << i)) != 0)
                    {
                        if (zeroSeen) return -1;   // 0 后面又出现 1：不是合法掩码
                        bits++;
                    }
                    else zeroSeen = true;
                }
            }
            return bits >= 1 && bits <= 32 ? bits : -1;
        }

        // ------------------------------------------------------------ 开始 / 阶段

        private void OnStartClick()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            int plen = MaskToPrefix(_mask.Text.Trim());
            if (plen < 0) { Wui.Message(_owner, "提示", "子网掩码格式不对，例：255.255.255.0"); return; }
            string gw = _gw.Text.Trim();
            if (gw.Length > 0 && !IsIp(gw)) { Wui.Message(_owner, "提示", "默认网关格式不对：" + gw); return; }
            string dns = _dns.Text.Trim().Replace('，', ',').Replace(' ', ',');
            if (dns.Length > 0)
            {
                foreach (string part in dns.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    if (!IsIp(part)) { Wui.Message(_owner, "提示", "DNS 格式不对：" + part); return; }
            }

            Dictionary<Machine, string> map = new Dictionary<Machine, string>();
            foreach (Machine m in t)
            {
                TextBox b;
                string ip = _ipBoxes.TryGetValue(m, out b) ? b.Text.Trim() : "";
                if (!IsIp(ip))
                {
                    Wui.Message(_owner, "提示", "「" + m.DisplayName + "」的新IP没填或格式不对：" + (ip.Length > 0 ? ip : "（空）"));
                    return;
                }
                map[m] = ip;
            }

            // 确认（列出前 6 台的改动，其余合并计数）
            System.Text.StringBuilder plan = new System.Text.StringBuilder();
            int shown = 0;
            foreach (Machine m in t)
            {
                if (shown < 6)
                {
                    string cur;
                    string from = _curIp.TryGetValue(m, out cur) && IsIp(cur) ? cur : m.Name;
                    plan.AppendLine("  " + m.DisplayName + "：" + from + " → " + map[m]);
                }
                shown++;
            }
            if (t.Count > 6) plan.AppendLine("  …等 " + t.Count + " 台");
            string text =
                "将自动执行 5 个阶段（中途不再确认）：关保护 → 重启 → 等在线 → 改IP并自动重启 → 等新IP上线，目标 " + t.Count + " 台。\r\n" +
                plan.ToString() +
                "改完原IP失效（按机器名连接的不受影响）；脚本会自动恢复还原保护。机器离线约 2–3 分钟。\r\n\r\n" +
                "确认开始？";
            if (!Wui.Confirm(_owner, "开始改静态IP", text)) return;

            // 参数快照：后台线程一律用快照，不碰控件
            _ipMap = map;
            _plen = plen;
            _gwText = gw;
            _dnsText = dns;

            _stopAuto = false;
            lock (_alreadyOffLock) _alreadyOff.Clear();
            lock (_renamedLock) _renamed.Clear();
            LogLine("自动流程开始：目标 " + t.Count + " 台，依次执行 5 个阶段。");
            RunPhase(0);
        }

        private void RunPhase(int idx)
        {
            _autoPhase = idx;
            if (idx == 0)
                RunStep("关闭保护", delegate(Machine m) { return EnsureProtectionOff(m); }, _s1, delegate { AfterPhase(0); });
            else if (idx == 1)
                RunStep("重启", delegate(Machine m) { return RestartUnlessAlreadyOff(m); }, _s2, delegate { AfterPhase(1); });
            else if (idx == 2)
                RunStep("等待在线", delegate(Machine m) { return WaitReady(m); }, _s3, delegate { AfterPhase(2); });
            else if (idx == 3)
                DoSetIp(delegate { AfterPhase(3); });
            else if (idx == 4)
                RunStep("等待新IP上线", delegate(Machine m) { return WaitNewIp(m); }, _s5, delegate { AfterPhase(4); });
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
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
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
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
                    if (title == "关闭保护" && m.State != null && m.State.Ok) m.State.FilterNext = false;
                    if (title == "重启") m.State = null;
                }
                else
                {
                    m.LastError = Wui.Short(r.All, 200);
                }
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0)
                {
                    ok++;
                    LogLine("  √ " + m.Name + "：" + title + (title == "等待在线" || title == "等待新IP上线" ? " 确认完成" : " 已执行"));
                }
                else
                {
                    bad++;
                    LogLine("  × " + m.Name + "：" + m.LastError);
                }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);   // 自动流程未结束时保持输入区锁定（阶段间隙不能改选）
                _runningStep = null;
                if (_stopAuto) SetStatus(step, "已取消", Wui.KAmber);
                else SetStatus(step, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine(title + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                _lastOk = ok;
                _lastBad = bad;
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        private void AfterPhase(int idx)
        {
            if (_stopAuto) { StopAuto("已取消"); return; }
            if (_lastBad > 0) { StopAuto("阶段失败"); return; }
            if (idx >= 4) { FinishAuto(); return; }
            RunPhase(idx + 1);
        }

        /// <summary>阶段 1：本来就在暂停还原的机器跳过关闭保护和重启。</summary>
        private UwfResult EnsureProtectionOff(Machine m)
        {
            PostLog("  · 正在确认 " + m.Name + " 是否已经在暂停还原…");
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

        /// <summary>阶段 2：已暂停还原的机器不用重启。</summary>
        private UwfResult RestartUnlessAlreadyOff(Machine m)
        {
            lock (_alreadyOffLock)
            {
                if (_alreadyOff.Contains(m))
                {
                    PostLog("  · " + m.Name + " 已在暂停还原，跳过重启。");
                    return SkipResult("已在暂停还原，跳过重启");
                }
            }
            return Remote.Action(TargetFor(m), "restart", m.State);
        }

        /// <summary>阶段 3：等机器重启回来并确认保护已关（没装 UWF / 维修模式也算就绪）。</summary>
        private UwfResult WaitReady(Machine m)
        {
            UwfResult r = new UwfResult();
            r.Command = "等待在线并确认保护已关闭";
            Func<bool> cancelled = delegate { return _runner != null && _runner.Cancelled; };
            for (int attempt = 1; attempt <= 14; attempt++)
            {
                if (cancelled()) { r.ExitCode = 1; r.StdErr = "已取消"; return r; }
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
                System.Threading.Thread.Sleep(15000);
            }
            r.ExitCode = 1;
            r.StdErr = "等待超时（约 7 分钟）：机器一直离线或保护未关闭";
            return r;
        }

        /// <summary>阶段 4：逐台写改IP脚本并启动（脚本自己改IP、排队恢复保护、重启、删脚本）。</summary>
        private void DoSetIp(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            SetStatusRunning(_s4);
            SetButtons(false);
            LogLine("开始分发改IP脚本：" + targets.Count + " 台。");
            ShowBusy("正在分发脚本", "正在把改IP脚本分发到 " + targets.Count + " 台计算机。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在分发脚本：" + m.Name + "…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                UwfResult r = Remote.SetStaticIp(TargetFor(m), _ipMap[m], _plen, _gwText, _dnsText);
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                if (r.Ok) m.State = null;   // 即将改IP重启，旧状态作废
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：脚本已下发，将自动改IP并重启"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                _runningStep = null;
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("分发脚本结束：成功 " + ok + " 台，失败 " + bad + " 台。机器重启后会以新IP上线。");
                _lastOk = ok;
                _lastBad = bad;
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        /// <summary>阶段 5：按新IP等机器上线；连接地址原本是 IP 的机器自动改成新IP并落盘。</summary>
        private UwfResult WaitNewIp(Machine m)
        {
            string ip = _ipMap[m];
            RemoteTarget nt = _targetFactory(m);
            nt.Host = ip;
            UwfResult r = new UwfResult();
            r.Command = "等待新IP上线：" + ip;
            Func<bool> cancelled = delegate { return _runner != null && _runner.Cancelled; };
            bool wasIp = IsIp(m.Name);
            for (int attempt = 1; attempt <= 24; attempt++)
            {
                if (cancelled()) { r.ExitCode = 1; r.StdErr = "已取消"; return r; }
                RemoteState st = Remote.Query(nt, 15000);
                m.State = st;
                m.LastSeen = DateTime.Now;
                if (st != null && st.Ok)
                {
                    m.StatusText = "正常";
                    if (wasIp && !string.Equals(m.Name, ip, StringComparison.OrdinalIgnoreCase))
                    {
                        lock (_renamedLock)
                        {
                            if (!_renamed.Contains(m)) _renamed.Add(m);
                            m.Name = ip;
                        }
                    }
                    return r;
                }
                m.StatusText = "失败";
                if (attempt == 1) PostLog("  · " + m.Name + " 新IP " + ip + " 还没上线，继续等待…");
                System.Threading.Thread.Sleep(12000);
            }
            r.ExitCode = 1;
            r.StdErr = "等待超时（约 8 分钟）：新IP " + ip + " 没上线（改IP可能失败，详见学生机 C:\\Users\\Public\\UWFtool\\ip\\ip_change.log）";
            return r;
        }

        private void FinishAuto()
        {
            _autoPhase = -1;
            SetButtons(true);
            int renamed = SaveRenamed();
            LogLine("改IP流程全部完成：成功 " + _lastOk + " 台，失败 " + _lastBad + " 台。");
            Wui.Message(_owner, "改IP完成",
                (renamed > 0 ? "机器清单里 " + renamed + " 台的连接地址已同步更新为新IP。\r\n" : "") +
                "学生机已回到保护状态，以后按新IP连接。");
        }

        private void StopAuto(string why)
        {
            int stopped = _autoPhase;
            _autoPhase = -1;
            StepUi[] all = { _s1, _s2, _s3, _s4, _s5 };
            for (int i = stopped + 1; i < all.Length; i++) SetStatus(all[i], "已停止", Wui.KTextMut);
            SetButtons(true);
            SaveRenamed();
            LogLine("自动流程停止（" + why + "）：第 " + (stopped + 1) + " 个阶段之后的操作没有执行。");
            if (why == "阶段失败")
            {
                Wui.Message(_owner, "流程已停止",
                    "有 " + _lastBad + " 台失败，自动流程已停止，后续阶段不会执行。\r\n\r\n" +
                    "可在下方日志查看失败原因；处理后再点「开始改IP」。\r\n" +
                    "已下发脚本的机器会照常改IP并重启，不会因此中断。");
            }
        }

        /// <summary>把已按新IP上线的机器连接地址落盘（UI 线程调用）。返回改名的台数。</summary>
        private int SaveRenamed()
        {
            int n;
            lock (_renamedLock)
            {
                n = _renamed.Count;
                _renamed.Clear();
            }
            if (n == 0) return 0;
            LogLine("已把 " + n + " 台机器的连接地址更新为新IP并保存到机器清单。");
            if (_fleetChanged != null)
            {
                try { _fleetChanged(); }
                catch (Exception ex) { Log.Warn("保存机器清单失败：" + ex.Message); }
            }
            return n;
        }

        private static UwfResult SkipResult(string note)
        {
            UwfResult r = new UwfResult();
            r.Command = note;
            r.StdOut = note;
            return r;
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

        // ------------------------------------------------------------ 自动检查 / 日志 / 状态

        /// <summary>进页面自动查一遍在线状态，顺带抓每台机器的当前IP（不锁输入区）。</summary>
        private void AutoCheck()
        {
            if (_runner != null && _runner.Running) return;
            if (_candidates.Count == 0) return;
            List<Machine> targets = new List<Machine>(_candidates);
            _runLabel = "检测中";
            ShowBusy("正在检查机器在线状态", "正在连接 " + targets.Count + " 台计算机。", targets.Count);
            LogLine("自动检查在线状态与当前IP：" + targets.Count + " 台。");
            int online = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = _settings.Parallel;
            _runner.Work = delegate(Machine m)
            {
                RemoteState st = Remote.Query(TargetFor(m), 20000);
                m.State = st;
                m.StatusText = st.Ok ? "正常" : "失败";
                m.LastError = st.Ok ? "" : st.Error;
                m.LastSeen = DateTime.Now;
                string ip = "";
                if (st.Ok) ip = Remote.QueryIp(TargetFor(m));   // 离线 / 读不到都留空
                lock (_curIpLock) _curIp[m] = ip;
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.State == null || !m.State.Ok) return;
                online++;
                string ip;
                bool got = _curIp.TryGetValue(m, out ip) && ip.Length > 0;
                TextBlock lb;
                if (_curIpLabels.TryGetValue(m, out lb))
                    lb.Text = m.Name + (got ? "  ·  当前IP " + ip : "  ·  当前IP 未知");
                TextBox b;
                // 新IP没填时用当前IP预填（是机器名连接的机器也能直接看到要改的地址）
                if (got && _ipBoxes.TryGetValue(m, out b) && b.Text.Trim().Length == 0) b.Text = ip;
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                _runLabel = "执行中";
                SetStatus(_s1, "在线 " + online + " / " + targets.Count + " 台",
                          online == targets.Count ? Wui.KGreen : Wui.KAmber);
                LogLine("检查结束：在线 " + online + " 台，共 " + targets.Count + " 台。");
                CloseBusy();
            };
            _runner.Start(targets);
        }

        private void LogLine(string text)
        {
            if (_log == null) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            _log.ScrollToEnd();
            Log.Info("[改IP] " + text);
        }

        private void PostLog(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate { LogLine(text); }));
        }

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

        private void SetProgressActivity(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate { _progressText.Text = text; }));
        }

        /// <summary>阶段进入执行态：Pill 变成 [◐旋转][执行中 0/N]。</summary>
        private void SetStatusRunning(StepUi step)
        {
            if (step == null || step.Pill == null) return;
            TextBlock t = step.Pill.Tag as TextBlock;
            if (t == null) return;
            // t 可能还嵌在上一轮旋转指示的 StackPanel 里，先摘出来再挂进新的指示条（否则报“已是逻辑子元素”）
            Panel host = t.Parent as Panel;
            if (host != null) host.Children.Remove(t);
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

        private void SetStatus(StepUi step, string text, string colorKey)
        {
            if (step == null || step.Pill == null) return;
            TextBlock t = step.Pill.Tag as TextBlock;
            // 撤掉旋转指示：先把 t 从旧容器摘出来，再挂回 Pill（FleetRunner.Finished 里的异常会被吞，流程会卡死）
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
            Wui.PhaseRowBg(step.RowCard, colorKey);
        }

        private void SetButtons(bool enabled)
        {
            if (_startButton != null) _startButton.IsEnabled = enabled;
            // 执行期间整张输入卡变灰：机器勾选、新IP、网络参数都不能改
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
            if (_inputCard2 != null) _inputCard2.IsEnabled = enabled;
        }
    }
}
