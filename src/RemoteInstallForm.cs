using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace UwfTeacher
{
    /// <summary>
    /// 远程安装向导：关闭 UWF 保护（filter disable，不是微软的维修模式）→ 重启 → 等待上线
    /// → 分发安装 → 恢复还原 → 验证。
    /// </summary>
    public class RemoteInstallForm : Form
    {
        private readonly List<Machine> _candidates;
        private readonly AppSettings _settings;
        private readonly Func<Machine, RemoteTarget> _targetFactory;

        private CheckedListBox _list;
        private TextBox _log;
        private Label _progressText;
        private int _finishedTargets;
        private TextBox _installer;
        private CheckBox _silent;         // 静默安装：参数按安装包类型自动选，不让老师填
        private TextBox _extraArgs;       // 附加参数（可选）：自动参数不对时的备用出口
        private CheckBox _wait;
        private CheckBox _interactive;    // 以登录用户身份运行（界面出现在学生机屏幕上）
        private NumericUpDown _parallel;  // 同时处理台数
        private Button _startButton;      // 主按钮：开始安装（一键自动跑完 6 个阶段）
        private Button _cancelButton;     // 未开始=关窗；执行中=当前阶段结束后停止

        // 软件来源：安装包 / 便携版双模式（原第 4 步的选择项，开始前必须全部选好）
        private RadioButton _modeInstall, _modePortable, _srcLocal, _srcRemote;
        private Panel _installRow, _portableRow;
        private Label _srcDesc;          // 随模式/来源切换的说明行
        private TextBox _deployDir;      // 安装包放到学生机的目录
        private TextBox _portDir;
        private TextBox _portTarget;     // 便携版装到学生机的目录
        private TextBox _portExe;
        private TextBox _portLink;
        private CheckBox _portDesktop;

        private StepUi _s1, _s2, _s3, _s4, _s5, _s6;   // 6 个执行阶段行
        private FleetRunner _runner;
        private BusyForm _busy;
        private string _lastDone = "";   // 最近完成的阶段名，用来判断流程是不是已经走完

        // 自动流程状态：_autoPhase >= 0 表示 6 阶段自动序列执行中（值 = 当前阶段下标）
        private int _autoPhase = -1;
        private bool _stopAuto;          // 用户取消：当前阶段结束后不再执行后续阶段
        private int _lastOk, _lastBad;   // 刚结束阶段的成功/失败台数

        private Label _machineCount;
        private Pill _busyPill;

        // 阶段行控件：一行 = 阶段名 + 状态 Pill（等待 / 执行中… / 完成 / 失败）
        private class StepUi
        {
            public Panel Row;
            public Pill Status;
        }

        public RemoteInstallForm(List<Machine> machines, AppSettings settings, Func<Machine, RemoteTarget> targetFactory)
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            _candidates = new List<Machine>(machines);
            _settings = settings;
            _targetFactory = targetFactory;

            Text = "远程安装向导";
            Font = Ui.F9;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1000, 834);
            MinimumSize = new Size(920, 780);
            MinimizeBox = false;
            BackColor = Ui.Bg;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.Padding = new Padding(20, 16, 20, 8);
            root.BackColor = Ui.Bg;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // 标题 + 一行说明
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));  // 目标机器
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 198));  // 软件来源
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 230));  // 执行阶段（6 行状态）
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // 进度 + 日志
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));   // 底部动作条
            Controls.Add(root);

            // 顶部：标题 + 一行说明
            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(0);
            header.BackColor = Ui.Bg;
            header.Size = new Size(960, 44);
            Label title = Ui.L("远程安装向导", Ui.F14B, Ui.TextColor);
            title.Location = new Point(0, 0);
            header.Controls.Add(title);
            Label intro = Ui.Wrap("勾好目标机器、选好软件来源，点「开始安装」后自动依次执行 6 个阶段：关闭保护 → 重启 → 等待在线 → 分发安装 → 恢复还原 → 重启生效。", Ui.F85, Ui.Muted);
            intro.Location = new Point(0, 27);
            intro.Size = new Size(960, 16);
            intro.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            header.Controls.Add(intro);
            root.Controls.Add(header, 0, 0);

            // 目标机器（默认按传入列表全部勾选）
            RoundedPanel machinePanel = new RoundedPanel();
            machinePanel.Dock = DockStyle.Fill;
            machinePanel.Margin = new Padding(0, 0, 0, 12);
            machinePanel.Size = new Size(960, 138);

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
            _list.Location = new Point(16, 34);
            _list.Size = new Size(928, 96);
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
                try { BeginInvoke((MethodInvoker)delegate { UpdateMachineCount(); }); }
                catch (InvalidOperationException) { }
            };
            machinePanel.Controls.Add(_list);
            root.Controls.Add(machinePanel, 0, 1);

            // 软件来源：原第 4 步的安装包/来源/静默参数选择整体收进来，点开始前必须选好
            RoundedPanel srcPanel = new RoundedPanel();
            srcPanel.Dock = DockStyle.Fill;
            srcPanel.Margin = new Padding(0, 0, 0, 12);
            srcPanel.Size = new Size(960, 186);
            Label sl = Ui.L("软件来源", Ui.F10B, Ui.TextColor);
            sl.Location = new Point(16, 6);
            srcPanel.Controls.Add(sl);
            BuildInstallControls(srcPanel);
            root.Controls.Add(srcPanel, 0, 2);

            // 执行阶段：6 行状态列，点「开始安装」后自动依次执行，无需逐步确认
            RoundedPanel phasePanel = new RoundedPanel();
            phasePanel.Dock = DockStyle.Fill;
            phasePanel.Margin = new Padding(0, 0, 0, 12);
            phasePanel.Size = new Size(960, 218);
            Label pl = Ui.L("执行阶段", Ui.F10B, Ui.TextColor);
            pl.Location = new Point(16, 6);
            phasePanel.Controls.Add(pl);

            _s1 = MakePhase(1, "关闭保护（暂停还原）");
            _s2 = MakePhase(2, "重启机器");
            _s3 = MakePhase(3, "等待在线，确认保护已关");
            _s4 = MakePhase(4, "分发并安装软件");
            _s5 = MakePhase(5, "恢复还原（重新开启保护）");
            _s6 = MakePhase(6, "重启生效（完成）");
            StepUi[] phaseRows = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = 0; i < phaseRows.Length; i++)
            {
                Panel row = phaseRows[i].Row;
                row.Location = new Point(14, 32 + i * 30);
                row.Size = new Size(932, 30);
                row.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                phasePanel.Controls.Add(row);
            }
            root.Controls.Add(phasePanel, 0, 3);

            // 执行进度 + 日志
            RoundedPanel logPanel = new RoundedPanel();
            logPanel.Dock = DockStyle.Fill;
            logPanel.Margin = new Padding(0, 0, 0, 12);
            logPanel.Size = new Size(960, 132);
            Panel progressRow = new Panel();
            progressRow.Dock = DockStyle.Top;
            progressRow.Height = 34;
            progressRow.BackColor = Ui.CardBg;
            _progressText = Ui.L("就绪", Ui.F9, Ui.TextColor);
            _progressText.AutoSize = false;
            _progressText.Location = new Point(16, 8);
            _progressText.Size = new Size(800, 20);
            _progressText.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            progressRow.Controls.Add(_progressText);
            _busyPill = new Pill("空闲");
            _busyPill.Update("空闲", Ui.TextColor, Ui.SoftGray, Ui.MutedLight, 64);
            _busyPill.Location = new Point(880, 4);
            _busyPill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            progressRow.Controls.Add(_busyPill);
            progressRow.Resize += delegate
            {
                _progressText.Size = new Size(Math.Max(200, progressRow.ClientSize.Width - 110), 20);
                _busyPill.Location = new Point(progressRow.ClientSize.Width - _busyPill.Width - 12, 4);
            };
            logPanel.Controls.Add(progressRow);

            _log = new TextBox();
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Ui.CardBg;
            _log.Font = Ui.Mono;
            _log.Dock = DockStyle.Fill;
            logPanel.Padding = new Padding(12, 0, 12, 12);
            logPanel.Controls.Add(_log);
            root.Controls.Add(logPanel, 0, 4);

            // 底部动作条：开始安装（主按钮）+ 取消
            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.Margin = new Padding(0);
            footer.BackColor = Ui.Bg;
            footer.Size = new Size(960, 46);
            Label tip = Ui.L("执行中点「取消」：当前阶段结束后停止后续阶段；未开始时点「取消」直接关闭向导。", Ui.F85, Ui.Muted);
            tip.Location = new Point(0, 15);
            footer.Controls.Add(tip);
            _cancelButton = Ui.B("取消");
            _cancelButton.Size = new Size(88, 32);
            _cancelButton.Location = new Point(772, 7);
            _cancelButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _cancelButton.Click += delegate { OnCancelClick(); };
            footer.Controls.Add(_cancelButton);
            _startButton = Ui.B("开始安装", true);
            _startButton.Size = new Size(120, 36);
            _startButton.Location = new Point(840, 5);
            _startButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _startButton.Click += delegate { OnStartClick(); };
            footer.Controls.Add(_startButton);
            root.Controls.Add(footer, 0, 5);

            LogLine("向导已就绪，共 " + _candidates.Count + " 台计算机。勾好机器与软件来源后点「开始安装」。");
            SetStatus(_s1, "等待", Ui.Muted);
            SetStatus(_s2, "等待", Ui.Muted);
            SetStatus(_s3, "等待", Ui.Muted);
            SetStatus(_s4, "等待", Ui.Muted);
            SetStatus(_s5, "等待", Ui.Muted);
            SetStatus(_s6, "等待", Ui.Muted);
            UpdateMachineCount();

            // 打开向导就自动查一遍机器现状：已经关过保护的，开始安装时会自动衔接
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
                    _stopAuto = true;
                    _runner.Cancel();
                }
            };
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
        }

        private void BuildInstallControls(Panel host)
        {
            // 说明行：随模式 / 来源切换（原第 4 步卡片上的说明）
            _srcDesc = Ui.Wrap("", Ui.F85, Ui.Muted);
            _srcDesc.Location = new Point(16, 32);
            _srcDesc.Size = new Size(928, 32);
            _srcDesc.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            host.Controls.Add(_srcDesc);

            // 模式 / 来源一行
            FlowLayoutPanel modeRow = new FlowLayoutPanel();
            modeRow.Location = new Point(16, 70);
            modeRow.Size = new Size(928, 28);
            modeRow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            modeRow.WrapContents = false;
            modeRow.FlowDirection = FlowDirection.LeftToRight;
            modeRow.BackColor = Ui.CardBg;

            _modeInstall = new RadioButton();
            _modeInstall.Text = "安装包";
            _modeInstall.Font = Ui.F9;
            _modeInstall.AutoSize = true;
            _modeInstall.Checked = true;
            modeRow.Controls.Add(_modeInstall);

            _modePortable = new RadioButton();
            _modePortable.Text = "便携版（目录）";
            _modePortable.Font = Ui.F9;
            _modePortable.AutoSize = true;
            modeRow.Controls.Add(_modePortable);

            Label srcL = Ui.L("来源", Ui.F85, Ui.Muted);
            srcL.Margin = new Padding(16, 8, 8, 0);
            modeRow.Controls.Add(srcL);

            _srcLocal = new RadioButton();
            _srcLocal.Text = "从教师机分发";
            _srcLocal.Font = Ui.F9;
            _srcLocal.AutoSize = true;
            _srcLocal.Checked = true;
            modeRow.Controls.Add(_srcLocal);

            _srcRemote = new RadioButton();
            _srcRemote.Text = "文件已在学生机（电子教室等已传好）";
            _srcRemote.Font = Ui.F9;
            _srcRemote.AutoSize = true;
            modeRow.Controls.Add(_srcRemote);
            host.Controls.Add(modeRow);

            // 安装包区（两行）
            _installRow = new Panel();
            _installRow.Location = new Point(16, 104);
            _installRow.Size = new Size(928, 74);
            _installRow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _installRow.BackColor = Ui.CardBg;
            Label l = Ui.L("安装包", Ui.F9, Ui.TextColor);
            l.Location = new Point(0, 7);
            _installRow.Controls.Add(l);

            _installer = new TextBox();
            Ui.StyleInput(_installer);
            _installer.Location = new Point(56, 2);
            _installer.Width = 240;
            _installRow.Controls.Add(_installer);

            Button browse = Ui.B("浏览…");
            browse.Location = new Point(300, 1);
            browse.Width = 64;
            browse.Height = 30;
            browse.Click += delegate
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "选择要安装到学生机的程序";
                dlg.Filter = "安装程序|*.exe;*.msi;*.bat;*.cmd|所有文件|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK) _installer.Text = dlg.FileName;
            };
            _installRow.Controls.Add(browse);

            // 参数不让老师填：勾「静默安装」按安装包类型自动选（exe→/S，MSI→/quiet /norestart，bat 不加）
            _silent = new CheckBox();
            _silent.Text = "静默安装";
            _silent.Font = Ui.F85;
            _silent.AutoSize = true;
            _silent.Checked = true;
            _silent.Location = new Point(378, 6);
            _installRow.Controls.Add(_silent);

            _wait = new CheckBox();
            _wait.Text = "等待安装完成";
            _wait.Font = Ui.F85;
            _wait.AutoSize = true;
            _wait.Checked = true;
            _wait.Location = new Point(462, 6);
            _installRow.Controls.Add(_wait);

            Label ddl = Ui.L("放到学生机", Ui.F85, Ui.Muted);
            ddl.Location = new Point(0, 43);
            _installRow.Controls.Add(ddl);
            _deployDir = new TextBox();
            Ui.StyleInput(_deployDir);
            _deployDir.Location = new Point(74, 38);
            _deployDir.Width = 240;
            _deployDir.Text = @"C:\Windows\Temp\UWFTeacher\deploy";
            _installRow.Controls.Add(_deployDir);

            Label pl = Ui.L("同时台数", Ui.F85, Ui.Muted);
            pl.Location = new Point(330, 43);
            _installRow.Controls.Add(pl);

            _parallel = new NumericUpDown();
            _parallel.Minimum = 1;
            _parallel.Maximum = 8;
            _parallel.Value = 4;
            _parallel.Width = 52;
            _parallel.Location = new Point(392, 36);
            _parallel.Font = Ui.F9;
            _installRow.Controls.Add(_parallel);

            _interactive = new CheckBox();
            _interactive.Text = "以登录用户运行";
            _interactive.Font = Ui.F85;
            _interactive.AutoSize = true;
            _interactive.Location = new Point(462, 40);
            _installRow.Controls.Add(_interactive);

            Label eal = Ui.L("附加参数（可选）", Ui.F85, Ui.Muted);
            eal.Location = new Point(576, 43);
            _installRow.Controls.Add(eal);

            _extraArgs = new TextBox();
            Ui.StyleInput(_extraArgs);
            _extraArgs.Location = new Point(672, 38);
            _extraArgs.Width = 150;
            _extraArgs.Text = "";
            _installRow.Controls.Add(_extraArgs);
            host.Controls.Add(_installRow);

            // 便携版区（两行）
            _portableRow = new Panel();
            _portableRow.Location = new Point(16, 104);
            _portableRow.Size = new Size(928, 74);
            _portableRow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _portableRow.BackColor = Ui.CardBg;
            _portableRow.Visible = false;

            Label dl = Ui.L("目录", Ui.F9, Ui.TextColor);
            dl.Location = new Point(0, 7);
            _portableRow.Controls.Add(dl);

            _portDir = new TextBox();
            Ui.StyleInput(_portDir);
            _portDir.Location = new Point(46, 2);
            _portDir.Width = 230;
            _portableRow.Controls.Add(_portDir);

            Button browseDir = Ui.B("浏览…");
            browseDir.Location = new Point(280, 1);
            browseDir.Width = 64;
            browseDir.Height = 30;
            browseDir.Click += delegate
            {
                FolderBrowserDialog dlg = new FolderBrowserDialog();
                dlg.Description = "选择便携版软件的文件夹（会整个复制到学生机）";
                if (dlg.ShowDialog(this) == DialogResult.OK)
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
            _portableRow.Controls.Add(browseDir);

            Label tl = Ui.L("装到学生机", Ui.F85, Ui.Muted);
            tl.Location = new Point(362, 7);
            _portableRow.Controls.Add(tl);
            _portTarget = new TextBox();
            Ui.StyleInput(_portTarget);
            _portTarget.Location = new Point(436, 2);
            _portTarget.Width = 200;
            _portTarget.Text = @"C:\Program Files";
            _portableRow.Controls.Add(_portTarget);

            Label el = Ui.L("快捷启动程序", Ui.F85, Ui.Muted);
            el.Location = new Point(0, 43);
            _portableRow.Controls.Add(el);

            _portExe = new TextBox();
            Ui.StyleInput(_portExe);
            _portExe.Location = new Point(92, 38);
            _portExe.Width = 160;
            _portableRow.Controls.Add(_portExe);

            Button browseExe = Ui.B("选程序…");
            browseExe.Location = new Point(258, 35);
            browseExe.Width = 76;
            browseExe.Height = 30;
            browseExe.Click += delegate
            {
                string baseDir = (_portDir.Text ?? "").Trim();
                if (_srcLocal.Checked && Directory.Exists(baseDir))
                {
                    OpenFileDialog dlg = new OpenFileDialog();
                    dlg.Title = "选择要创建快捷启动的程序（在刚才选的目录里）";
                    dlg.InitialDirectory = baseDir;
                    dlg.Filter = "程序|*.exe;*.bat;*.cmd|所有文件|*.*";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        string full = dlg.FileName;
                        _portExe.Text = full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)
                            ? full.Substring(baseDir.Length).TrimStart('\\')
                            : Path.GetFileName(full);
                        if (_portLink.Text.Trim().Length == 0)
                        {
                            _portLink.Text = Path.GetFileNameWithoutExtension(full);
                        }
                    }
                }
                else if (_srcRemote.Checked && baseDir.Length > 0)
                {
                    OpenFileDialog dlg = new OpenFileDialog();
                    dlg.Title = "随便挑一个同名程序（只用于自动填相对文件名，路径按学生机目录算）";
                    dlg.Filter = "程序|*.exe;*.bat;*.cmd|所有文件|*.*";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _portExe.Text = Path.GetFileName(dlg.FileName);
                        if (_portLink.Text.Trim().Length == 0) _portLink.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
                    }
                }
                else
                {
                    MessageBox.Show(this, "请先选择/填写软件目录。");
                }
            };
            _portableRow.Controls.Add(browseExe);

            Label nl = Ui.L("快捷方式名", Ui.F85, Ui.Muted);
            nl.Location = new Point(344, 43);
            _portableRow.Controls.Add(nl);

            _portLink = new TextBox();
            Ui.StyleInput(_portLink);
            _portLink.Location = new Point(418, 38);
            _portLink.Width = 130;
            _portableRow.Controls.Add(_portLink);

            _portDesktop = new CheckBox();
            _portDesktop.Text = "公共桌面快捷方式";
            _portDesktop.Font = Ui.F85;
            _portDesktop.AutoSize = true;
            _portDesktop.Checked = true;
            _portDesktop.Location = new Point(562, 40);
            _portableRow.Controls.Add(_portDesktop);
            host.Controls.Add(_portableRow);

            EventHandler sync = delegate
            {
                bool portable = _modePortable.Checked;
                bool remote = _srcRemote.Checked;
                _installRow.Visible = !portable;
                _portableRow.Visible = portable;
                browse.Enabled = !remote;
                browseDir.Enabled = !remote;
                _deployDir.Enabled = !remote;
                _portTarget.Enabled = !remote;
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
                        : "安装包自动上传并静默运行：参数按安装包类型自动选（Inno→/VERYSILENT、NSIS→/S、MSI→/quiet），" +
                          "识别不准可在「附加参数」改；输入法等按用户安装的软件请勾「以登录用户运行」。";
                }
                // 安全提示：装之前必须确认保护已关闭，否则会写满 UWF 缓存导致重启黑屏
                _srcDesc.Text += "  装前自动确认保护已关闭，未生效的机器会跳过。";
            };
            _modeInstall.CheckedChanged += sync;
            _modePortable.CheckedChanged += sync;
            _srcLocal.CheckedChanged += sync;
            _srcRemote.CheckedChanged += sync;
            sync(null, EventArgs.Empty);
        }
        // ------------------------------------------------------------ 自动流程

        /// <summary>主按钮：校验选择 → 一次性合并确认（原 6 步的风险提示都在）→ 自动顺序执行 6 个阶段。</summary>
        private void OnStartClick()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }
            string plan = _modePortable.Checked ? PreparePortablePlan() : PrepareInstallerPlan();
            if (plan == null) return;
            if (!ConfirmStart(t, plan)) return;
            StartAuto();
        }

        /// <summary>校验安装包模式的选择项，返回确认用的摘要；返回 null 表示没填好（已提示）。</summary>
        private string PrepareInstallerPlan()
        {
            bool remote = _srcRemote.Checked;
            string file = (_installer.Text ?? "").Trim();
            if (file.Length == 0)
            {
                MessageBox.Show(this, remote ? "请填写学生机上的安装包完整路径。" : "请选择一个安装包。");
                return null;
            }
            if (!remote && !File.Exists(file))
            {
                MessageBox.Show(this, "请选择一个存在的安装包。");
                return null;
            }
            InstallerInfo pkg = DetectInstaller(file);
            string args = "";
            if (_silent.Checked) args = pkg.SilentArgs;
            string extra = (_extraArgs.Text ?? "").Trim();
            if (extra.Length > 0) args = args.Length > 0 ? args + " " + extra : extra;
            string deployDir = (_deployDir.Text ?? "").Trim();
            if (deployDir.Length == 0) deployDir = @"C:\Windows\Temp\UWFTeacher\deploy";
            return (remote ? "学生机路径：" : "安装包：") + file +
                   "\r\n安装包类型：" + pkg.TypeName +
                   (remote ? "" : "\r\n放到学生机：" + deployDir) +
                   "\r\n安装方式：" + (args.Length > 0 ? "静默安装（参数 " + args + "）" : "不加静默参数（可能弹安装界面）") +
                   (_interactive.Checked ? "，以登录用户身份运行" : "") +
                   (_wait.Checked ? "，等待安装结束" : "，不等待安装结束");
        }

        /// <summary>校验便携版模式的选择项，返回确认用的摘要；返回 null 表示没填好（已提示）。</summary>
        private string PreparePortablePlan()
        {
            bool remote = _srcRemote.Checked;
            string dir = (_portDir.Text ?? "").Trim();
            string exeRel = (_portExe.Text ?? "").Trim().Replace('/', '\\').TrimStart('\\');
            string linkName = (_portLink.Text ?? "").Trim();
            bool desktop = _portDesktop.Checked;
            if (dir.Length == 0) { MessageBox.Show(this, remote ? "请填写学生机上的目录完整路径。" : "请选择便携版软件的文件夹。"); return null; }
            if (!remote && !Directory.Exists(dir)) { MessageBox.Show(this, "文件夹不存在：" + dir); return null; }
            if (exeRel.Length == 0) { MessageBox.Show(this, "请填写快捷启动程序（目录内的相对路径，如 MyApp.exe）。"); return null; }
            if (desktop && linkName.Length == 0) { MessageBox.Show(this, "请填写快捷方式名称。"); return null; }
            string targetParent = (_portTarget.Text ?? "").Trim();
            if (targetParent.Length == 0) targetParent = @"C:\Program Files";
            return (remote ? "学生机目录：" : "本地目录：") + dir +
                   (remote ? "" : "\r\n装到学生机：" + targetParent + "\\<目录名>") +
                   "\r\n快捷启动程序：" + exeRel +
                   (desktop ? "\r\n公共桌面快捷方式：" + linkName : "\r\n（不创建快捷方式）");
        }

        /// <summary>
        /// 开始前的一次性确认：把原 6 步各自的风险提示合并进一个弹窗，之后 6 个阶段自动连续执行、不再逐步确认。
        /// </summary>
        private bool ConfirmStart(List<Machine> t, string plan)
        {
            int n = t.Count;
            string text =
                "点「确定」后将自动连续执行 6 个阶段（中途不再逐步确认），目标 " + n + " 台计算机。\r\n\r\n" +
                "【1 关闭保护】将给 " + n + " 台机器排队“关闭 UWF 保护”（暂停还原），重启后系统暂时不再还原，这时才能把软件真正装进去；" +
                "装完必须执行“恢复还原”，否则这些机器会一直不还原。\r\n\r\n" +
                "【2 重启】这些计算机会立即重启，请确认没有学生正在使用。\r\n\r\n" +
                "【3 等待在线】重启后机器离线 1–2 分钟，工具会自动等待所有机器重新上线并确认保护已关闭；若机器一直不在线或保护未关闭，流程会停在这一步。\r\n\r\n" +
                "【4 分发安装】" + plan + "\r\n" +
                "注意：在保护状态下安装，写入会全部进 UWF 缓存，缓存写满后机器重启就会黑屏、进不了桌面——工具装前会逐台确认保护已关闭，未生效的机器会跳过。\r\n\r\n" +
                "【5 恢复还原】将给 " + n + " 台机器重新开启 UWF 保护，重启后生效。安装还没结束就恢复还原并重启，会留下装了一半的系统，重启后可能黑屏" +
                (_modePortable.Checked || _wait.Checked
                    ? "（安装阶段会等每台机器装完再继续）"
                    : "（当前未勾选「等待安装结束」，请确认安装可以在后台安全中断）") + "。\r\n\r\n" +
                "【6 重启生效】最后将重启这些计算机，让恢复保护生效；重启后学生机回到全盘保护状态，软件仍在。请确认没有学生正在使用。\r\n\r\n" +
                "确认开始？";
            return Confirm("开始自动安装", text);
        }

        private void StartAuto()
        {
            _stopAuto = false;
            _autoPhase = 0;
            LogLine("自动流程开始：目标 " + Checked().Count + " 台，依次执行 6 个阶段。");
            RunPhase(0);
        }

        /// <summary>执行第 idx 个阶段；RunStep/DoInstall 返回时遮罩已关，交给 AfterPhase 决定继续还是停。</summary>
        private void RunPhase(int idx)
        {
            _autoPhase = idx;
            if (idx == 0)
                RunStep("暂停还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "disable", m.State); }, _s1);
            else if (idx == 1)
                RunStep("重启", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s2);
            else if (idx == 2)
                RunStep("等待在线", delegate(Machine m) { return WaitOnlineResult(m); }, _s3);
            else if (idx == 3)
                DoInstall();
            else if (idx == 4)
                RunStep("恢复还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "enable", m.State); }, _s5);
            else if (idx == 5)
                RunStep("重启生效", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s6);
            AfterPhase(idx);
        }

        /// <summary>阶段收尾：取消→停；有失败→停并提示；全部完成→收尾；否则自动进入下一阶段。</summary>
        private void AfterPhase(int idx)
        {
            if (_stopAuto) { StopAuto("已取消", "已取消"); return; }
            if (_lastBad > 0) { StopAuto("阶段失败", "已停止"); return; }
            if (idx >= 5) { FinishAuto(); return; }
            RunPhase(idx + 1);
        }

        /// <summary>流程停止：没执行到的阶段标成「已取消/已停止」，解锁界面。</summary>
        private void StopAuto(string why, string restText)
        {
            int stopped = _autoPhase;
            _autoPhase = -1;
            StepUi[] all = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = stopped + 1; i < all.Length; i++) SetStatus(all[i], restText, Ui.Muted);
            SetButtons(true);
            LogLine("自动流程停止（" + why + "）：第 " + (stopped + 1) + " 个阶段之后的操作没有执行。");
            if (why == "阶段失败")
            {
                MessageBox.Show(this,
                    "阶段【" + PhaseName(stopped) + "】有 " + _lastBad + " 台失败，自动流程已停止，后续阶段不会执行。\r\n\r\n" +
                    "可在下方日志查看失败原因；处理后再点「开始安装」。",
                    "流程已停止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void FinishAuto()
        {
            _autoPhase = -1;
            _lastDone = "重启生效";
            SetButtons(true);
            RefreshStepState();
            LogLine("自动流程全部完成：学生机已重启并回到全盘保护状态，刚装的软件仍在。");
            MessageBox.Show(this, "6 个阶段全部完成。\r\n\r\n学生机已重启并回到全盘保护状态，刚装的软件仍在。",
                            "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string PhaseName(int idx)
        {
            string[] names = new string[] { "关闭保护", "重启", "等待在线", "分发安装", "恢复还原", "重启生效" };
            return names[idx];
        }

        /// <summary>取消键：未开始（或已结束）直接关窗；执行中请求取消，当前阶段结束后停止后续阶段。</summary>
        private void OnCancelClick()
        {
            if (_autoPhase < 0 && (_runner == null || !_runner.Running))
            {
                Close();
                return;
            }
            _stopAuto = true;
            if (_runner != null) _runner.Cancel();
            LogLine("已请求取消：当前阶段结束后停止，不再执行后续阶段。");
        }

        /// <summary>
        /// 阶段 3 的逐台动作：重启后轮询查询，直到在线且保护已关。
        /// 重启一般 1–2 分钟；超过预算（约 7 分钟）算失败，整个流程停止。
        /// </summary>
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
                    if (ready) return r;      // ExitCode 0 → 成功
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
            if (_machineCount == null || _machineCount.IsDisposed) return;
            _machineCount.Text = "已选 " + Checked().Count + " / " + _candidates.Count + " 台";
        }

        /// <summary>生成一个阶段行：阶段名 + 右侧状态 Pill（等待 / 执行中… / 完成 / 失败）。</summary>
        private StepUi MakePhase(int number, string title)
        {
            Panel row = new Panel();
            row.BackColor = Ui.CardBg;

            Label name = Ui.L(number + "  " + title, Ui.F9, Ui.TextColor);
            name.Location = new Point(4, 7);
            row.Controls.Add(name);

            Pill status = new Pill("等待");
            status.Width = 132;
            row.Controls.Add(status);
            row.Resize += delegate { status.Location = new Point(row.ClientSize.Width - status.Width - 4, 2); };

            StepUi ui = new StepUi();
            ui.Row = row;
            ui.Status = status;
            return ui;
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

        private void LogLine(string text)
        {
            if (_log == null || _log.IsDisposed) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            Log.Info("[远程安装] " + text);
        }

        /// <summary>线程安全的日志：复制 / 安装跑在工作线程上，直接碰控件会抛跨线程异常。</summary>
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

        /// <summary>
        /// 刷新“现在到底在干什么”。遮罩盖住了整个向导，只改底部那行（_progressText）老师根本看不到，
        /// 所以遮罩里的说明也要一起更新——否则界面上永远停在“正在处理 1 台计算机”。
        /// </summary>
        private void Beat(string text)
        {
            SetProgressActivity(text);
            if (_busy != null) _busy.SetProgress(-1, -1, text);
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

        /// <summary>
        /// 识别安装包类型，给出真正管用的静默参数。
        /// exe 统一塞 /S 只对 NSIS 系有效：Inno Setup 要 /VERYSILENT，不认识 /S 会弹一个
        /// 系统会话里没人看得见的界面——表现就是“装不上、不报错、还一直不结束”。
        /// </summary>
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
                // 识别不出来先按最常见的 NSIS 习惯给 /S，日志里会说明，装不上再换
                info.SilentArgs = "/S";
            }
            return info;
        }

        /// <summary>取安装包头尾的 ASCII 特征串（类型标记一般在文件开头，个别在结尾）。</summary>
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

        /// <summary>阶段行状态 Pill：按语义色映射（绿=完成、琥珀=执行/警告、蓝=进行中、灰=等待/取消）。</summary>
        private void SetStatus(StepUi step, string text, Color color)
        {
            if (step == null || step.Status == null || step.Status.IsDisposed) return;
            int w = step.Status.Width;
            if (color == Ui.Green) step.Status.Update(text, Ui.TextColor, Ui.SoftGreen, Ui.Green, w);
            else if (color == Ui.Amber) step.Status.Update(text, Ui.TextColor, Ui.SoftAmber, Ui.Amber, w);
            else if (color == Ui.Accent) step.Status.Update(text, Ui.TextColor, Ui.SoftBlue, Ui.Accent, w);
            else if (color == Ui.Red) step.Status.Update(text, Ui.TextColor, Ui.SoftRed, Ui.Red, w);
            else step.Status.Update(text, Ui.Muted, Ui.SoftGray, Ui.MutedLight, w);
        }

        private bool Confirm(string title, string text)
        {
            return MessageBox.Show(this, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                                   MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }

        // ---------------------------------------------------------------- steps

        /// <summary>
        /// 开始等待：弹出模态遮罩挡住向导里的所有按钮。
        /// 远程操作重复点击会在学生机/教师端堆并发，严重的会卡死，所以等待期间一律不准再点。
        /// </summary>
        private void ShowBusy(string title, string text, int total)
        {
            CloseBusy();
            SetBusyPill(true);
            _busy = new BusyForm(title, text, total, delegate
            {
                if (_autoPhase >= 0) _stopAuto = true;   // 自动流程中从遮罩取消 = 取消整个流程
                if (_runner != null) _runner.Cancel();
            });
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

        /// <summary>遮罩被“取消”提前关掉时：后台还在收尾，先把界面放出来并说明情况。返回 true 表示调用方应直接返回。</summary>
        private bool HandleBusyCancelled(string what, StepUi step)
        {
            if (_runner == null || !_runner.Running) return false;
            SetButtons(true);
            if (step != null) SetStatus(step, "已取消（收尾中）", Ui.Amber);
            LogLine("已请求取消「" + what + "」，正在结束已经发出的操作；界面已解锁。");
            return true;
        }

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
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：" + title + (title == "等待在线" ? " 确认完成" : " 已提交")); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int done, int total)
            {
                UpdateBusy(done, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                if (_stopAuto) SetStatus(step, "已取消", Ui.Amber);
                else SetStatus(step, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine(title + "结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (title == "暂停还原") LogLine("关闭保护已提交，自动进入下一阶段：重启。");
                if (title == "重启") LogLine("重启命令已提交，自动进入下一阶段：等待机器重新上线（约 1–2 分钟）。");
                if (title == "恢复还原") LogLine("恢复还原已提交，自动进入下一阶段：重启生效。");
                if (title == "重启生效") LogLine("全部完成。学生机已回到全盘保护状态，软件仍在。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = title;
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled(title, step);
        }

        /// <summary>
        /// 检查每台机器当前的 UWF 状态。quiet=true 是“自动检查”（向导打开时跑一次），
        /// 不弹提示框、日志只留摘要——阶段 3「等待在线」由 WaitOnlineResult 逐台轮询完成。
        /// </summary>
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

            SetStatus(_s3, "检测中…", Ui.Accent);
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
                    { if (!quiet) LogLine("  √ " + m.Name + " 在线，UWF 保护已关闭（可以安装）"); }
                    else if (m.State.UwfPresent)
                    {
                        guarded++;
                        if (!quiet)
                        {
                            // 过滤器开着、但磁盘保护还没在当前会话生效（排队中）：
                            // 这种“半生效”状态最容易误判，单独说清楚该怎么处理。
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
            _runner.Progress = delegate(int done, int total)
            {
                UpdateBusy(done, total, null);
            };
            _runner.Finished = delegate
            {
                SetButtons(true);
                bool ready = online == targets.Count && guarded == 0;
                SetStatus(_s3, guarded > 0 ? "未关保护 " + guarded + " 台"
                                : (online == targets.Count ? "在线 " + online + " / " + targets.Count
                                    : "离线 " + (targets.Count - online) + " 台"),
                          ready ? Ui.Green : Ui.Amber);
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
            };
            _runner.Start(targets);
            WaitBusy();
            if (HandleBusyCancelled("检测在线状态", _s3)) return;

            // 遮罩关掉之后再弹提示，否则提示框会被压在模态遮罩下面
            if (!quiet && guarded > 0)
            {
                MessageBox.Show(this,
                    "有 " + guarded + " 台机器在线，但仍在 UWF 保护状态 —— 说明“关闭保护”还没真正生效（通常是重启没成功，比如有程序阻止了重启）。\r\n\r\n" +
                    "现在安装有风险：安装内容会全部写进 UWF 缓存，缓存写满后机器重启就会黑屏、进不了桌面。\r\n\r\n" +
                    "请先重启这些机器，等它们真的重启后再开始安装。\r\n\r\n" +
                    "另：如果日志里写着“磁盘保护还在排队（当前会话未生效）”，说明过滤器虽然开着、但磁盘保护还没生效——" +
                    "先用重启让它生效（用重启，不要关机再开机），再继续。",
                    "UWF 保护还没关闭", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>向导打开后自动跑一次状态检查，阶段 Pill 直接反映每台机器当前进展。</summary>
        private void AutoCheckState()
        {
            if (_runner != null && _runner.Running) return;
            CheckOnline(true);
        }

        /// <summary>
        /// 按每台机器最近一次查到的状态刷新阶段行 Pill（仅空闲时调用，自动流程中由流程自己维护）：
        /// 已经关过保护的机器，开始安装时会自动跳过对应动作。
        /// </summary>
        private void RefreshStepState()
        {
            if (_autoPhase >= 0) return;   // 自动流程中：阶段 Pill 由流程自己维护
            List<Machine> targets = Checked();
            if (targets.Count == 0) targets = _candidates;
            int total = targets.Count;
            if (total == 0) return;

            int off = 0, queued = 0, on = 0, resumeQueued = 0, unknown = 0;
            foreach (Machine m in targets)
            {
                RemoteState st = m.State;
                if (st == null || !st.Ok) { unknown++; continue; }
                if (!st.UwfPresent) { off++; continue; }                       // 没装 UWF：本来就保留
                if (st.ServicingCurrent) { off++; continue; }                  // 维修模式：也不还原
                if (!st.FilterCurrent && st.FilterNext) { resumeQueued++; continue; }  // 已排队恢复，等重启
                if (!st.FilterCurrent) { off++; continue; }                    // 保护已关闭（暂停还原中）
                if (!st.FilterNext) { queued++; continue; }                    // 已排队关闭，等重启
                on++;                                                          // 仍在保护
            }

            // 阶段 1：关闭保护
            if (off == total)
                SetStatus(_s1, "保护已全部关闭", Ui.Green);
            else if (off + queued == total && queued > 0)
                SetStatus(_s1, "已排队关闭 " + queued + " 台，待重启", Ui.Amber);
            else if (off > 0 || queued > 0)
                SetStatus(_s1, "已关闭 " + off + " / 排队 " + queued, Ui.Amber);
            else if (unknown == total)
                SetStatus(_s1, "未检测", Ui.Muted);
            else
                SetStatus(_s1, "等待", Ui.Muted);

            // 阶段 2：重启
            if (queued > 0)
                SetStatus(_s2, "需重启生效 " + queued + " 台", Ui.Amber);
            else if (off == total)
                SetStatus(_s2, "保护已关闭", Ui.Green);
            else
                SetStatus(_s2, "等待", Ui.Muted);

            // 阶段 3：等待在线
            if (unknown > 0)
                SetStatus(_s3, "未确认 " + unknown + " 台", Ui.Amber);
            else if (off == total)
                SetStatus(_s3, "全部在线，保护已关", Ui.Green);
            else
                SetStatus(_s3, "等待", Ui.Muted);

            // 阶段 5/6：只要还有机器没恢复保护，就一直提醒
            bool done = _lastDone == "重启生效";
            if (done)
            {
                SetStatus(_s5, "已恢复保护（完成）", Ui.Green);
                SetStatus(_s6, "已重启生效（完成）", Ui.Green);
            }
            else
            {
                if (resumeQueued > 0)
                    SetStatus(_s5, "已排队恢复 " + resumeQueued + " 台，等重启", Ui.Amber);
                else if (off > 0)
                    SetStatus(_s5, "当前未还原 " + off + " 台，装完必须恢复", Ui.Amber);
                else
                    SetStatus(_s5, "等待", Ui.Muted);

                SetStatus(_s6, "等待", Ui.Muted);
            }

            LogLine("自动判断进度：保护已关闭 " + off + " 台、排队关闭 " + queued + " 台、仍在保护 " + on +
                    " 台、排队恢复 " + resumeQueued + " 台、未确认 " + unknown + " 台。");
        }

        /// <summary>
        /// 安装前的硬性闸口：学生机必须真的关闭了 UWF 保护（filter 已停用）。
        /// 在保护状态下安装，写入会全部进 UWF 缓存；缓存写满后机器重启会黑屏、进不了桌面。
        /// 返回空字符串表示可以安装，否则返回跳过原因。
        /// </summary>
        private string ProtectionBlock(Machine m)
        {
            RemoteState st = Remote.Query(TargetFor(m), 20000);
            m.State = st;
            if (st == null || !st.Ok)
                return "读不到 UWF 状态，已跳过安装" +
                       (st != null && st.Error.Length > 0 ? "（" + Ui.Short(st.Error, 80) + "）" : "。");
            if (!st.UwfPresent) return "";      // 本来就没有 UWF，装哪都直接保存
            if (st.InMaintenance) return "";    // 保护已关闭（或维修模式中）
            if (st.FilterCurrent && !st.FilterNext)
                return "关闭保护已排队但还没重启生效，已跳过安装。";
            return "仍在 UWF 保护状态（还没关闭保护），已跳过安装。";
        }

        private void DoInstall()
        {
            if (_modePortable.Checked) DoPortable();
            else DoInstaller();
        }

        private void DoInstaller()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }

            bool remote = _srcRemote.Checked;
            string file = (_installer.Text ?? "").Trim();
            if (file.Length == 0)
            {
                MessageBox.Show(this, remote ? "请填写学生机上的安装包完整路径。" : "请选择一个安装包。");
                return;
            }
            if (!remote && !File.Exists(file))
            {
                MessageBox.Show(this, "请选择一个存在的安装包。");
                return;
            }
            // 静默参数按“识别出来的安装包类型”自动选，老师不用填：
            // Inno Setup→/VERYSILENT…，NSIS→/S，MSI→/quiet /norestart。
            // 以前 exe 一律塞 /S：Inno 系不认，会弹一个系统会话里没人看得见的界面，就是“装不上”。
            InstallerInfo pkg = DetectInstaller(file);
            string args = "";
            if (_silent.Checked) args = pkg.SilentArgs;
            string extra = (_extraArgs.Text ?? "").Trim();
            if (extra.Length > 0) args = args.Length > 0 ? args + " " + extra : extra;
            bool wait = _wait.Checked;
            bool interactive = _interactive.Checked;
            string deployDir = (_deployDir.Text ?? "").Trim();
            if (deployDir.Length == 0) deployDir = @"C:\Windows\Temp\UWFTeacher\deploy";

            // 风险与参数摘要已在「开始安装」的合并确认里看过，这里直接执行
            SetStatus(_s4, "安装中…", Ui.Accent);
            SetButtons(false);
            BeginProgress(targets.Count, "准备安装 " + Path.GetFileName(file));
            LogLine("开始" + (remote ? "远程安装" : "分发安装包") + "：" + Path.GetFileName(file) + " → " + targets.Count + " 台。");
            LogLine("安装包类型：" + pkg.TypeName + (args.Length > 0 ? "，静默参数：" + args : "，不加静默参数"));
            if (_silent.Checked && !pkg.Known)
                LogLine("提示：没能识别这个安装包的类型，暂按 NSIS 习惯用 /S。装不上时：去掉「静默安装」重试，" +
                        "或在「附加参数」里填它认的参数（Inno 系用 /VERYSILENT），或勾「以登录用户运行」。");
            if (!interactive)
                LogLine("提示：输入法、浏览器插件这类“按用户安装”的软件，要勾「以登录用户运行」才装得到学生账号下。");
            ShowBusy("正在分发并安装",
                "正在处理 " + targets.Count + " 台计算机（" + Path.GetFileName(file) + "）。下方会实时显示复制进度和安装耗时，请等待。",
                targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
            int parallel = (int)_parallel.Value;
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
                        delegate(long done, long total)
                        {
                            double sec = Math.Max(0.5, (DateTime.Now - copyStart).TotalSeconds);
                            double mbps = done / 1048576.0 / sec;
                            string percent = total > 0 ? "（" + (done * 100 / total) + "%）" : "";
                            string left = "";
                            if (total > 0 && mbps > 0.05)
                                left = "，约剩 " + FmtDur((int)((total - done) / 1048576.0 / mbps));
                            Beat("复制到 " + m.Name + "：" + Mb(done) + " / " + Mb(total) + percent +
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
                    // 超过 2 分钟没结束就提醒常见原因，别让老师对着遮罩干等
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
                    // 以登录用户身份：计划任务在用户的会话里跑，安装界面会出现在学生机屏幕上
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
                    // 直接启动安装包本身，盯它自己的 PID。
                    // 不要用 cmd 包一层再去等：那样会连安装包拉起的子进程一起等，
                    // 表现就是“安装永远不结束、取消也没反应”。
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
                    m.LastError = Ui.Short(r.StdErr, 200);
                    PostLog("  × " + m.Name + " 等待超时（已等 " + FmtDur(runSeconds) + "）：" + m.LastError);
                    return;
                }
                if (r.ExitCode != 0 && r.StdErr.Length > 0 && string.IsNullOrEmpty(r.StdOut))
                {
                    m.LastError = Ui.Short(r.StdErr, 200);
                    PostLog("  × " + m.Name + " 启动方式有问题（用时 " + FmtDur(runSeconds) + "）：" + m.LastError);
                    return;
                }

                // 无论成败都把安装包自己的输出打出来：这是“装了没反应”时唯一的线索
                string output = (r.StdOut ?? "").Trim();
                if (output.Length > 0)
                {
                    foreach (string line in output.Replace("\r", "").Split('\n'))
                    {
                        string s = line.TrimEnd();
                        if (s.Length > 0) PostLog("      " + Ui.Short(s, 200));
                    }
                }

                if (r.ExitCode != 0)
                {
                    m.LastError = "安装包返回非 0 退出码 " + r.ExitCode + (output.Length > 0 ? "：" + Ui.Short(output, 120) : "") +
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
                SetButtons(true);
                FinishProgress("安装结束：成功 " + ok + " 台，失败 " + bad + " 台");
                if (_stopAuto) SetStatus(_s4, "已取消", Ui.Amber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine("安装结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：处理后再重新点「开始安装」。");
                else LogLine("安装阶段结束，接下来自动恢复还原并重启生效。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "安装";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled(_modePortable.Checked ? "部署便携版" : "分发并安装", _s4);
        }

        private void DoPortable()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { MessageBox.Show(this, "请先勾选计算机。"); return; }

            bool remote = _srcRemote.Checked;
            string dir = (_portDir.Text ?? "").Trim();
            string exeRel = (_portExe.Text ?? "").Trim().Replace('/', '\\').TrimStart('\\');
            string linkName = (_portLink.Text ?? "").Trim();
            bool desktop = _portDesktop.Checked;

            if (dir.Length == 0) { MessageBox.Show(this, remote ? "请填写学生机上的目录完整路径。" : "请选择便携版软件的文件夹。"); return; }
            if (!remote && !Directory.Exists(dir)) { MessageBox.Show(this, "文件夹不存在：" + dir); return; }
            if (exeRel.Length == 0) { MessageBox.Show(this, "请填写快捷启动程序（目录内的相对路径，如 MyApp.exe）。"); return; }
            if (desktop && linkName.Length == 0) { MessageBox.Show(this, "请填写快捷方式名称。"); return; }
            string targetParent = (_portTarget.Text ?? "").Trim();
            if (targetParent.Length == 0) targetParent = @"C:\Program Files";

            // 风险与参数摘要已在「开始安装」的合并确认里看过，这里直接执行
            SetStatus(_s4, "部署中…", Ui.Accent);
            SetButtons(false);
            BeginProgress(targets.Count, "准备部署便携版");
            LogLine("开始部署便携版 → " + targets.Count + " 台。");
            ShowBusy("正在部署便携版", "正在把目录复制到 " + targets.Count + " 台计算机并创建快捷方式，大目录会比较久，请等待。",
                     targets.Count);

            int ok = 0, bad = 0;
            _runner = new FleetRunner(this);
            // 并发与安装包模式一致：向导里的「同时台数」对便携版同样生效（不能悄悄退回全局设置）
            int parallel = (int)_parallel.Value;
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
                        m.LastError = Ui.Short(r.All, 200);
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
                SetButtons(true);
                FinishProgress("部署结束：成功 " + ok + " 台，失败 " + bad + " 台");
                if (_stopAuto) SetStatus(_s4, "已取消", Ui.Amber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Ui.Green : Ui.Amber);
                LogLine("便携版部署结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                if (bad > 0) LogLine("失败的机器多数是“UWF 保护还没关闭”被主动跳过：处理后再重新点「开始安装」。");
                else LogLine("部署阶段结束，接下来自动恢复还原并重启生效。");
                _lastOk = ok;
                _lastBad = bad;
                _lastDone = "安装";
                if (_autoPhase < 0) RefreshStepState();
                CloseBusy();
            };
            _runner.Start(targets);
            WaitBusy();
            HandleBusyCancelled(_modePortable.Checked ? "部署便携版" : "分发并安装", _s4);
        }

        private string BuildInstallCommand(string remotePath, string localFile, string args)
        {
            if (localFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                return "msiexec.exe /i \"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
            if (localFile.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || localFile.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                return "cmd.exe /c \"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
            return "\"" + remotePath + "\"" + (args.Length > 0 ? " " + args : "");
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
            if (_startButton != null) _startButton.Enabled = enabled;
            if (_list != null) _list.Enabled = enabled;
        }
    }
}
