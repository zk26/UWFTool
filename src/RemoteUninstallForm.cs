using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace UwfTeacher
{
    /// <summary>
    /// 远程卸载向导：先扫描所选机器上已安装的程序（读卸载注册表，不碰 Win32_Product），
    /// 勾选要卸载的程序后走与远程安装一致的流程：关闭保护 → 重启 → 等上线 → 远程卸载 → 恢复还原 → 重启生效。
    /// </summary>
    public class RemoteUninstallForm : Form
    {
        private readonly List<Machine> _candidates;
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;

        private CheckedListBox _list;
        private TextBox _log;
        private Label _progressText;
        private int _finishedTargets;
        private Button _scanButton;
        private Label _scanStatus;
        private Label _selectedAppsLabel;
        private TextBox _filter;
        private ListView _apps;
        private CheckBox _silent;         // 静默卸载：按卸载命令类型自动补参数
        private TextBox _extraArgs;       // 附加参数（可选）：识别不出类型时的备用出口
        private CheckBox _wait;           // 等待卸载完成（不勾就只提交命令）

        // 扫描结果：每台机器的程序清单 → 按程序名聚合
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

        // 卸载模式：「已安装程序」（默认） / 「便携版（目录）」双模式
        private RadioButton _modeInstalled, _modePort;
        private Panel _portRow;           // 便携版：学生机目录输入行
        private TextBox _portDir;         // 学生机上的便携版目录完整路径
        private Label _portHint;          // 便携版模式说明行
        private readonly List<Control> _installedOnly = new List<Control>();  // 已安装程序模式专属控件（切模式整体隐藏）

        private StepUi _s1, _s2, _s3, _s4, _s5, _s6;
        private FleetRunner _runner;
        private BusyForm _busy;
        private string _lastDone = "";

        // 单屏布局：机器计数、执行状态 Pill、底部主按钮 / 取消键
        private Label _machineCount;
        private Pill _busyPill;
        private Button _startButton, _cancelButton;

        // 自动流程：点「开始卸载」后 6 个阶段自动顺序执行；_flowCancel 为取消标记，
        // _stageBad 记录刚结束阶段的失败台数；_onlineReady/_onlineGuarded 记录检测在线结果
        private bool _flowRunning;
        private bool _flowCancel;
        private int _stageBad;
        private bool _onlineReady;
        private int _onlineGuarded;

        // 阶段行控件：阶段名 + 状态 Pill + 明细文字（SetStatus 仍写 Status，语义不变）
        private class StepUi
        {
            public Panel Row;
            public Label Name;
            public Pill State;
            public Label Status;
        }

        public RemoteUninstallForm(List<Machine> machines, AppSettings settings, Func<Machine, RemoteTarget> targetFactory)
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            _candidates = new List<Machine>(machines);
            _settings = settings;
            _targetFactory = targetFactory;

            Text = "远程卸载向导";
            Font = Ui.F9;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1000, 930);
            MinimumSize = new Size(920, 850);
            MinimizeBox = false;
            BackColor = Ui.Bg;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.Padding = new Padding(20, 16, 20, 12);
            root.BackColor = Ui.Bg;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));   // 标题 + 一行说明
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));  // 目标机器
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // 已装程序
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 232));  // 执行阶段（6 行状态）
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));  // 日志
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));   // 底部动作条
            Controls.Add(root);

            // 顶部：标题 + 一行说明
            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(0, 0, 0, 12);
            header.BackColor = Ui.Bg;
            header.Size = new Size(960, 28);
            Label title = Ui.L("远程卸载向导", Ui.F14B, Ui.TextColor);
            title.Location = new Point(0, 4);
            header.Controls.Add(title);
            Label intro = Ui.Wrap("先扫描已装程序并勾选要卸载的，点「开始卸载」自动执行 6 个阶段；执行中点「取消」会在当前阶段结束后停止。", Ui.F85, Ui.Muted);
            intro.Location = new Point(150, 10);
            intro.Size = new Size(810, 18);
            intro.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            header.Controls.Add(intro);
            root.Controls.Add(header, 0, 0);

            // 目标机器
            RoundedPanel machinePanel = new RoundedPanel();
            machinePanel.Dock = DockStyle.Fill;
            machinePanel.Margin = new Padding(0, 0, 0, 12);
            machinePanel.Size = new Size(960, 130);

            Label ml = Ui.L("目标机器", Ui.F10B, Ui.TextColor);
            ml.Location = new Point(16, 6);
            machinePanel.Controls.Add(ml);

            _machineCount = Ui.L("已选 0 / 0 台", Ui.F85, Ui.Accent);
            _machineCount.Location = new Point(92, 10);
            machinePanel.Controls.Add(_machineCount);

            FlowLayoutPanel mb = new FlowLayoutPanel();
            mb.FlowDirection = FlowDirection.LeftToRight;
            mb.WrapContents = false;
            mb.AutoSize = true;
            mb.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            mb.BackColor = Ui.CardBg;
            mb.Margin = new Padding(0);
            mb.Location = new Point(750, 2);
            mb.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Button all = Ui.B("全选");
            all.Width = 56;
            all.Height = 28;
            all.Click += delegate { for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, true); };
            Button none = Ui.B("全不选");
            none.Width = 70;
            none.Height = 28;
            none.Click += delegate { for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, false); };
            Button invert = Ui.B("反选");
            invert.Width = 56;
            invert.Height = 28;
            invert.Click += delegate { for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, !_list.GetItemChecked(i)); };
            mb.Controls.Add(all);
            mb.Controls.Add(none);
            mb.Controls.Add(invert);
            machinePanel.Controls.Add(mb);

            _list = new CheckedListBox();
            _list.Font = Ui.F9;
            _list.CheckOnClick = true;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.ItemHeight = 30;
            _list.Location = new Point(16, 32);
            _list.Size = new Size(928, 92);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            foreach (Machine m in _candidates)
            {
                string text = m.Name + (m.Group.Length > 0 ? "  ·  " + m.Group : "");
                int idx = _list.Items.Add(text);
                _list.SetItemChecked(idx, true);
            }
            _list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                // 构造期间 SetItemChecked 也会触发本事件，此时窗体句柄还没建立，不能 BeginInvoke
                if (!IsHandleCreated) return;
                try { BeginInvoke((MethodInvoker)delegate { RefreshStepState(); UpdateMachineCount(); }); }
                catch (InvalidOperationException) { }
            };
            machinePanel.Controls.Add(_list);
            root.Controls.Add(machinePanel, 0, 1);

            // 已装程序：扫描 / 筛选 / 程序列表勾选 / 卸载选项，整体收进本屏
            RoundedPanel appsPanel = new RoundedPanel();
            appsPanel.Dock = DockStyle.Fill;
            appsPanel.Margin = new Padding(0, 0, 0, 12);
            appsPanel.Size = new Size(960, 320);
            BuildScanControls(appsPanel);
            root.Controls.Add(appsPanel, 0, 2);

            // 执行阶段：6 行状态列（关还原 → 重启 → 等在线 → 卸载 → 恢复还原 → 重启生效）
            RoundedPanel stagePanel = new RoundedPanel();
            stagePanel.Dock = DockStyle.Fill;
            stagePanel.Margin = new Padding(0, 0, 0, 12);
            stagePanel.Size = new Size(960, 220);
            Label sl = Ui.L("执行阶段", Ui.F10B, Ui.TextColor);
            sl.Location = new Point(16, 6);
            stagePanel.Controls.Add(sl);
            _s1 = MakeStage(1, "关还原", "排队关闭学生机的 UWF 保护，重启后才生效；卸完必须恢复还原。");
            _s2 = MakeStage(2, "重启", "让关闭保护生效；重启后机器离线 1–2 分钟。");
            _s3 = MakeStage(3, "等在线", "确认所有机器在线且保护已关闭，才能开始卸载。");
            _s4 = MakeStage(4, "卸载", "还没有扫描：先点「扫描已安装程序」，再勾选要卸载的程序。");
            _s5 = MakeStage(5, "恢复还原", "重新开启 UWF 保护：重启后卸掉的软件不会再回来。");
            _s6 = MakeStage(6, "重启生效", "最后一步：重启让恢复保护生效，全部完成。");
            StepUi[] stages = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = 0; i < stages.Length; i++)
            {
                stages[i].Row.Location = new Point(16, 34 + i * 30);
                stages[i].Row.Size = new Size(928, 28);
                stagePanel.Controls.Add(stages[i].Row);
            }
            root.Controls.Add(stagePanel, 0, 3);

            // 执行日志
            RoundedPanel logPanel = new RoundedPanel();
            logPanel.Dock = DockStyle.Fill;
            logPanel.Margin = new Padding(0, 0, 0, 12);
            logPanel.Size = new Size(960, 88);
            logPanel.Padding = new Padding(12, 8, 12, 12);
            _log = new TextBox();
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Ui.CardBg;
            _log.Font = Ui.Mono;
            _log.Dock = DockStyle.Fill;
            logPanel.Controls.Add(_log);
            root.Controls.Add(logPanel, 0, 4);

            // 底部动作条：左侧进度文字 + 执行 Pill，右侧「开始卸载」主按钮 + 取消
            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.Margin = new Padding(0);
            footer.BackColor = Ui.Bg;
            footer.Size = new Size(960, 48);
            _progressText = Ui.L("就绪", Ui.F9, Ui.TextColor);
            _progressText.AutoSize = false;
            _progressText.Location = new Point(0, 14);
            _progressText.Size = new Size(560, 20);
            _progressText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            footer.Controls.Add(_progressText);
            _busyPill = new Pill("空闲");
            _busyPill.Update("空闲", Ui.TextColor, Ui.SoftGray, Ui.MutedLight, 64);
            _busyPill.Location = new Point(680, 11);
            _busyPill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            footer.Controls.Add(_busyPill);
            _cancelButton = Ui.B("取消");
            _cancelButton.Size = new Size(80, 32);
            _cancelButton.Location = new Point(752, 8);
            _cancelButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _cancelButton.Click += delegate
            {
                // 未开始直接关窗；流程执行中则请求取消，当前阶段结束后停止
                if (!_flowRunning) { Close(); return; }
                _flowCancel = true;
                if (_runner != null && _runner.Running) _runner.Cancel();
            };
            footer.Controls.Add(_cancelButton);
            _startButton = Ui.B("开始卸载", true);
            _startButton.Size = new Size(120, 36);
            _startButton.Location = new Point(840, 6);
            _startButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _startButton.Click += delegate { StartFlow(); };
            footer.Controls.Add(_startButton);
            footer.Resize += delegate
            {
                _progressText.Size = new Size(Math.Max(200, footer.ClientSize.Width - 300), 20);
            };
            root.Controls.Add(footer, 0, 5);

            LogLine("向导已就绪，共 " + _candidates.Count + " 台计算机。先点“扫描已安装程序”。");
            SetStatus(_s1, "未开始", Ui.Muted);
            SetStatus(_s2, "未开始", Ui.Muted);
            SetStatus(_s3, "未开始", Ui.Muted);
            SetStatus(_s4, "待扫描", Ui.Muted);
            SetStatus(_s5, "未开始", Ui.Muted);
            SetStatus(_s6, "未开始", Ui.Muted);
            UpdateMachineCount();

            // 打开向导就自动查一遍机器现状：已经关过保护的不再让你从第 1 步点起
            Shown += delegate(object s, EventArgs e)
            {
                try { BeginInvoke((MethodInvoker)delegate { AutoCheckState(); }); }
                catch (InvalidOperationException) { }
            };

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (_runner != null && _runner.Running)
                {
                    if (MessageBox.Show(this, "还有任务在执行，确定关闭吗？", "关闭向导", MessageBoxButtons.YesNo,
                                        MessageBoxIcon.Warning) == DialogResult.No)
                    {
                        e.Cancel = true;
                        return;
                    }
                    _runner.Cancel();
                }
            };
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
        }

        /// <summary>创建一行执行阶段：阶段名 + 状态 Pill + 明细文字。</summary>
        private StepUi MakeStage(int number, string name, string detail)
        {
            Panel row = new Panel();
            row.BackColor = Ui.CardBg;

            Label n = Ui.L(number + "  " + name, Ui.F9B, Ui.TextColor);
            n.AutoSize = false;
            n.Location = new Point(0, 6);
            n.Size = new Size(150, 18);
            row.Controls.Add(n);

            Pill p = new Pill("等待");
            p.Update("等待", Ui.TextColor, Ui.SoftGray, Ui.MutedLight, 64);
            p.Location = new Point(152, 1);
            row.Controls.Add(p);

            Label st = Ui.Wrap(detail, Ui.F85, Ui.Muted);
            st.Location = new Point(232, 6);
            st.Size = new Size(690, 18);
            st.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            row.Controls.Add(st);

            StepUi ui = new StepUi();
            ui.Row = row;
            ui.Name = n;
            ui.State = p;
            ui.Status = st;
            return ui;
        }

        // ---------------------------------------------------------------- 自动流程

        /// <summary>「开始卸载」：校验 → 一次性合并确认 → 自动顺序执行 6 个阶段（按模式分派第 4 阶段）。</summary>
        private void StartFlow()
        {
            if (_flowRunning) return;
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }

            bool portable = _modePort.Checked;
            string portDir = "";
            List<AppEntry> chosen;
            if (portable)
            {
                // 便携版：目录非空、格式像学生机上的绝对路径（含盘符或 \\ 开头）
                portDir = (_portDir.Text ?? "").Trim().TrimEnd('\\', '/');
                if (portDir.Length == 0)
                {
                    MessageBox.Show(this, "请填写学生机上的便携版目录完整路径（如 D:\\绿色软件\\XXX）。");
                    return;
                }
                if (!LooksLikeAbsolutePath(portDir))
                {
                    MessageBox.Show(this, "目录必须填写学生机上的完整绝对路径：含盘符（如 D:\\绿色软件\\XXX）或以 \\\\ 开头的 UNC 路径。");
                    return;
                }
                if (!ConfirmPortableFlow(targets, portDir)) return;
            }
            else
            {
                chosen = SelectedApps();
                if (!_scanned || chosen.Count == 0) { MessageBox.Show(this, "请先扫描并勾选要卸载的程序。"); return; }
                if (!ConfirmFlow(targets, chosen)) return;
            }

            _flowRunning = true;
            _flowCancel = false;
            SetButtons(false);
            ResetStages();

            // 阶段 1：关还原（暂停还原）
            RunStep("暂停还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "disable", m.State); }, _s1);
            if (!StagePassed(_s1, "暂停还原")) { EndFlow(); return; }

            // 阶段 2：重启所选机器
            RunStep("重启", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s2);
            if (!StagePassed(_s2, "重启")) { EndFlow(); return; }

            // 阶段 3：等机器回到在线（自动重试，可取消）
            if (!WaitOnlineStage()) { EndFlow(); return; }

            // 阶段 4：按模式分派——便携版删除整个目录 / 已安装程序走原卸载流程
            if (portable)
            {
                DoPortableUninstall(targets, portDir);
                if (!StagePassed(_s4, "删除便携版目录")) { EndFlow(); return; }
            }
            else
            {
                DoUninstall();
                if (!StagePassed(_s4, "远程卸载")) { EndFlow(); return; }
            }

            // 阶段 5：恢复还原
            RunStep("恢复还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "enable", m.State); }, _s5);
            if (!StagePassed(_s5, "恢复还原")) { EndFlow(); return; }

            // 阶段 6：重启生效
            RunStep("重启生效", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s6);
            if (!StagePassed(_s6, "重启生效")) { EndFlow(); return; }

            EndFlow();
        }

        /// <summary>把 6 个阶段的状态 Pill 与明细复位为等待。</summary>
        private void ResetStages()
        {
            SetStatus(_s1, "未开始", Ui.Muted);
            SetStatus(_s2, "未开始", Ui.Muted);
            SetStatus(_s3, "未开始", Ui.Muted);
            SetStatus(_s4, _modePort.Checked ? "待执行" : (_scanned ? "待执行" : "待扫描"), Ui.Muted);
            SetStatus(_s5, "未开始", Ui.Muted);
            SetStatus(_s6, "未开始", Ui.Muted);
        }

        /// <summary>阶段收尾：用户取消或该阶段有失败都返回 false，让流程停下。</summary>
        private bool StagePassed(StepUi step, string title)
        {
            if (IsDisposed) return false;
            if (HandleBusyCancelled(title, step)) return false;
            if (_flowCancel)
            {
                SetStatus(step, "已取消", Ui.Amber);
                LogLine("已取消：自动流程在「" + title + "」之后停止。");
                return false;
            }
            if (_stageBad > 0)
            {
                MessageBox.Show(this,
                    "「" + title + "」阶段有 " + _stageBad + " 台失败，自动流程已停止。\r\n\r\n" +
                    "详情见日志；处理后可以重新点「开始卸载」。", "流程已停止",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        /// <summary>阶段 3：反复检测在线，直到全部在线且保护已关闭；期间可取消。</summary>
        private bool WaitOnlineStage()
        {
            for (int attempt = 1; attempt <= 20; attempt++)
            {
                _onlineReady = false;
                _onlineGuarded = 0;
                CheckOnline(false);
                if (IsDisposed) return false;
                if (HandleBusyCancelled("检测在线状态", _s3)) return false;
                if (_flowCancel) { SetStatus(_s3, "已取消", Ui.Amber); return false; }
                if (_onlineReady) return true;
                if (_onlineGuarded > 0)
                {
                    // CheckOnline 已经弹窗说明“保护还没关闭”，这里直接停下
                    SetStatus(_s3, "仍有 " + _onlineGuarded + " 台在保护，已停止", Ui.Amber);
                    return false;
                }
                if (attempt == 20)
                {
                    SetStatus(_s3, "等待超时，已停止", Ui.Amber);
                    MessageBox.Show(this,
                        "等待机器上线超时：多轮检测后仍未全部在线，自动流程已停止。\r\n\r\n" +
                        "请确认这些机器已开机、网络可达后，重新点「开始卸载」。", "等在线超时",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                SetStatus(_s3, "还有机器未上线，20 秒后自动重试（第 " + attempt + " / 20 次）", Ui.Accent);
                if (!SleepCancellable(20))
                {
                    if (!IsDisposed) SetStatus(_s3, "已取消", Ui.Amber);
                    return false;
                }
            }
            return false;
        }

        /// <summary>流程阶段之间的可取消等待（每 0.5 秒检查一次取消标记）。</summary>
        private bool SleepCancellable(int seconds)
        {
            for (int i = 0; i < seconds * 2; i++)
            {
                if (_flowCancel || IsDisposed) return false;
                System.Threading.Thread.Sleep(500);
                Application.DoEvents();
            }
            return !_flowCancel && !IsDisposed;
        }

        /// <summary>流程结束（完成 / 取消 / 失败都要走）：解锁界面。</summary>
        private void EndFlow()
        {
            _flowRunning = false;
            _flowCancel = false;
            SetButtons(true);
        }

        private void UpdateMachineCount()
        {
            if (_machineCount == null || _machineCount.IsDisposed) return;
            _machineCount.Text = "已选 " + Checked().Count + " / " + _candidates.Count + " 台";
        }

        /// <summary>已装程序卡：扫描 / 筛选 / 程序列表勾选 / 卸载选项，全部收进本屏。</summary>
        private void BuildScanControls(Panel host)
        {
            Label t = Ui.L("已装程序", Ui.F10B, Ui.TextColor);
            t.Location = new Point(16, 8);
            host.Controls.Add(t);

            // 模式单选行：已安装程序（默认） / 便携版（目录）
            _modeInstalled = new RadioButton();
            _modeInstalled.Text = "已安装程序";
            _modeInstalled.Font = Ui.F9;
            _modeInstalled.AutoSize = true;
            _modeInstalled.Checked = true;
            _modeInstalled.Location = new Point(110, 10);
            host.Controls.Add(_modeInstalled);

            _modePort = new RadioButton();
            _modePort.Text = "便携版（目录）";
            _modePort.Font = Ui.F9;
            _modePort.AutoSize = true;
            _modePort.Location = new Point(250, 10);
            host.Controls.Add(_modePort);
            _modeInstalled.CheckedChanged += delegate { ApplyUninstallMode(); };
            _modePort.CheckedChanged += delegate { ApplyUninstallMode(); };

            _scanButton = Ui.B("扫描已安装程序", true);
            _scanButton.Size = new Size(170, 32);
            _scanButton.Location = new Point(16, 40);
            _scanButton.Click += delegate { DoScan(); };
            AddInstalledOnly(host, _scanButton);

            _scanStatus = Ui.L("未扫描", Ui.F85, Ui.Muted);
            _scanStatus.AutoSize = false;
            _scanStatus.Size = new Size(240, 20);
            _scanStatus.Location = new Point(196, 46);
            AddInstalledOnly(host, _scanStatus);

            _selectedAppsLabel = Ui.L("已选 0 个程序", Ui.F85, Ui.Accent);
            _selectedAppsLabel.AutoSize = false;
            _selectedAppsLabel.TextAlign = ContentAlignment.MiddleRight;
            _selectedAppsLabel.Size = new Size(220, 22);
            _selectedAppsLabel.Location = new Point(724, 44);
            _selectedAppsLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            AddInstalledOnly(host, _selectedAppsLabel);

            Label fl = Ui.L("筛选", Ui.F85, Ui.Muted);
            fl.Location = new Point(16, 82);
            AddInstalledOnly(host, fl);
            _filter = new TextBox();
            Ui.StyleInput(_filter);
            _filter.Location = new Point(52, 78);
            _filter.Width = 220;
            _filter.TextChanged += delegate { RebuildAppList(); };
            AddInstalledOnly(host, _filter);

            Button allApps = Ui.B("全选");
            allApps.Size = new Size(56, 30);
            allApps.Location = new Point(288, 76);
            allApps.Click += delegate { SetAllApps(true); };
            AddInstalledOnly(host, allApps);

            Button noneApps = Ui.B("全不选");
            noneApps.Size = new Size(68, 30);
            noneApps.Location = new Point(352, 76);
            noneApps.Click += delegate { SetAllApps(false); };
            AddInstalledOnly(host, noneApps);

            _apps = new ListView();
            _apps.CheckBoxes = true;
            _apps.MultiSelect = false;
            _apps.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _apps.View = View.Details;
            Ui.StyleList(_apps);
            ImageList rowPad = new ImageList();
            rowPad.ImageSize = new Size(1, 30);      // 借空图占位把列表行高撑到 30 以上
            _apps.SmallImageList = rowPad;
            _apps.Location = new Point(16, 112);
            _apps.Size = new Size(928, 138);
            _apps.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _apps.Columns.Add("程序名", 360);
            _apps.Columns.Add("版本", 120);
            _apps.Columns.Add("装在几台", 80);
            _apps.Columns.Add("卸载方式", 120);
            _apps.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                UpdateSelectedAppsLabel();
            };
            AddInstalledOnly(host, _apps);

            // 卸载选项一行（静默 / 等待 / 附加参数）
            _silent = new CheckBox();
            _silent.Text = "静默卸载";
            _silent.Font = Ui.F85;
            _silent.AutoSize = true;
            _silent.Checked = true;
            _silent.Location = new Point(16, 286);
            _silent.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            AddInstalledOnly(host, _silent);

            _wait = new CheckBox();
            _wait.Text = "等待卸载完成";
            _wait.Font = Ui.F85;
            _wait.AutoSize = true;
            _wait.Checked = true;
            _wait.Location = new Point(112, 286);
            _wait.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            AddInstalledOnly(host, _wait);

            Label eal = Ui.L("附加参数（可选）", Ui.F85, Ui.Muted);
            eal.Location = new Point(236, 290);
            eal.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            AddInstalledOnly(host, eal);
            _extraArgs = new TextBox();
            Ui.StyleInput(_extraArgs);
            _extraArgs.Location = new Point(340, 286);
            _extraArgs.Width = 150;
            _extraArgs.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            AddInstalledOnly(host, _extraArgs);

            Label hint = Ui.L("识别不出类型时补，NSIS 系常用 /S", Ui.F85, Ui.Muted);
            hint.Location = new Point(500, 290);
            hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            AddInstalledOnly(host, hint);

            // 便携版（目录）模式：学生机目录输入行 + 不可恢复说明行
            _portRow = new Panel();
            _portRow.Location = new Point(16, 40);
            _portRow.Size = new Size(928, 32);
            _portRow.BackColor = Ui.CardBg;

            Label pl = Ui.L("学生机目录", Ui.F9, Ui.TextColor);
            pl.Location = new Point(0, 8);
            _portRow.Controls.Add(pl);

            _portDir = new TextBox();
            Ui.StyleInput(_portDir);
            _portDir.Location = new Point(88, 2);
            _portDir.Width = 500;
            _portRow.Controls.Add(_portDir);
            host.Controls.Add(_portRow);

            _portHint = Ui.Wrap("与安装向导的便携版目标目录一致，将删除整个目录（不可恢复）", Ui.F85, Ui.Muted);
            _portHint.Location = new Point(16, 78);
            _portHint.Size = new Size(928, 18);
            host.Controls.Add(_portHint);

            ApplyUninstallMode();
        }

        /// <summary>已安装程序模式专属控件：切到便携版模式时整体隐藏。</summary>
        private void AddInstalledOnly(Panel host, Control c)
        {
            _installedOnly.Add(c);
            host.Controls.Add(c);
        }

        /// <summary>按卸载模式切换「已装程序」卡内容：已安装程序=扫描/筛选/列表；便携版=目录输入。</summary>
        private void ApplyUninstallMode()
        {
            bool portable = _modePort != null && _modePort.Checked;
            foreach (Control c in _installedOnly) c.Visible = !portable;
            if (_portRow != null) _portRow.Visible = portable;
            if (_portHint != null) _portHint.Visible = portable;
            if (_s4 != null)
            {
                if (portable) SetStatus(_s4, "待执行", Ui.Muted);
                else if (!_scanned) SetStatus(_s4, "待扫描", Ui.Muted);
            }
        }

        /// <summary>便携版目录必须是学生机上的绝对路径：盘符开头（如 D:\xxx）或 \\ 开头的 UNC。</summary>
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
            for (int i = 0; i < _list.Items.Count && i < _candidates.Count; i++)
            {
                if (_list.GetItemChecked(i)) list.Add(_candidates[i]);
            }
            return list;
        }

        private List<AppEntry> SelectedApps()
        {
            List<AppEntry> list = new List<AppEntry>();
            foreach (ListViewItem it in _apps.CheckedItems)
            {
                AppEntry e = it.Tag as AppEntry;
                if (e != null) list.Add(e);
            }
            return list;
        }

        private void LogLine(string text)
        {
            if (_log == null || _log.IsDisposed) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            Log.Info("[远程卸载] " + text);
        }

        /// <summary>线程安全的日志：扫描 / 卸载跑在工作线程上，直接碰控件会抛跨线程异常。</summary>
        private void PostLog(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!IsDisposed) LogLine(text);
                });
            }
            catch (InvalidOperationException) { }
        }

        private void Beat(string text)
        {
            SetProgressActivity(text);
            if (_busy != null) _busy.SetProgress(-1, -1, text);
        }

        private static string FmtDur(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + " 秒";
            int m = seconds / 60, s = seconds % 60;
            if (m < 60) return m + " 分 " + s.ToString("00") + " 秒";
            return (m / 60) + " 小时 " + (m % 60) + " 分";
        }

        /// <summary>写阶段明细文字并同步状态 Pill（等待 / 执行中 / 完成 / 失败）。</summary>
        private void SetStatus(StepUi step, string text, Color color)
        {
            SetDetail(step, text, color);
            if (step == null || step.State == null || step.State.IsDisposed) return;
            SetPill(step, PillStateFor(color));
        }

        /// <summary>只写阶段明细文字，不动状态 Pill（用于刷新建议性状态）。</summary>
        private void SetDetail(StepUi step, string text, Color color)
        {
            if (step == null || step.Status == null || step.Status.IsDisposed) return;
            step.Status.Text = text;
            step.Status.ForeColor = color;
        }

        private static string PillStateFor(Color color)
        {
            if (color == Ui.Accent) return "执行中";
            if (color == Ui.Green) return "完成";
            if (color == Ui.Muted) return "等待";
            return "失败";
        }

        private static void SetPill(StepUi step, string state)
        {
            if (step == null || step.State == null || step.State.IsDisposed) return;
            if (state == "执行中") step.State.Update("执行中", Ui.TextColor, Ui.SoftAmber, Ui.Amber, 76);
            else if (state == "完成") step.State.Update("完成", Ui.TextColor, Ui.SoftGreen, Ui.Green, 64);
            else if (state == "失败") step.State.Update("失败", Ui.TextColor, Ui.SoftRed, Ui.Red, 64);
            else step.State.Update("等待", Ui.TextColor, Ui.SoftGray, Ui.MutedLight, 64);
        }

        private bool Confirm(string title, string text)
        {
            return MessageBox.Show(this, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                                   MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }

        /// <summary>开始前的一次性确认：合并原 6 步各自的风险提示（关还原 / 开还原警示一条不丢）。</summary>
        private bool ConfirmFlow(List<Machine> targets, List<AppEntry> chosen)
        {
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < chosen.Count && i < 8; i++) names.Append(i > 0 ? "、" : "").Append(chosen[i].Name);
            if (chosen.Count > 8) names.Append(" 等 " + chosen.Count + " 个");

            return Confirm("开始远程卸载",
                "将对 " + targets.Count + " 台机器自动依次执行 6 个阶段。\r\n\r\n" +
                "① 关还原：将给 " + targets.Count + " 台机器排队“关闭 UWF 保护”，重启后系统暂时不再还原，这时才能把软件真正卸掉。\r\n" +
                "卸完必须执行“恢复还原”，否则这些机器会一直不还原。\r\n\r\n" +
                "② 重启：这些计算机会立即重启，请确认没有学生正在使用。\r\n\r\n" +
                "③ 等在线：自动检测，确认所有机器在线且保护已关闭才会开始卸载。\r\n\r\n" +
                "④ 卸载：将卸载：" + names + "\r\n" +
                "目标：" + targets.Count + " 台（机器上没装的自动跳过）\r\n" +
                "卸载方式：" + (_silent.Checked ? "静默卸载（参数按类型自动补）" : "不加静默参数（可能弹界面等人点）") +
                (_wait.Checked ? "，等待卸载完成" : "，不等待卸载完成") +
                "\r\n\r\n卸载完成后会自动执行恢复还原、重启生效。\r\n\r\n" +
                "⑤ 恢复还原：将给 " + targets.Count + " 台机器重新开启 UWF 保护，重启后生效；会在卸载阶段结束后自动执行。\r\n\r\n" +
                "⑥ 重启生效：将重启 " + targets.Count + " 台计算机，让恢复保护生效，请确认没有学生正在使用。\r\n\r\n" +
                "确定开始？");
        }

        /// <summary>便携版卸载的确认：同一套 6 阶段提示，第④步写明将删除整个目录且不可恢复。</summary>
        private bool ConfirmPortableFlow(List<Machine> targets, string dir)
        {
            return Confirm("开始卸载便携版",
                "将对 " + targets.Count + " 台机器自动依次执行 6 个阶段。\r\n\r\n" +
                "① 关还原：将给 " + targets.Count + " 台机器排队“关闭 UWF 保护”，重启后系统暂时不再还原，这时才能把目录真正删掉。\r\n" +
                "卸完必须执行“恢复还原”，否则这些机器会一直不还原。\r\n\r\n" +
                "② 重启：这些计算机会立即重启，请确认没有学生正在使用。\r\n\r\n" +
                "③ 等在线：自动检测，确认所有机器在线且保护已关闭才会开始卸载。\r\n\r\n" +
                "④ 卸载：将删除学生机上的整个目录 " + dir + "，目录内所有内容不可恢复。\r\n" +
                "目标：" + targets.Count + " 台；同时会尽力删除安装向导创建的公共桌面同名快捷方式。\r\n\r\n" +
                "卸载完成后会自动执行恢复还原、重启生效。\r\n\r\n" +
                "⑤ 恢复还原：将给 " + targets.Count + " 台机器重新开启 UWF 保护，重启后生效；会在卸载阶段结束后自动执行。\r\n\r\n" +
                "⑥ 重启生效：将重启 " + targets.Count + " 台计算机，让恢复保护生效，请确认没有学生正在使用。\r\n\r\n" +
                "确定开始？");
        }

        // ---------------------------------------------------------------- busy

        private void ShowBusy(string title, string text, int total)
        {
            CloseBusy();
            SetBusyPill(true);
            _busy = new BusyForm(title, text, total, delegate { if (_runner != null) _runner.Cancel(); });
        }

        private void UpdateBusy(int done, int total, string text)
        {
            if (_busy != null) _busy.SetProgress(done, total, text);
        }

        private void CloseBusy()
        {
            SetBusyPill(false);
            if (_busy == null) return;
            BusyForm b = _busy;
            _busy = null;
            b.CloseFromOwner();
        }

        /// <summary>日志区右上角的状态 Pill：执行中 / 空闲。</summary>
        private void SetBusyPill(bool running)
        {
            if (_busyPill == null || _busyPill.IsDisposed) return;
            if (running) _busyPill.Update("执行中…", Ui.TextColor, Ui.SoftAmber, Ui.Amber, 92);
            else _busyPill.Update("空闲", Ui.TextColor, Ui.SoftGray, Ui.MutedLight, 64);
        }

        private void WaitBusy()
        {
            if (_busy == null) return;
            BusyForm b = _busy;
            try { b.ShowDialog(this); }
            finally { _busy = null; b.Dispose(); }
        }

        private bool HandleBusyCancelled(string what, StepUi step)
        {
            if (_runner == null || !_runner.Running) return false;
            SetButtons(true);
            if (step != null) SetStatus(step, "已取消（收尾中）", Ui.Amber);
            LogLine("已请求取消「" + what + "」，正在结束已经发出的操作；界面已解锁。");
            return true;
        }

        // ---------------------------------------------------------------- scan

        private void DoScan()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }

            SetButtons(false);
            _scanStatus.Text = "扫描中…";
            LogLine("开始扫描已安装程序：" + targets.Count + " 台。");
            ShowBusy("扫描已安装程序", "正在读取 " + targets.Count + " 台计算机的已安装程序（读卸载注册表，约几秒一台），请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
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
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：扫到 " + _scanResults[m].Count + " 个程序"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                _scanStatus.Text = bad > 0 ? "完成（失败 " + bad + " 台）" : "完成";
                AggregateApps();
                RebuildAppList();
                UpdateSelectedAppsLabel();
                LogLine("扫描结束：成功 " + ok + " 台，失败 " + bad + " 台，合计 " + _appEntries.Count + " 个不同程序。" +
                        "请勾选要卸载的程序，然后点底部「开始卸载」。");
                if (bad > 0) LogLine("失败的机器读不到卸载注册表：多为账号 / 权限 / 网络问题，可先到总览页做“连接体检”。");
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled("扫描已安装程序", null);
        }

        /// <summary>把每台机器的扫描结果按程序名聚合成 AppEntry（只有还在目标清单里的机器）。</summary>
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
            if (_apps == null) return;
            HashSet<string> checkedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AppEntry e in SelectedApps()) checkedNames.Add(e.Name);

            string kw = (_filter.Text ?? "").Trim();
            _apps.BeginUpdate();
            _apps.Items.Clear();
            foreach (AppEntry e in _appEntries)
            {
                if (kw.Length > 0 && e.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                ListViewItem it = new ListViewItem(e.Name);
                it.SubItems.Add(e.Version.Length > 0 ? e.Version : "—");
                it.SubItems.Add(e.Machines.Count + " 台");
                Remote.RemoteAppInfo first = null;
                foreach (Remote.RemoteAppInfo v in e.Infos.Values) { first = v; break; }
                it.SubItems.Add(DescribeUninstall(first));
                it.Tag = e;
                it.Checked = checkedNames.Contains(e.Name);
                _apps.Items.Add(it);
            }
            _apps.EndUpdate();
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
            foreach (ListViewItem it in _apps.Items) it.Checked = on;
        }

        private void UpdateSelectedAppsLabel()
        {
            if (_selectedAppsLabel == null || _selectedAppsLabel.IsDisposed) return;
            _selectedAppsLabel.Text = "已选 " + _apps.CheckedItems.Count + " 个程序";
        }

        // ---------------------------------------------------------------- steps

        private void RunStep(string title, Func<Machine, UwfResult> action, StepUi step)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }

            SetStatus(step, "执行中…", Ui.Accent);
            SetButtons(false);
            LogLine("开始" + title + "：" + targets.Count + " 台。");
            ShowBusy(title, "正在对 " + targets.Count + " 台计算机执行「" + title + "」，请等待，不要重复点击。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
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
                    // 本地状态跟着“已排队”的意图走：步骤状态立刻正确，不用每步都再查一遍机器
                    if (m.State != null && m.State.Ok && m.State.UwfPresent)
                    {
                        if (title == "暂停还原") m.State.FilterNext = false;
                        else if (title == "恢复还原") m.State.FilterNext = true;
                    }
                    if (title == "重启" || title == "重启生效") m.State = null;   // 重启后旧状态作废，等重新检测
                }
                else
                {
                    m.LastError = Ui.Short(r.All, 200);
                }
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：" + title + " 已提交"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int done, int total)
            {
                UpdateBusy(done, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                _stageBad = bad;
                SetStatus(step, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine(title + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (title == "暂停还原") LogLine("下一步：自动重启所选机器，让关闭保护生效。");
                if (title == "重启") LogLine("重启命令已提交。自动流程会等 1–2 分钟机器上线，并确认“保护已关闭”后才开始卸载。");
                if (title == "恢复还原") LogLine("下一步：自动重启生效，让保护重新开启。");
                if (title == "重启生效") LogLine("全部完成。学生机已回到全盘保护状态。");
                _lastDone = title;
                RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled(title, step);
        }

        private void CheckOnline(bool quiet)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            if (targets.Count == 0)
            {
                if (!quiet) MessageBox.Show(this, "请先勾选计算机。");
                return;
            }

            // 静默自动检查只写明细文字，不改阶段 Pill；流程里的检测才同步 Pill
            if (quiet) SetDetail(_s3, "检测中…", Ui.Accent);
            else SetStatus(_s3, "检测中…", Ui.Accent);
            SetButtons(false);
            LogLine((quiet ? "自动检查" : "检测") + "在线状态：" + targets.Count + " 台。");
            ShowBusy(quiet ? "正在自动检查机器状态" : "正在检测在线状态",
                "正在连接 " + targets.Count + " 台计算机。离线机器每台要等到超时，请等待，不要重复点击。", targets.Count);

            int online = 0, guarded = 0;
            _runner = new FleetRunner(this);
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
            _runner.Progress = delegate(int done, int total)
            {
                UpdateBusy(done, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                bool ready = online == targets.Count && guarded == 0;
                _onlineReady = ready;
                _onlineGuarded = guarded;
                string checkText = "在线 " + online + " / " + targets.Count + (guarded > 0 ? " · 未关保护 " + guarded : "");
                if (quiet) SetDetail(_s3, checkText, ready ? Ui.Green : Ui.Amber);
                else SetStatus(_s3, checkText, ready ? Ui.Green : Ui.Amber);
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
            };
            _runner.Start(targets);
            WaitBusy();
            if (HandleBusyCancelled("检测在线状态", _s3)) return;

            if (!quiet && guarded > 0)
            {
                MessageBox.Show(this,
                    "有 " + guarded + " 台机器在线，但仍在 UWF 保护状态 —— 说明“关闭保护”还没真正生效（通常是重启没成功，比如有程序阻止了重启）。\r\n\r\n" +
                    "保护状态下卸载：卸载内容只写进 UWF 缓存，重启后软件原样回来。\r\n\r\n" +
                    "请重启这些机器，等它们真的重启后再重新开始卸载。",
                    "UWF 保护还没关闭", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AutoCheckState()
        {
            if (_runner != null && _runner.Running) return;
            CheckOnline(true);
        }

        /// <summary>
        /// 按每台机器最近一次查到的状态，自动判断流程走到哪一步（与远程安装向导同一套判断）。
        /// 只写各阶段明细文字，不改状态 Pill——Pill 由自动流程的执行结果驱动。
        /// </summary>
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
                SetDetail(_s1, "已全部关闭保护（不用再关）", Ui.Green);
            else if (off + queued == total && queued > 0)
                SetDetail(_s1, "已排队关闭 " + queued + " 台，等重启生效", Ui.Amber);
            else if (off > 0 || queued > 0)
                SetDetail(_s1, "已关闭 " + off + " / 排队 " + queued + "，共 " + total + " 台", Ui.Amber);
            else if (unknown == total)
                SetDetail(_s1, "未检测", Ui.Muted);
            else
                SetDetail(_s1, "未开始", Ui.Muted);

            if (queued > 0)
                SetDetail(_s2, "需重启生效 " + queued + " 台", Ui.Amber);
            else if (off == total)
                SetDetail(_s2, "已生效（不用再重启）", Ui.Green);
            else
                SetDetail(_s2, "待关闭保护后重启", Ui.Muted);

            if (unknown > 0)
                SetDetail(_s3, "未确认 " + unknown + " 台", Ui.Amber);
            else if (off == total)
                SetDetail(_s3, "已确认全部保护已关闭，可直接卸载", Ui.Green);
            else
                SetDetail(_s3, "待重启后确认在线", Ui.Muted);

            bool done = _lastDone == "重启生效";
            if (done)
            {
                SetDetail(_s5, "已恢复保护（完成）", Ui.Green);
                SetDetail(_s6, "已重启生效（完成）", Ui.Green);
            }
            else
            {
                if (resumeQueued > 0)
                    SetDetail(_s5, "已排队恢复 " + resumeQueued + " 台，等重启", Ui.Amber);
                else if (off > 0)
                    SetDetail(_s5, "当前未还原 " + off + " 台，卸完必须恢复", Ui.Amber);
                else
                    SetDetail(_s5, "待卸载完成", Ui.Muted);

                SetDetail(_s6, resumeQueued > 0 ? "待重启生效" : (off > 0 ? "待恢复还原" : "待卸载完成"), Ui.Muted);
            }

            string step;
            if (done) step = "已全部完成：重启后学生机回到全盘保护";
            else if (unknown > 0) step = "确认机器状态（检测在线）";
            else if (queued > 0) step = "重启所选，让关闭保护生效";
            else if (on > 0) step = "关闭 UWF 保护";
            else if (off > 0) step = "远程卸载所选程序";
            else step = "恢复还原";

            LogLine("自动判断进度：保护已关闭 " + off + " 台、排队关闭 " + queued + " 台、仍在保护 " + on +
                    " 台、排队恢复 " + resumeQueued + " 台、未确认 " + unknown + " 台。当前该做" + step + "。");
        }

        /// <summary>
        /// 卸载前的硬性闸口：学生机必须真的关闭了 UWF 保护（filter 已停用）。
        /// 保护状态下卸载，写入全部进 UWF 缓存，重启后软件原样回来。
        /// 返回空字符串表示可以卸载，否则返回跳过原因。
        /// </summary>
        private string ProtectionBlock(Machine m)
        {
            RemoteState st = Remote.Query(TargetFor(m), 20000);
            m.State = st;
            if (st == null || !st.Ok)
                return "读不到 UWF 状态，已跳过卸载" +
                       (st != null && st.Error.Length > 0 ? "（" + Ui.Short(st.Error, 80) + "）" : "。");
            if (!st.UwfPresent) return "";      // 本来就没有 UWF，直接卸载
            if (st.InMaintenance) return "";    // 保护已关闭（或维修模式中）
            if (st.FilterCurrent && !st.FilterNext)
                return "关闭保护已排队但还没重启生效，已跳过卸载。请先重启机器再卸载。";
            return "仍在 UWF 保护状态（还没关闭保护），已跳过卸载。请先关闭保护并等机器真的重启。";
        }

        private void DoUninstall()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }
            List<AppEntry> chosen = SelectedApps();
            if (chosen.Count == 0) { MessageBox.Show(this, "请先扫描并勾选要卸载的程序。"); return; }

            StringBuilder names = new StringBuilder();
            for (int i = 0; i < chosen.Count && i < 8; i++) names.Append(i > 0 ? "、" : "").Append(chosen[i].Name);
            if (chosen.Count > 8) names.Append(" 等 " + chosen.Count + " 个");

            // 风险确认已合并进「开始卸载」的一次性弹窗（ConfirmFlow），这里直接执行

            SetStatus(_s4, "卸载中…", Ui.Accent);
            SetButtons(false);
            BeginProgress(targets.Count, "准备卸载 " + chosen.Count + " 个程序");
            LogLine("开始远程卸载：" + names + " → " + targets.Count + " 台。");
            ShowBusy("正在远程卸载", "正在逐台卸载所选程序（每台的卸载命令按扫描结果执行），请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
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
                    string cmd = Remote.BuildUninstallCommand(info, _silent.Checked, _extraArgs.Text);
                    if (cmd.Length == 0)
                    {
                        PostLog("  × " + m.Name + " 「" + app.Name + "」注册表里没有卸载命令，只能手动删");
                        errs.AppendLine("「" + app.Name + "」没有卸载命令");
                        continue;
                    }

                    Beat("正在卸载 " + m.Name + "：「" + app.Name + "」…");
                    PostLog("  · " + m.Name + " 开始卸载「" + app.Name + "」：" + Ui.Short(cmd, 120));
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
                        string e = "「" + app.Name + "」等待超时（已等 " + FmtDur(runSeconds) + "）：" + Ui.Short(r.StdErr, 160);
                        PostLog("  × " + m.Name + " " + e);
                        errs.AppendLine(e);
                        continue;
                    }

                    // MSI 的“成功但需重启 / 已触发重启 / 本来就没装”都按成功算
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
                                   (r.All.Trim().Length > 0 ? "：" + Ui.Short(r.All, 120) : "") + "，用时 " + FmtDur(runSeconds);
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
                SetButtons(true);
                _stageBad = bad;
                FinishProgress("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台");
                SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：关保护重启后再重新开始。");
                LogLine("下一步：自动恢复还原，然后重启生效。");
                _lastDone = "卸载";
                RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled("远程卸载", _s4);
        }

        /// <summary>
        /// 阶段 4（便携版模式）：逐台删除学生机上的便携版目录（rd /s /q，不可恢复），
        /// 并尽力删除安装向导创建的公共桌面同名快捷方式（删除失败不影响阶段成败）。
        /// </summary>
        private void DoPortableUninstall(List<Machine> targets, string dir)
        {
            SetStatus(_s4, "删除中…", Ui.Accent);
            SetButtons(false);
            BeginProgress(targets.Count, "准备删除便携版目录");
            LogLine("开始卸载便携版：" + dir + " → " + targets.Count + " 台。");
            ShowBusy("正在卸载便携版", "正在逐台删除学生机上的整个目录（不可恢复），大目录要几分钟，请等待。", targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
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

                // 安装向导把快捷方式建在公共桌面（C:\Users\Public\Desktop\<目录名>.lnk），
                // 这里按同路径同名尽力删除；失败或不存在都不影响本阶段成败
                string name = PortableDirName(dir);
                if (name.Length > 0)
                {
                    Remote.Exec(t, "cmd /c del /f /q \"C:\\Users\\Public\\Desktop\\" + name + ".lnk\"", 60000);
                }

                if (r.TimedOut)
                {
                    m.LastError = "删除目录超时" + (r.All.Trim().Length > 0 ? "：" + Ui.Short(r.All, 160) : "");
                    PostLog("  × " + m.Name + " " + m.LastError);
                    return;
                }
                if (r.ExitCode != 0 && NotFoundOutput(r.All))
                {
                    // 目录本来就不存在：要删的东西已经没了，按成功算
                    PostLog("  √ " + m.Name + " 目录本来就不存在（视为已卸载）");
                    m.LastError = "";
                    m.LastAction = "删除 " + dir;
                    return;
                }
                if (!r.Ok)
                {
                    m.LastError = "删除目录失败（退出码 " + r.ExitCode + "）" +
                                  (r.All.Trim().Length > 0 ? "：" + Ui.Short(r.All, 160) : "");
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
                SetButtons(true);
                _stageBad = bad;
                FinishProgress("卸载结束：成功 " + ok + " 台，失败 " + bad + " 台");
                SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine("便携版卸载结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：关保护重启后再重新开始。");
                LogLine("下一步：自动恢复还原，然后重启生效。");
                _lastDone = "卸载";
                RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled("卸载便携版", _s4);
        }

        /// <summary>取目录最后一段作为名称（用于匹配安装向导创建的公共桌面同名快捷方式）。</summary>
        private static string PortableDirName(string dir)
        {
            string s = (dir ?? "").Trim().TrimEnd('\\', '/');
            if (s.Length == 0) return "";
            int i = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            return i >= 0 ? s.Substring(i + 1) : s;
        }

        /// <summary>rd 输出里出现“找不到 / cannot find”说明目录本来就不存在。</summary>
        private static bool NotFoundOutput(string output)
        {
            string s = (output ?? "").Trim();
            return s.IndexOf("找不到", StringComparison.Ordinal) >= 0
                || s.IndexOf("cannot find", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void BeginProgress(int total, string text)
        {
            _finishedTargets = 0;
            _progressText.Text = text;
        }

        private void SetProgressActivity(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    _progressText.Text = text;
                });
            }
            catch (InvalidOperationException) { }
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
            // 自动流程连跑期间始终锁定选择、模式与扫描，避免阶段之间改目标 / 改模式
            bool on = enabled && !_flowRunning;
            if (_scanButton != null) _scanButton.Enabled = on;
            if (_apps != null) _apps.Enabled = on;
            if (_list != null) _list.Enabled = on;
            if (_startButton != null) _startButton.Enabled = on;
            if (_modeInstalled != null) _modeInstalled.Enabled = on;
            if (_modePort != null) _modePort.Enabled = on;
        }
    }
}
