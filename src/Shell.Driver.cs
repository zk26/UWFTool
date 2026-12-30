using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // 「更多功能 / 打驱动」：收集驱动 → 做索引表 → 分发安装，三步全在本页完成。
    // 收集来源可选：教师机本机（pnputil 导出）、指定一台学生机（远程导出后拷回教师机）、
    // 或老师自己已下载好的驱动文件夹。索引表按 .inf 解析硬件 ID，执行时每台机器
    // 只挑它缺驱动设备能匹配上的驱动包分发安装。6 阶段流程与安装/卸载一致：
    // 关保护 → 重启 → 等在线 → 分发并安装驱动 → 恢复还原 → 重启生效。
    public partial class WShell
    {
        private WDriverWizard _drvFlow;

        private Grid BuildDriverPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _drvFlow = new WDriverWizard(this, _settings, TargetFor, delegate { return !_closed; });
            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            AddCard(stack, StatusBanner(_drvFlow.StatusRow));
            stack.Children.Add(_drvFlow);
            return page;
        }
    }

    /// <summary>打驱动流程面板：收集 / 索引 / 勾机器 / 6 阶段执行，全部嵌在页面里。</summary>
    public class WDriverWizard : Grid
    {
        private class StepUi
        {
            public FrameworkElement Row;
            public Border RowCard;      // 整行软底（执行中蓝 / 完成绿），与「安装四步」样式一致
            public Border Pill;
        }

        /// <summary>一个驱动包：教师机本地目录 + 从 .inf 解析出的硬件 ID 索引。</summary>
        public class DriverPkg
        {
            public string Dir = "";
            public string Name = "";
            public string Provider = "";
            public List<string> Infs = new List<string>();
            public List<string> Ids = new List<string>();
            public bool Enabled = true;   // 索引表里可停用：停用的包不参与分发安装
        }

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

        private Wui.Dropdown _srcPick;
        private TextBox _drvDir;
        private WinButton _collectBtn, _indexBtn;
        private WinButton _cancelCollectBtn;   // 取消收集：只在收集进行中亮起
        private volatile bool _stopSrc;        // 收集取消标记：本地 pnputil 杀进程、远程跳过拷回、不再建索引
        private Popup _openPop;                // 当前打开的单元格下拉（点其他地方时只关它、不触发行点击）
        private bool _swallowNextClick;        // 下拉开着时点到了格子/行：吞掉这次点击，只负责关闭下拉
        private TextBlock _srcStatus;
        private Border _indexHead;           // 索引表真表格：固定表头
        private StackPanel _indexRows;       // 行容器（滚动区内）
        private ScrollViewer _indexScroll;
        private string _indexRoot = "";      // 索引表文件所在目录，格子改动写回 uwf_index.db
        private TextBlock _indexSummary;
        private Border _inputCard1, _inputCard2;
        private WinButton _startButton, _cancelButton;
        private TextBox _log;
        private TextBlock _progressText;
        private Border _busyPill;

        private StepUi _s1, _s2, _s3, _s4, _s5, _s6;
        private StepUi _runningStep;
        private int _runDone = -1, _runTotal;
        private string _runLabel = "执行中";
        private FleetRunner _runner;
        private int _autoPhase = -1;
        private bool _stopAuto;
        private int _lastOk, _lastBad;

        private readonly HashSet<Machine> _alreadyOff = new HashSet<Machine>();
        private readonly object _alreadyOffLock = new object();

        private readonly List<DriverPkg> _pkgs = new List<DriverPkg>();
        private readonly object _pkgLock = new object();
        private bool _busySrc;   // 收集 / 建索引进行中：按钮禁用，开始按钮也不让点

        public bool IsRunning { get { return _autoPhase >= 0 || (_runner != null && _runner.Running); } }

        private static readonly Regex HwIdRegex = new Regex(
            @"(?i)(\b(PCI|USB|ACPI|HDAUDIO|SCSI|IDE|ROOT|SW|DISPLAY|MONITOR|SERENUM)\\|\*)[A-Za-z0-9_.&%-]+(\\[A-Za-z0-9_.&%-]+)*",
            RegexOptions.Compiled);

        public WDriverWizard(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory, Func<bool> alive)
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

        /// <summary>切到本页时刷新：候选机器列表 + 驱动来源下拉（第 0 项固定为教师机本机）。</summary>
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

            string[] items = new string[_candidates.Count + 1];
            items[0] = "教师机本机";
            for (int i = 0; i < _candidates.Count; i++) items[i + 1] = "学生机 " + _candidates[i].DisplayName + "（" + _candidates[i].Name + "）";
            int keep = _srcPick.SelectedIndex;
            _srcPick.Items = items;
            _srcPick.SetIndex(keep >= 0 && keep < items.Length ? keep : 0);
        }

        private void BuildFlow(StackPanel body)
        {
            // ---------------- 驱动来源卡
            StackPanel sBody;
            Border sCard = Wui.Card("驱动来源（先收集，再做索引表）", out sBody, null);
            Grid modeRow = new Grid();
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock sl = Wui.Text("来源", Wui.SizeBody, false, Wui.KText);
            sl.VerticalAlignment = VerticalAlignment.Center;
            modeRow.Children.Add(sl);
            _srcPick = new Wui.Dropdown();
            _srcPick.Items = new string[] { "教师机本机" };
            _srcPick.SetIndex(0);
            _srcPick.Width = 320;
            _srcPick.HorizontalAlignment = HorizontalAlignment.Left;
            _srcPick.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(_srcPick, 1);
            modeRow.Children.Add(_srcPick);
            sBody.Children.Add(modeRow);

            Grid dirRow = new Grid();
            dirRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock dl = Wui.Text("存放/已有驱动路径", Wui.SizeBody, false, Wui.KText);
            dl.VerticalAlignment = VerticalAlignment.Center;
            dirRow.Children.Add(dl);
            _drvDir = Wui.Input(Path.Combine(Paths.DataDir, "drivers"));
            _drvDir.Margin = new Thickness(Wui.Space.Md, 0, Wui.Space.Md, 0);
            Grid.SetColumn(_drvDir, 1);
            dirRow.Children.Add(_drvDir);
            WinButton drvBrowse = Wui.Button("浏览…");
            drvBrowse.Click += delegate
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = "选择驱动收集存放的目录";
                if (!Directory.Exists(_drvDir.Text.Trim())) dlg.SelectedPath = _drvDir.Text.Trim();
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _drvDir.Text = dlg.SelectedPath;
            };
            Grid.SetColumn(drvBrowse, 2);
            dirRow.Children.Add(drvBrowse);
            sBody.Children.Add(dirRow);

            // 三个按钮一排，状态提示放第二行（顺带修掉旧布局里 _srcStatus 被创建两次、第一处永远不刷新的问题）
            Grid btnRow = new Grid();
            btnRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            StackPanel collectBtns = Wui.HStack();
            _collectBtn = Wui.PrimaryButton("收集驱动并建索引");
            _collectBtn.Padding = new Thickness(14, 6, 14, 7);
            _collectBtn.Click += delegate { CollectDrivers(); };
            collectBtns.Children.Add(_collectBtn);
            _cancelCollectBtn = Wui.Button("取消收集");
            _cancelCollectBtn.Padding = new Thickness(14, 6, 14, 7);
            _cancelCollectBtn.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _cancelCollectBtn.IsEnabled = false;   // 只有开始收集了才亮
            _cancelCollectBtn.Click += delegate
            {
                if (!_busySrc) return;
                _stopSrc = true;
                _cancelCollectBtn.IsEnabled = false;
                SetSrcStatus("正在取消收集…", Wui.KAmber);
                LogLine("用户取消收集驱动。");
            };
            collectBtns.Children.Add(_cancelCollectBtn);
            _indexBtn = Wui.Button("只重建索引表");
            _indexBtn.Padding = new Thickness(14, 6, 14, 7);
            _indexBtn.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _indexBtn.Click += delegate { BuildIndexFromFolder(_drvDir.Text.Trim()); };
            collectBtns.Children.Add(_indexBtn);
            btnRow.Children.Add(collectBtns);
            sBody.Children.Add(btnRow);

            _srcStatus = Wui.Text("还没收集驱动。收集后自动生成索引表；已有驱动就把路径填进「存放/已有驱动路径」，点「只重建索引表」。", Wui.SizeCap, false, Wui.KTextMut);
            _srcStatus.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            _srcStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            sBody.Children.Add(_srcStatus);
            body.Children.Add(sCard);
            _inputCard1 = sCard;

            // ---------------- 索引表卡
            StackPanel iBody;
            Border iCard = Wui.Card("索引表（驱动包 → 硬件 ID）", out iBody, null);
            _indexSummary = Wui.Text("索引表为空：先收集驱动或选择驱动文件夹。", Wui.SizeCap, false, Wui.KTextMut);
            iBody.Children.Add(_indexSummary);
            // 真表格：固定表头 + 滚动行区。每个可编辑格子点击弹出下拉（启用/包名/Provider/主硬件 ID），
            // inf 数是解析出的固定事实，只读展示
            _indexHead = IndexHeader();
            _indexHead.Visibility = Visibility.Collapsed;
            iBody.Children.Add(_indexHead);
            _indexRows = new StackPanel();
            _indexScroll = new ScrollViewer();
            _indexScroll.MaxHeight = 320;
            _indexScroll.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            _indexScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _indexScroll.Content = _indexRows;
            _indexScroll.Visibility = Visibility.Collapsed;
            iBody.Children.Add(_indexScroll);
            body.Children.Add(iCard);
            _inputCard2 = iCard;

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

            // ---------------- 执行阶段卡
            StackPanel phBody;
            Border phCard = Wui.Card("执行阶段", out phBody, null);
            _s1 = MakePhase(1, "关闭保护（暂停还原）");
            _s2 = MakePhase(2, "重启机器");
            _s3 = MakePhase(3, "等待在线，确认保护已关");
            _s4 = MakePhase(4, "分发并安装驱动");
            _s5 = MakePhase(5, "恢复还原（重新开启保护）");
            _s6 = MakePhase(6, "重启生效（完成）");
            StepUi[] rows = new StepUi[] { _s1, _s2, _s3, _s4, _s5, _s6 };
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
            TextBlock tip = Wui.Wrap(Wui.Text("机房硬件不一时，对每种型号的机器各收集一次，索引自动合并；执行时每台机器只装它缺驱动设备能匹配上的包。", Wui.SizeTiny, false, Wui.KTextMut2));
            tip.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(tip);
            _cancelButton = Wui.Button("取消");
            _cancelButton.Padding = new Thickness(16, 7, 16, 8);
            _cancelButton.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _cancelButton.VerticalAlignment = VerticalAlignment.Center;
            _cancelButton.Click += delegate { OnCancelClick(); };
            Grid.SetColumn(_cancelButton, 1);
            foot.Children.Add(_cancelButton);
            _startButton = Wui.PrimaryButton("开始打驱动");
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
            SetStatus(_s6, "等待", Wui.KTextMut);
            UpdateMachineCount();

            // 进页面自动加载上次建好的索引表（有的话）
            Loaded += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    lock (_pkgLock)
                    {
                        if (_pkgs.Count == 0) LoadSavedIndex(_drvDir.Text.Trim());
                    }
                }), DispatcherPriority.ApplicationIdle);
            };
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

        // ------------------------------------------------------------ 收集 / 索引

        private string DriverRoot()
        {
            string dir = (_drvDir.Text ?? "").Trim();
            if (dir.Length == 0) dir = Path.Combine(Paths.DataDir, "drivers");
            return dir;
        }

        /// <summary>收集驱动：从教师机本机或选中的一台学生机 pnputil 导出全部驱动，随后自动建索引表。</summary>
        private void CollectDrivers()
        {
            if (_busySrc) return;
            int src = _srcPick.SelectedIndex;
            if (src > 0 && src - 1 >= _candidates.Count) { Wui.Message(_owner, "提示", "请选择一台学生机作为收集来源。"); return; }
            string root = DriverRoot();

            _busySrc = true;
            _stopSrc = false;
            _collectBtn.IsEnabled = false;
            _indexBtn.IsEnabled = false;
            _cancelCollectBtn.IsEnabled = true;
            Machine srcM = src > 0 ? _candidates[src - 1] : null;
            string srcName = srcM != null ? srcM.DisplayName + "（" + srcM.Name + "）" : "教师机本机";
            SetSrcStatus("正在从 " + srcName + " 收集驱动…（pnputil 导出，可能要几分钟）", Wui.KAmber);
            LogLine("开始收集驱动：来源 " + srcName + "，存到 " + root);

            Func<bool> alive = _alive;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                string err = "";
                try
                {
                    Directory.CreateDirectory(root);
                    if (srcM == null)
                    {
                        err = ExportDriversLocal(root);
                    }
                    else
                    {
                        err = ExportDriversRemote(srcM, root);
                    }
                    if (_stopSrc) err = "已取消";           // 取消后不再建索引，已导出的部分保留
                    else if (err.Length == 0) BuildIndex(root);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
                bool cancelled = _stopSrc;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _busySrc = false;
                    _stopSrc = false;
                    _collectBtn.IsEnabled = true;
                    _indexBtn.IsEnabled = true;
                    _cancelCollectBtn.IsEnabled = false;
                    if (cancelled)
                    {
                        SetSrcStatus("已取消收集。已导出的驱动保留，可点「只重建索引表」生成索引。", Wui.KAmber);
                        LogLine("收集驱动已取消。");
                        return;
                    }
                    if (err.Length > 0)
                    {
                        SetSrcStatus("收集失败：" + err, Wui.KRed);
                        LogLine("收集驱动失败：" + err);
                        return;
                    }
                    int n;
                    lock (_pkgLock) n = _pkgs.Count;
                    SetSrcStatus("收集完成，索引表已合并：共 " + n + " 个驱动包（不同型号的机器可分别收集，自动合并）。", Wui.KGreen);
                    LogLine("收集驱动完成：" + n + " 个驱动包，索引表已更新。");
                }));
            });
        }

        /// <summary>教师机本机导出驱动（pnputil /export-driver，Win8+ 可用）。每 200ms 查一次取消标记，取消即杀进程。</summary>
        private string ExportDriversLocal(string dir)
        {
            ProcessStartInfo psi = new ProcessStartInfo("pnputil.exe", "/export-driver * \"" + dir.TrimEnd('\\') + "\"");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                while (!p.WaitForExit(200))
                {
                    if (_stopSrc)
                    {
                        try { p.Kill(); } catch { }
                        return "已取消";
                    }
                }
                if (_stopSrc) return "已取消";
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                if (p.ExitCode != 0) return "pnputil 退出码 " + p.ExitCode + "：" + Wui.Short(output, 200);
            }
            return "";
        }

        /// <summary>学生机导出驱动：远程执行 pnputil，再把导出的目录拷回教师机，最后清掉学生机上的临时目录。
        /// 取消时：远程 pnputil 无法中断（等它跑完），拷回阶段跳过并照常清理临时目录。</summary>
        private string ExportDriversRemote(Machine m, string localRoot)
        {
            const string remoteTmp = @"C:\Windows\Temp\UWFTeacher\drv_src";
            // pnputil /export-driver 要求目标目录必须已存在，否则报「缺少或无效的目标目录」
            UwfResult mk = Remote.Exec(TargetFor(m), "if not exist \"" + remoteTmp + "\" mkdir \"" + remoteTmp + "\"", 60000);
            if (!mk.Ok) return "学生机上创建临时目录失败：" + Wui.Short(mk.All, 200);
            UwfResult r = Remote.Exec(TargetFor(m), "pnputil.exe /export-driver * \"" + remoteTmp + "\"", 600000);
            if (!r.Ok) return "学生机导出失败：" + Wui.Short(r.All, 200);
            if (_stopSrc)
            {
                Remote.Exec(TargetFor(m), "rd /s /q \"" + remoteTmp + "\"", 60000);
                return "已取消";
            }

            string unc = Remote.UncOf(TargetFor(m), remoteTmp);
            if (!Directory.Exists(unc)) return "学生机上没找到导出目录：" + remoteTmp;
            bool stopped = false;
            foreach (string d in Directory.GetDirectories(unc))
            {
                if (_stopSrc) { stopped = true; break; }
                string name = new DirectoryInfo(d).Name;
                string dest = Path.Combine(localRoot, name);
                CopyDir(d, dest);
            }
            Remote.Exec(TargetFor(m), "rd /s /q \"" + remoteTmp + "\"", 60000);
            if (stopped) return "已取消";
            return "";
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, new DirectoryInfo(d).Name));
        }

        private void BuildIndexFromFolder(string folder)
        {
            if (_busySrc) return;
            string dir = (folder ?? "").Trim();
            if (dir.Length == 0) { Wui.Message(_owner, "提示", "请先在「存放/已有驱动路径」填写驱动根目录。"); return; }
            if (!Directory.Exists(dir)) { Wui.Message(_owner, "提示", "文件夹不存在：" + dir); return; }

            _busySrc = true;
            _collectBtn.IsEnabled = false;
            _indexBtn.IsEnabled = false;
            SetSrcStatus("正在解析 .inf、生成索引表…", Wui.KAmber);
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                string err = "";
                try { BuildIndex(dir); }
                catch (Exception ex) { err = ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _busySrc = false;
                    _collectBtn.IsEnabled = true;
                    _indexBtn.IsEnabled = true;
                    int n;
                    lock (_pkgLock) n = _pkgs.Count;
                    if (err.Length > 0) { SetSrcStatus("建索引失败：" + err, Wui.KRed); return; }
                    SetSrcStatus("索引表已生成：" + n + " 个驱动包。", Wui.KGreen);
                }));
            });
        }

        /// <summary>扫描驱动根目录下所有 .inf，按目录聚合为驱动包，解析硬件 ID 生成索引并落盘。</summary>
        private void BuildIndex(string root)
        {
            List<DriverPkg> pkgs = new List<DriverPkg>();
            if (!Directory.Exists(root)) throw new Exception("目录不存在：" + root);
            foreach (string inf in Directory.GetFiles(root, "*.inf", SearchOption.AllDirectories))
            {
                string dir = Path.GetDirectoryName(inf);
                DriverPkg pkg = null;
                foreach (DriverPkg p in pkgs)
                    if (string.Equals(p.Dir, dir, StringComparison.OrdinalIgnoreCase)) { pkg = p; break; }
                if (pkg == null)
                {
                    pkg = new DriverPkg();
                    pkg.Dir = dir;
                    pkg.Name = new DirectoryInfo(dir).Name;
                    pkgs.Add(pkg);
                }
                pkg.Infs.Add(Path.GetFileName(inf));
                try
                {
                    string text;
                    using (StreamReader rd = new StreamReader(inf, true)) text = rd.ReadToEnd();
                    Match mProv = Regex.Match(text, @"(?im)^Provider\s*=\s*(.+?)\s*$");
                    if (mProv.Success && pkg.Provider.Length == 0) pkg.Provider = mProv.Groups[1].Value.Trim('"', '%');
                    foreach (Match m in HwIdRegex.Matches(text))
                    {
                        string line = text.Substring(0, m.Index);
                        int nl = line.LastIndexOf('\n');
                        if (nl >= 0 && line.Substring(nl + 1).TrimStart().StartsWith(";")) continue;   // 注释行不算
                        string id = m.Value.ToUpperInvariant();
                        if (!pkg.Ids.Contains(id)) pkg.Ids.Add(id);
                    }
                }
                catch { }   // 单个 inf 读不出来就跳过，不影响整包
            }

            // 落盘：一行一个包（含启用状态、目录名），下次进页面直接加载；索引根目录记下来供格子编辑写回
            SaveIndexFile(root, pkgs);
            _indexRoot = root;

            lock (_pkgLock)
            {
                _pkgs.Clear();
                _pkgs.AddRange(pkgs);
            }
            Dispatcher.BeginInvoke(new Action(delegate { RefreshIndexUi(); }));
        }

        /// <summary>读取上次生成的索引表文件（有就用，没有保持空）。</summary>
        private void LoadSavedIndex(string root)
        {
            if (root == null || root.Length == 0) return;
            string file = Path.Combine(root, "uwf_index.db");
            if (!File.Exists(file)) return;
            try
            {
                List<DriverPkg> pkgs = new List<DriverPkg>();
                string baseDir = Path.GetDirectoryName(file);
                _indexRoot = root;
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string[] p = line.Split('|');
                    if (p.Length < 4 || p[0].Length == 0) continue;
                    DriverPkg pkg = new DriverPkg();
                    pkg.Name = p[0];
                    pkg.Provider = p[1];
                    // 第 6 段是真实目录名（索引表里可改名，Name 不再等于目录名），旧文件没有就退回用名称找
                    string dirName = p.Length >= 6 && p[5].Length > 0 ? p[5] : p[0];
                    string dir = Path.Combine(baseDir, dirName);
                    if (Directory.Exists(dir))
                    {
                        pkg.Dir = dir;
                        foreach (string inf in p[2].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                            if (File.Exists(Path.Combine(dir, inf))) pkg.Infs.Add(inf);
                    }
                    foreach (string id in p[3].Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) pkg.Ids.Add(id);
                    if (p.Length >= 5) pkg.Enabled = p[4] != "0";
                    if (pkg.Dir.Length > 0 && pkg.Infs.Count > 0 && pkg.Ids.Count > 0) pkgs.Add(pkg);
                }
                lock (_pkgLock)
                {
                    _pkgs.Clear();
                    _pkgs.AddRange(pkgs);
                }
                RefreshIndexUi();
                if (pkgs.Count > 0)
                {
                    SetSrcStatus("已加载上次生成的索引表：" + pkgs.Count + " 个驱动包。", Wui.KGreen);
                    LogLine("已加载驱动索引表：" + pkgs.Count + " 个驱动包（" + root + "）。");
                }
            }
            catch (Exception ex) { Log.Warn("驱动索引表加载失败：" + ex.Message); }
        }

        private void RefreshIndexUi()
        {
            List<DriverPkg> pkgs;
            lock (_pkgLock) pkgs = new List<DriverPkg>(_pkgs);
            if (_indexRows == null) return;

            // 保留滚动位置：格子改完整表重建，别让用户看到跳顶
            double off = _indexScroll.VerticalOffset;
            _indexRows.Children.Clear();

            int idCount = 0, offCount = 0;
            foreach (DriverPkg p in pkgs)
            {
                if (p.Enabled) idCount += p.Ids.Count; else offCount++;
                _indexRows.Children.Add(IndexRow(p));
            }
            bool empty = pkgs.Count == 0;
            _indexHead.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            _indexScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (empty)
            {
                _indexSummary.Text = "索引表为空：先收集驱动或选择驱动文件夹。";
            }
            else
            {
                string stat = "共 " + pkgs.Count + " 个驱动包" + (offCount > 0 ? "（停用 " + offCount + " 个）" : "") +
                              "，覆盖 " + idCount + " 个硬件 ID。执行时按每台机器缺驱动的设备自动匹配；点格子的下拉可直接改，改动自动保存。";
                _indexSummary.Text = stat;
            }
            Dispatcher.BeginInvoke(new Action(delegate { _indexScroll.ScrollToVerticalOffset(off); }));
        }

        // ---------------------------------------------------------------- 索引表真表格

        /// <summary>表头与数据行共用的 5 列宽度：启用 | 包名 | Provider | inf | 硬件 ID。</summary>
        private static void AddIndexCols(Grid g)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        }

        private Border IndexHeader()
        {
            Border h = new Border();
            h.SetResourceReference(Border.BackgroundProperty, Wui.KCardSub);
            h.Padding = new Thickness(Wui.Space.Md, 5, Wui.Space.Md, 5);
            Grid g = new Grid();
            AddIndexCols(g);
            string[] titles = new string[] { "启用", "驱动包名", "Provider", "inf", "硬件 ID" };
            for (int i = 0; i < titles.Length; i++)
            {
                TextBlock t = Wui.Text(titles[i], Wui.SizeCap, true, Wui.KTextMut);
                t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(t, i);
                g.Children.Add(t);
            }
            h.Child = g;
            return h;
        }

        /// <summary>一行 = 一个驱动包。可编辑格（启用/包名/Provider/主硬件 ID）点击弹下拉，改动即时写回索引文件。</summary>
        private FrameworkElement IndexRow(DriverPkg p)
        {
            Border row = new Border();
            row.BorderThickness = new Thickness(0, 0, 0, 1);
            row.SetResourceReference(Border.BorderBrushProperty, Wui.KDivider);
            row.Padding = new Thickness(Wui.Space.Md, 2, Wui.Space.Md, 2);
            if (!p.Enabled) row.Opacity = 0.55;
            Grid g = new Grid();
            AddIndexCols(g);

            // 启用
            g.Children.Add(IndexCell(p.Enabled ? "启用" : "停用", p.Enabled ? Wui.KGreen : Wui.KRed, delegate(Border anchor)
            {
                ShowCellPopup(anchor, new string[] { "启用", "停用" }, p.Enabled ? 0 : 1, delegate(int i)
                {
                    bool on = i == 0;
                    if (p.Enabled == on) return;
                    p.Enabled = on;
                    PersistIndex();
                    RefreshIndexUi();
                });
            }));

            // 包名：纯展示（整表都能看到全部名字，不需要下拉）
            Border nameCell = new Border();
            nameCell.Padding = new Thickness(6, 2, 4, 2);
            nameCell.ToolTip = p.Name;
            TextBlock nameT = Wui.Text(p.Name, Wui.SizeCap, true, Wui.KText);
            nameT.TextTrimming = TextTrimming.CharacterEllipsis;
            nameT.VerticalAlignment = VerticalAlignment.Center;
            nameCell.Child = nameT;
            Grid.SetColumn(nameCell, 1);
            g.Children.Add(nameCell);

            // Provider：下拉选全表出现过的 Provider；「未知提供商」代表空
            string prov = p.Provider.Length > 0 ? p.Provider : "未知提供商";
            Border provCell = IndexCell(prov, p.Provider.Length > 0 ? Wui.KTextMut : Wui.KTextMut2, delegate(Border anchor)
            {
                List<string> provs = DistinctValues(delegate(DriverPkg q) { return q.Provider.Length > 0 ? q.Provider : "未知提供商"; });
                ShowCellPopup(anchor, provs.ToArray(), provs.IndexOf(prov), delegate(int i)
                {
                    string v = provs[i] == "未知提供商" ? "" : provs[i];
                    if (v == p.Provider) return;
                    p.Provider = v;
                    PersistIndex();
                    RefreshIndexUi();
                });
            });
            Grid.SetColumn(provCell, 2);
            g.Children.Add(provCell);

            // inf 数：解析出的固定事实，只读
            TextBlock infT = Wui.Text(p.Infs.Count.ToString(), Wui.SizeCap, false, Wui.KTextMut2);
            infT.VerticalAlignment = VerticalAlignment.Center;
            infT.Margin = new Thickness(6, 0, 4, 0);
            Grid.SetColumn(infT, 3);
            g.Children.Add(infT);

            // 硬件 ID：纯展示（无箭头），点整行弹详情窗看全部 ID
            string ids = p.Ids.Count > 0 ? p.Ids[0] + (p.Ids.Count > 1 ? " 等 " + p.Ids.Count + " 个" : "") : "—";
            Border idsCell = new Border();
            idsCell.Padding = new Thickness(6, 2, 4, 2);
            idsCell.ToolTip = "点击查看全部硬件 ID";
            TextBlock idsT = Wui.Text(ids, Wui.SizeCap, false, Wui.KTextMut);
            idsT.TextTrimming = TextTrimming.CharacterEllipsis;
            idsT.VerticalAlignment = VerticalAlignment.Center;
            idsCell.Child = idsT;
            Grid.SetColumn(idsCell, 4);
            g.Children.Add(idsCell);

            // 点整行 → 硬件 ID 详情弹窗（启用/Provider 格子自己吃掉点击，不会误触）
            // 下拉开着时点行：只关下拉，不开详情
            if (p.Ids.Count > 0)
            {
                row.Cursor = System.Windows.Input.Cursors.Hand;
                row.PreviewMouseLeftButtonDown += delegate
                {
                    if (_openPop != null && _openPop.IsOpen) _swallowNextClick = true;
                };
                row.MouseLeftButtonUp += delegate
                {
                    if (_swallowNextClick) { _swallowNextClick = false; return; }
                    ShowIdsDialog(p);
                };
            }

            row.Child = g;
            return row;
        }

        /// <summary>索引单元格：文字 + 小箭头，点击弹下拉。</summary>
        private Border IndexCell(string text, string colorKey, Action<Border> open)
        {
            Border cell = new Border();
            cell.Padding = new Thickness(6, 2, 4, 2);
            cell.Background = Brushes.Transparent;
            cell.Cursor = System.Windows.Input.Cursors.Hand;
            cell.ToolTip = text;
            StackPanel sp = Wui.HStack();
            TextBlock t = Wui.Text(text, Wui.SizeCap, false, colorKey);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
            System.Windows.Shapes.Path ch = Wui.Icon("chevron", Wui.KTextMut, 12);
            ch.Margin = new Thickness(6, 0, 0, 0);
            ch.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(ch);
            cell.Child = sp;
            cell.MouseLeftButtonUp += delegate(object sender, System.Windows.Input.MouseButtonEventArgs me)
            {
                if (_swallowNextClick) { _swallowNextClick = false; me.Handled = true; return; }   // 这次点击只负责关下拉
                me.Handled = true;   // 吃掉事件：只有点「启用/Provider」这两列才弹下拉，不触发行点击的详情
                open(cell);
            };
            cell.PreviewMouseLeftButtonDown += delegate
            {
                if (_openPop != null && _openPop.IsOpen) _swallowNextClick = true;
            };
            return cell;
        }

        /// <summary>硬件 ID 明细弹窗：居中模态窗口，展示这个驱动包适配的全部硬件 ID（不做点空白关闭——
        /// 独立弹层点到窗体外会带回激活副作用，模态最稳）。</summary>
        private void ShowIdsDialog(DriverPkg p)
        {
            Window w = new Window();
            w.Title = "硬件 ID 明细";
            w.ShowInTaskbar = false;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            w.Owner = _owner;
            w.SizeToContent = SizeToContent.Height;
            w.Width = 620;
            w.ResizeMode = ResizeMode.NoResize;
            Grid body;
            Wui.Frame(w, "硬件 ID 明细", out body, 620, 0, false, true, true);
            body.Margin = new Thickness(Wui.Space.Lg);
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock nameT = Wui.Wrap(Wui.Text("驱动包：" + p.Name, Wui.SizeBody, true, Wui.KText));
            nameT.TextWrapping = TextWrapping.Wrap;   // 包名长了换行
            body.Children.Add(nameT);
            TextBlock tip = Wui.Wrap(Wui.Text("适配以下 " + p.Ids.Count + " 个硬件 ID，执行时按学生机缺驱动设备的 ID 自动匹配：", Wui.SizeCap, false, Wui.KTextMut));
            tip.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            Grid.SetRow(tip, 1);
            body.Children.Add(tip);
            TextBox list = Wui.MonoInput(true);
            list.Text = string.Join("\r\n", p.Ids.ToArray());
            list.IsReadOnly = true;
            list.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            list.MaxHeight = 280;
            list.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;   // ID 行在框内滚动
            list.SetResourceReference(TextBox.BackgroundProperty, Wui.KCardSub);
            list.SetResourceReference(TextBox.BorderBrushProperty, Wui.KDivider);
            Grid.SetRow(list, 2);
            body.Children.Add(list);
            WinButton ok = Wui.PrimaryButton("知道了");
            ok.Padding = new Thickness(18, 7, 18, 8);
            ok.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            ok.HorizontalAlignment = HorizontalAlignment.Right;   // 按钮独占底行，不和 ID 并排
            ok.Click += delegate { w.Close(); };
            Grid.SetRow(ok, 3);
            body.Children.Add(ok);
            w.ShowDialog();
        }

        /// <summary>按取值去重（保持首次出现顺序），供包名 / Provider 下拉选项用。</summary>
        private List<string> DistinctValues(Func<DriverPkg, string> get)
        {
            List<DriverPkg> pkgs;
            lock (_pkgLock) pkgs = new List<DriverPkg>(_pkgs);
            List<string> vals = new List<string>();
            foreach (DriverPkg p in pkgs)
            {
                string v = get(p);
                if (v.Length > 0 && !vals.Contains(v)) vals.Add(v);
            }
            return vals;
        }

        /// <summary>格子下拉弹层：样式与 Wui.Dropdown 弹层一致；ListBox 自带虚拟化，上千个 ID 也不卡。</summary>
        private void ShowCellPopup(FrameworkElement anchor, string[] items, int current, Action<int> pick)
        {
            if (items == null || items.Length == 0) return;
            if (_busySrc) return;   // 收集/建索引进行中不弹：文件正在写
            ListBox list = new ListBox();
            list.Style = null;
            list.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
            list.SetResourceReference(ListBox.BackgroundProperty, Wui.KCard);
            list.SetResourceReference(ListBox.ForegroundProperty, Wui.KText);
            list.BorderThickness = new Thickness(0);
            list.MaxHeight = 280;
            foreach (string it in items) list.Items.Add(Wui.Wrap(Wui.Text(it, Wui.SizeCap, false, Wui.KText)));
            Border card = new Border();
            card.Margin = new Thickness(0, 3, 0, 0);
            card.CornerRadius = new CornerRadius(Wui.Radius.Control + 2);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            card.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            card.Padding = new Thickness(4);
            card.Child = list;
            Popup pop = new Popup();
            pop.Placement = PlacementMode.Bottom;
            pop.PlacementTarget = anchor;
            pop.StaysOpen = false;   // 点弹层外面自动关
            pop.AllowsTransparency = true;
            pop.Child = card;
            card.MinWidth = Math.Max(120, anchor.ActualWidth);
            _openPop = pop;
            pop.Closed += delegate { _openPop = null; };
            list.PreviewMouseLeftButtonUp += delegate
            {
                if (list.SelectedIndex >= 0)
                {
                    pop.IsOpen = false;
                    pick(list.SelectedIndex);
                }
            };
            pop.IsOpen = true;
            if (current >= 0 && current < items.Length)
            {
                list.SelectedIndex = current;
                list.ScrollIntoView(list.SelectedItem);
            }
        }

        /// <summary>把当前索引表写回磁盘（格子改动、启停用都会调用）。</summary>
        private void PersistIndex()
        {
            if (_indexRoot.Length == 0) return;
            List<DriverPkg> pkgs;
            lock (_pkgLock) pkgs = new List<DriverPkg>(_pkgs);
            SaveIndexFile(_indexRoot, pkgs);
        }

        /// <summary>索引文件格式：名称|Provider|inf文件|硬件ID分号串|启用1或0|目录名（后两段旧文件可缺省）。</summary>
        private void SaveIndexFile(string root, List<DriverPkg> pkgs)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (DriverPkg p in pkgs)
                {
                    sb.Append(p.Name.Replace('|', '_')).Append('|').Append((p.Provider ?? "").Replace('|', '_')).Append('|')
                      .Append(string.Join(",", p.Infs.ToArray())).Append('|')
                      .Append(string.Join(";", p.Ids.ToArray())).Append('|')
                      .Append(p.Enabled ? "1" : "0").Append('|')
                      .Append(p.Dir.Length > 0 ? new DirectoryInfo(p.Dir).Name.Replace('|', '_') : p.Name.Replace('|', '_'))
                      .AppendLine();
                }
                File.WriteAllText(Path.Combine(root, "uwf_index.db"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.Warn("驱动索引表没能写入磁盘：" + ex.Message); }
        }

        private void SetSrcStatus(string text, string colorKey)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _srcStatus.Text = text;
                if (colorKey == Wui.KGreen) _srcStatus.SetResourceReference(TextBlock.ForegroundProperty, Wui.KGreen);
                else if (colorKey == Wui.KAmber) _srcStatus.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAmber);
                else if (colorKey == Wui.KRed) _srcStatus.SetResourceReference(TextBlock.ForegroundProperty, Wui.KRed);
                else _srcStatus.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
            }));
        }

        // ------------------------------------------------------------ 选择 / 开始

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

        private void OnStartClick()
        {
            if (_runner != null && _runner.Running) return;
            if (_busySrc) { Wui.Message(_owner, "提示", "正在收集驱动 / 生成索引表，等它完成再开始。"); return; }
            int pkgTotal, pkgOn;
            lock (_pkgLock)
            {
                pkgTotal = _pkgs.Count;
                pkgOn = 0;
                foreach (DriverPkg p in _pkgs) if (p.Enabled) pkgOn++;
                if (pkgTotal == 0) { Wui.Message(_owner, "提示", "索引表是空的：请先「收集驱动并建索引」。"); return; }
                if (pkgOn == 0) { Wui.Message(_owner, "提示", "索引表里没有启用的驱动包：在表格里把要装的包改回「启用」。"); return; }
            }
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            string text =
                "将自动连续执行 6 个阶段（中途不再逐步确认）：关保护 → 重启 → 等在线 → 分发并安装驱动 → 恢复还原 → 重启生效，目标 " + t.Count + " 台。\r\n" +
                "驱动索引表：启用 " + pkgOn + " / 共 " + pkgTotal + " 个驱动包（停用的不参与，执行时每台机器按缺驱动设备自动匹配）。\r\n" +
                "重启期间机器离线 1–2 分钟，请确认没有学生正在使用。\r\n\r\n" +
                "确认开始？";
            if (!Wui.Confirm(_owner, "开始打驱动", text)) return;

            _stopAuto = false;
            lock (_alreadyOffLock) _alreadyOff.Clear();
            LogLine("自动流程开始：目标 " + t.Count + " 台，依次执行 6 个阶段。");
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
                DoDrivers(delegate { AfterPhase(3); });
            else if (idx == 4)
                RunStep("恢复还原", delegate(Machine m) { return Remote.Action(TargetFor(m), "enable", m.State); }, _s5, delegate { AfterPhase(4); });
            else if (idx == 5)
                RunStep("重启生效", delegate(Machine m) { return Remote.Action(TargetFor(m), "restart", m.State); }, _s6, delegate { AfterPhase(5); });
        }

        private void AfterPhase(int idx)
        {
            if (_stopAuto) { StopAuto("已取消"); return; }
            if (_lastBad > 0) { StopAuto("阶段失败"); return; }
            if (idx >= 5) { FinishAuto(); return; }
            RunPhase(idx + 1);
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
            ShowBusy("正在" + title + "：" + targets.Count + " 台");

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
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：" + title + " 完成"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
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

        /// <summary>阶段 3：等机器重启回来并确认保护已关。</summary>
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

        // ------------------------------------------------------------ 阶段 4：分发并安装驱动

        /// <summary>学生机上缺驱动的设备（WMI 查询结果）。</summary>
        private class ProbDev
        {
            public int Code;
            public string DeviceId = "";
            public string Name = "";
        }

        private void DoDrivers(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = Checked();
            if (targets.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); if (done != null) done(); return; }

            List<DriverPkg> pkgs;
            lock (_pkgLock) pkgs = new List<DriverPkg>(_pkgs);
            List<DriverPkg> on = new List<DriverPkg>();
            foreach (DriverPkg p in pkgs) if (p.Enabled) on.Add(p);
            if (on.Count == 0) { Wui.Message(_owner, "提示", "启用的驱动包为 0 个：索引表里把要装的包设回「启用」。"); if (done != null) done(); return; }
            pkgs = on;

            SetStatusRunning(_s4);
            SetButtons(false);
            LogLine("开始分发并安装驱动：" + targets.Count + " 台，索引表 " + pkgs.Count + " 个驱动包。");
            ShowBusy("正在分发并安装驱动：" + targets.Count + " 台");

            int ok = 0, bad = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在安装驱动：" + m.Name + "…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                string err = InstallDriversOn(m, pkgs);
                m.LastError = err;
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：驱动安装完成"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                _runningStep = null;
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("驱动安装结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                _lastOk = ok;
                _lastBad = bad;
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
        }

        /// <summary>单台机器的驱动安装：查缺驱动设备 → 匹配索引 → 分发驱动包 → pnputil 安装 → 复查。</summary>
        private string InstallDriversOn(Machine m, List<DriverPkg> pkgs)
        {
            RemoteTarget t = TargetFor(m);

            // 1. 查缺驱动的设备
            List<ProbDev> devs = ProbeDevices(t);
            if (devs == null) return "查缺驱动设备失败（WMI 查询没返回结果）";
            if (devs.Count == 0)
            {
                PostLog("  · " + m.Name + "：没有发现缺驱动的设备，跳过。");
                return "";
            }
            PostLog("  · " + m.Name + "：发现 " + devs.Count + " 台缺驱动的设备，开始匹配驱动…");

            // 2. 按硬件 ID 匹配驱动包
            List<DriverPkg> matched = new List<DriverPkg>();
            List<ProbDev> unmatched = new List<ProbDev>();
            foreach (ProbDev d in devs)
            {
                // 兼容 ID 匹配：驱动 INF 里常见 *PNP0303 这种带星号的兼容 ID，
                // 对应设备 ACPI\PNP0303\…（去掉总线前缀和实例号后的中间段），
                // 标准键盘 / 鼠标 / 电池这类设备就靠它匹配上
                string devMid = d.DeviceId;
                int c1 = devMid.IndexOf('\\');
                if (c1 >= 0)
                {
                    int c2 = devMid.IndexOf('\\', c1 + 1);
                    devMid = c2 > c1 ? devMid.Substring(c1 + 1, c2 - c1 - 1) : devMid.Substring(c1 + 1);
                }
                bool hit = false;
                foreach (DriverPkg p in pkgs)
                {
                    foreach (string id in p.Ids)
                    {
                        if (d.DeviceId.StartsWith(id, StringComparison.OrdinalIgnoreCase) ||
                            (id.Length > 1 && id[0] == '*' && devMid.Equals(id.Substring(1), StringComparison.OrdinalIgnoreCase)))
                        {
                            if (!matched.Contains(p)) matched.Add(p);
                            hit = true;
                            break;
                        }
                    }
                    if (hit) break;
                }
                if (!hit) unmatched.Add(d);
            }
            if (matched.Count == 0)
            {
                return "有 " + devs.Count + " 台设备缺驱动，但索引表里没有匹配的驱动包（如 " +
                       Wui.Short(unmatched[0].Name.Length > 0 ? unmatched[0].Name : unmatched[0].DeviceId, 60) + "）";
            }
            PostLog("  · " + m.Name + "：匹配到 " + matched.Count + " 个驱动包，开始分发安装…" +
                    (unmatched.Count > 0 ? "（另有 " + unmatched.Count + " 台设备没匹配到驱动包：" +
                     Wui.Short(DevNames(unmatched, 3), 80) + "）" : ""));

            // 3. 分发驱动包并逐个 inf 安装：单个失败先重试（目标机刚重启时 RPC/WMI 可能还没就绪），
            //    仍失败就记下来继续装剩下的，不中断整台
            StringBuilder fails = new StringBuilder();
            foreach (DriverPkg p in matched)
            {
                string err;
                string remoteDir = PushWithRetry(t, p.Dir, out err);
                if (remoteDir == null) { fails.AppendLine("分发 " + p.Name + " 失败：" + err); continue; }
                foreach (string inf in p.Infs)
                {
                    UwfResult r = ExecWithRetry(t, "pnputil.exe /add-driver \"" + remoteDir + "\\" + inf + "\" /install", 300000);
                    if (!r.Ok)
                    {
                        fails.AppendLine(p.Name + "\\" + inf + "：" + Wui.Short(r.All, 100));
                        PostLog("    × 安装 " + p.Name + "\\" + inf + " 失败：" + Wui.Short(r.All, 120));
                    }
                }
            }
            bool installFailed = fails.Length > 0;

            // 4. 复查：还缺驱动的设备如实列出。没有安装失败时不判失败——
            //    常见残留（如标准 PS/2 键盘）用的是系统内置驱动，pnputil 收集时根本不会导出，
            //    靠索引表装不上；这种残留不该中断自动流程，重启后系统自己认。
            List<ProbDev> rest = ProbeDevices(t);
            if (rest != null && rest.Count > 0)
            {
                string note = "仍有 " + rest.Count + " 台设备缺驱动：" + DevNames(rest, 3) +
                              "。系统内置驱动的设备收集不到（pnputil 不导出内置驱动，如标准 PS/2 键盘），" +
                              "部分设备要重启后才认到。";
                if (installFailed)
                    return "安装失败：" + Wui.Short(fails.ToString(), 160) + "；另外" + note;
                m.LastAction = "驱动已安装（" + note + "）";
                PostLog("  · " + m.Name + "：" + note);
                return "";
            }
            if (installFailed) return "安装失败：" + Wui.Short(fails.ToString(), 200);
            return "";
        }

        /// <summary>列出缺驱动设备的名字（最多 n 个，没有名字退回硬件 ID）。</summary>
        private static string DevNames(List<ProbDev> list, int n)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < n; i++)
            {
                if (i > 0) sb.Append("、");
                string nm = list[i].Name.Length > 0 ? list[i].Name : list[i].DeviceId;
                sb.Append(Wui.Short(nm, 30));
            }
            if (list.Count > n) sb.Append(" 等 " + list.Count + " 台");
            return sb.ToString();
        }

        /// <summary>远程执行：RPC 未就绪类错误（目标机刚重启 WMI 还没起来）自动重试，最多 3 次。</summary>
        private UwfResult ExecWithRetry(RemoteTarget t, string cmd, int timeoutMs)
        {
            UwfResult r = null;
            for (int i = 0; i < 3; i++)
            {
                r = Remote.Exec(t, cmd, timeoutMs);
                if (r.Ok) return r;
                string all = r.All ?? "";
                bool transient = all.IndexOf("RPC 服务器不可用", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 all.IndexOf("RPC 服务器已停止", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 all.IndexOf("RPC server is unavailable", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 all.IndexOf("无法连接目标机的 WMI", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!transient || i == 2) return r;
                PostLog("    · 连接目标机失败（第 " + (i + 1) + " 次），等 " + (i == 0 ? 6 : 12) + " 秒重试…");
                Thread.Sleep(i == 0 ? 6000 : 12000);
            }
            return r;
        }

        /// <summary>分发驱动包：失败自动重试一次（目标机刚重启共享服务可能还没就绪）。</summary>
        private string PushWithRetry(RemoteTarget t, string srcDir, out string err)
        {
            string dir = Remote.PushDirectory(t, srcDir, @"C:\Windows\Temp\UWFTeacher\drv", out err);
            if (dir == null)
            {
                Thread.Sleep(6000);
                dir = Remote.PushDirectory(t, srcDir, @"C:\Windows\Temp\UWFTeacher\drv", out err);
            }
            return dir;
        }

        /// <summary>查询学生机上状态异常（缺驱动/启动失败）的设备；查不到返回 null。</summary>
        private static List<ProbDev> ProbeDevices(RemoteTarget t)
        {
            string ps =
                "Get-WmiObject Win32_PnPEntity -Filter 'ConfigManagerErrorCode <> 0' | ForEach-Object { " +
                "Write-Output ($_.ConfigManagerErrorCode.ToString() + '|' + $_.DeviceID + '|' + $_.Name) }";
            UwfResult r = Remote.Exec(t, Remote.EncodedPowerShell(ps), 120000);
            if (!r.Ok) return null;
            List<ProbDev> list = new List<ProbDev>();
            foreach (string raw in (r.StdOut ?? "").Split('\n'))
            {
                string line = raw.Trim('\r');
                if (line.Length == 0) continue;
                string[] p = line.Split(new char[] { '|' }, 3);
                if (p.Length < 2) continue;
                ProbDev d = new ProbDev();
                int.TryParse(p[0], out d.Code);
                d.DeviceId = p[1].Trim();
                d.Name = p.Length > 2 ? p[2].Trim() : "";
                if (d.Code == 22) continue;   // 被人手动停用的设备不是缺驱动，别去装
                list.Add(d);
            }
            return list;
        }

        private static UwfResult SkipResult(string note)
        {
            UwfResult r = new UwfResult();
            r.Command = note;
            r.StdOut = note;
            return r;
        }

        private void FinishAuto()
        {
            _autoPhase = -1;
            SetButtons(true);
            LogLine("打驱动流程全部完成：驱动安装成功 " + _lastOk + " 台，失败 " + _lastBad + " 台。");
            Wui.Message(_owner, "打驱动完成",
                "驱动安装结束：成功 " + _lastOk + " 台，失败 " + _lastBad + " 台。\r\n" +
                "学生机已回到保护状态。安装失败的原因见下方日志。");
        }

        private void StopAuto(string why)
        {
            int stopped = _autoPhase;
            _autoPhase = -1;
            StepUi[] all = { _s1, _s2, _s3, _s4, _s5, _s6 };
            for (int i = stopped + 1; i < all.Length; i++) SetStatus(all[i], "已停止", Wui.KTextMut);
            SetButtons(true);
            LogLine("自动流程停止（" + why + "）：第 " + (stopped + 1) + " 个阶段之后的操作没有执行。");
            if (why == "阶段失败")
            {
                Wui.Message(_owner, "流程已停止",
                    "有 " + _lastBad + " 台失败，自动流程已停止，后续阶段不会执行。\r\n\r\n" +
                    "可在下方日志查看失败原因；处理后再点「开始打驱动」。");
            }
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

        // ------------------------------------------------------------ 日志 / 状态

        private void LogLine(string text)
        {
            if (_log == null) return;
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
            _log.ScrollToEnd();
            Log.Info("[打驱动] " + text);
        }

        private void PostLog(string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate { LogLine(text); }));
        }

        private void ShowBusy(string text)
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

        private void SetStatusRunning(StepUi step)
        {
            if (step == null || step.Pill == null) return;
            TextBlock t = step.Pill.Tag as TextBlock;
            if (t == null) return;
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
            _startButton.IsEnabled = enabled && !_busySrc;
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
            if (_inputCard2 != null) _inputCard2.IsEnabled = enabled;
        }
    }
}
