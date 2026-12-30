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
    // 「更多功能 / 删除文件」：批量清理学生机上的文件。进去默认勾好「学生桌面 + 公共桌面」，
    // 点扫描把各台机器对应路径下的文件 / 文件夹列出来，勾选后走标准 6 阶段流程删除
    // （关保护 → 重启 → 等在线 → 删除所选 → 恢复还原 → 重启生效），删完永久生效。
    public partial class WShell
    {
        private WCleanWizard _cleanFlow;

        private Grid BuildCleanPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _cleanFlow = new WCleanWizard(this, _settings, TargetFor, delegate { return !_closed; });
            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            AddCard(stack, StatusBanner(_cleanFlow.StatusRow));
            stack.Children.Add(_cleanFlow);
            return page;
        }
    }

    /// <summary>删除文件流程面板：选扫描位置 → 勾机器 → 扫描 → 勾文件 → 6 阶段删除。</summary>
    public class WCleanWizard : Grid
    {
        private class StepUi
        {
            public FrameworkElement Row;
            public Border RowCard;      // 整行软底（执行中蓝 / 完成绿），与「安装四步」样式一致
            public Border Pill;
        }

        /// <summary>一台机器扫出来的一个文件 / 文件夹。</summary>
        private class CleanItem
        {
            public Machine M;
            public string Path = "";
            public bool IsDir;
            public long Size;
            public CheckBox Chk;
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

        private CheckBox _chkUserDesktop, _chkPublicDesktop;
        private Wui.Dropdown _commonPick;
        private TextBox _customBox;
        private StackPanel _pathList;               // 已选扫描路径（含预设与自定义）
        private readonly List<string> _paths = new List<string>();
        private WinButton _scanBtn;
        private TextBlock _scanStatus;
        private TextBlock _resultCount;
        private TextBox _search;                    // 扫描结果搜索框：过滤显示，全选/全不选只作用于匹配项
        private StackPanel _resultList;
        private ScrollViewer _resultSv;
        private readonly List<CleanItem> _items = new List<CleanItem>();
        private readonly object _itemLock = new object();
        private Border _inputCard1, _inputCard2, _inputCard3;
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
        private bool _busyScan;

        private readonly HashSet<Machine> _alreadyOff = new HashSet<Machine>();
        private readonly object _alreadyOffLock = new object();

        public bool IsRunning { get { return _autoPhase >= 0 || (_runner != null && _runner.Running); } }

        private static readonly string[] CommonDirs = { @"C:\Users\*\Downloads", @"C:\Users\*\AppData\Local\Temp", @"C:\Windows\Temp" };
        private const string UserDesktop = @"C:\Users\*\Desktop";
        private const string PublicDesktop = @"C:\Users\Public\Desktop";

        public WCleanWizard(Window owner, AppSettings settings, Func<Machine, RemoteTarget> targetFactory, Func<bool> alive)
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
            // ---------------- 扫描位置卡
            StackPanel sBody;
            Border sCard = Wui.Card("扫描位置（默认扫桌面，可加其他路径）", out sBody, null);
            Grid presetRow = new Grid();
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _chkUserDesktop = Wui.Check("学生桌面");
            _chkUserDesktop.IsChecked = true;
            _chkUserDesktop.Checked += delegate { SyncPresets(); };
            _chkUserDesktop.Unchecked += delegate { SyncPresets(); };
            presetRow.Children.Add(_chkUserDesktop);
            _chkPublicDesktop = Wui.Check("公共桌面");
            _chkPublicDesktop.IsChecked = true;
            _chkPublicDesktop.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _chkPublicDesktop.Checked += delegate { SyncPresets(); };
            _chkPublicDesktop.Unchecked += delegate { SyncPresets(); };
            Grid.SetColumn(_chkPublicDesktop, 1);
            presetRow.Children.Add(_chkPublicDesktop);
            TextBlock cl = Wui.Text("常见目录", Wui.SizeBody, false, Wui.KText);
            cl.VerticalAlignment = VerticalAlignment.Center;
            cl.Margin = new Thickness(Wui.Space.Xl, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(cl, 2);
            presetRow.Children.Add(cl);
            _commonPick = new Wui.Dropdown();
            _commonPick.Items = new string[] { "下载", "临时文件夹", "Windows 临时目录" };
            _commonPick.SetIndex(0);
            _commonPick.Width = 150;
            _commonPick.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            Grid.SetColumn(_commonPick, 3);
            presetRow.Children.Add(_commonPick);
            WinButton addCommon = Wui.Button("添加");
            addCommon.Padding = new Thickness(12, 5, 12, 6);
            addCommon.Click += delegate { AddPath(CommonDirs[Math.Max(0, Math.Min(CommonDirs.Length - 1, _commonPick.SelectedIndex))]); };
            Grid.SetColumn(addCommon, 4);
            addCommon.HorizontalAlignment = HorizontalAlignment.Left;
            presetRow.Children.Add(addCommon);
            sBody.Children.Add(presetRow);

            Grid customRow = new Grid();
            customRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock ul = Wui.Text("自定义路径", Wui.SizeBody, false, Wui.KText);
            ul.VerticalAlignment = VerticalAlignment.Center;
            ul.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            customRow.Children.Add(ul);
            _customBox = Wui.Input();
            Grid.SetColumn(_customBox, 1);
            customRow.Children.Add(_customBox);
            WinButton addCustom = Wui.Button("添加");
            addCustom.Padding = new Thickness(12, 5, 12, 6);
            addCustom.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            addCustom.Click += delegate { AddPath(_customBox.Text.Trim()); };
            Grid.SetColumn(addCustom, 2);
            customRow.Children.Add(addCustom);
            sBody.Children.Add(customRow);
            ToolTipService.SetToolTip(_customBox, "支持 * 通配，如 C:\\Users\\*\\Desktop\\广告*；添加后出现在下方路径列表");

            TextBlock pl = Wui.Text("已选扫描路径", Wui.SizeCap, false, Wui.KTextMut);
            pl.Margin = new Thickness(0, Wui.Space.Md, 0, 4);
            sBody.Children.Add(pl);
            _pathList = new StackPanel();
            Border pathCard = Wui.PanelCard(_pathList);
            pathCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            sBody.Children.Add(pathCard);

            Grid scanRow = new Grid();
            scanRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            scanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _scanBtn = Wui.PrimaryButton("扫描文件");
            _scanBtn.Padding = new Thickness(16, 7, 16, 8);
            scanRow.Children.Add(_scanBtn);
            _scanBtn.Click += delegate { OnScanClick(); };
            _scanStatus = Wui.Text("", Wui.SizeCap, false, Wui.KTextMut);
            _scanStatus.VerticalAlignment = VerticalAlignment.Center;
            _scanStatus.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(_scanStatus, 1);
            scanRow.Children.Add(_scanStatus);
            sBody.Children.Add(scanRow);
            body.Children.Add(sCard);
            _inputCard1 = sCard;

            SyncPresets();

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
            BubbleWheel(mSv);
            _machineList = new UniformGrid { Columns = 4 };   // 机器多时四列铺开，列表可滚动；内容由 SetCandidates 填充
            Border mListCard = Wui.PanelCard(_machineList);
            mListCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            mSv.Content = mListCard;
            mcBody.Children.Add(mSv);
            body.Children.Add(mcCard);
            _inputCard2 = mcCard;

            // ---------------- 扫描结果卡
            StackPanel rBody;
            Border rCard = Wui.Card("扫描结果（勾选要删除的文件 / 文件夹）", out rBody, null);
            Grid rHead = new Grid();
            rHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _resultCount = Wui.Text("还没扫描。选好扫描位置和目标机器后点「扫描文件」。", Wui.SizeCap, false, Wui.KTextMut);
            _resultCount.VerticalAlignment = VerticalAlignment.Center;
            rHead.Children.Add(_resultCount);
            StackPanel rBtns = Wui.HStack();
            WinButton rAll = Wui.Button("全选");
            rAll.Padding = new Thickness(10, 4, 10, 5);
            rAll.Click += delegate { SetAllItems(true); };
            rBtns.Children.Add(rAll);
            WinButton rNone = Wui.Button("全不选");
            rNone.Padding = new Thickness(10, 4, 10, 5);
            rNone.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            rNone.Click += delegate { SetAllItems(false); };
            rBtns.Children.Add(rNone);
            WinButton rClear = Wui.Button("清空结果");
            rClear.Padding = new Thickness(10, 4, 10, 5);
            rClear.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            rClear.Click += delegate { ClearItems(); };
            rBtns.Children.Add(rClear);
            Grid.SetColumn(rBtns, 1);
            rHead.Children.Add(rBtns);
            rBody.Children.Add(rHead);

            // ---------------- 搜索框：过滤扫描结果，全选 / 全不选只作用于匹配出来的项
            Grid sRow = new Grid();
            sRow.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock sLab = Wui.Text("搜索", Wui.SizeBody, false, Wui.KText);
            sLab.VerticalAlignment = VerticalAlignment.Center;
            sLab.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            sRow.Children.Add(sLab);
            _search = Wui.Input();
            _search.ToolTip = "按路径或机器名过滤扫描结果；「全选 / 全不选」只作用于搜索出来的项，清空搜索恢复全部。";
            _search.TextChanged += delegate { RefreshResults(); };
            Grid.SetColumn(_search, 1);
            sRow.Children.Add(_search);
            rBody.Children.Add(sRow);

            _resultList = new StackPanel();
            _resultSv = new ScrollViewer();
            _resultSv.MaxHeight = 240;
            _resultSv.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            _resultSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _resultSv.Visibility = Visibility.Collapsed;
            BubbleWheel(_resultSv);
            Border rListCard = Wui.PanelCard(_resultList);
            rListCard.Padding = new Thickness(Wui.Space.Md, Wui.Space.Xs, Wui.Space.Md, Wui.Space.Xs);
            _resultSv.Content = rListCard;
            rBody.Children.Add(_resultSv);
            body.Children.Add(rCard);
            _inputCard3 = rCard;

            // ---------------- 执行阶段卡
            StackPanel phBody;
            Border phCard = Wui.Card("执行阶段", out phBody, null);
            _s1 = MakePhase(1, "关闭保护（暂停还原）");
            _s2 = MakePhase(2, "重启机器");
            _s3 = MakePhase(3, "等待在线，确认保护已关");
            _s4 = MakePhase(4, "删除所选文件");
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
            TextBlock tip = Wui.Wrap(Wui.Text("删除走完整流程：关还原 → 重启 → 删除 → 恢复还原 → 重启，删完重启也不会回来。", Wui.SizeTiny, false, Wui.KTextMut2));
            tip.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(tip);
            _cancelButton = Wui.Button("取消");
            _cancelButton.Padding = new Thickness(16, 7, 16, 8);
            _cancelButton.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _cancelButton.VerticalAlignment = VerticalAlignment.Center;
            _cancelButton.Click += delegate { OnCancelClick(); };
            Grid.SetColumn(_cancelButton, 1);
            foot.Children.Add(_cancelButton);
            _startButton = Wui.PrimaryButton("开始删除");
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

        // ------------------------------------------------------------ 扫描位置

        /// <summary>预设勾选框和路径列表联动：勾上就加入，取消就移除。</summary>
        private void SyncPresets()
        {
            TogglePath(UserDesktop, _chkUserDesktop.IsChecked == true);
            TogglePath(PublicDesktop, _chkPublicDesktop.IsChecked == true);
            RefreshPathList();
        }

        private void TogglePath(string path, bool on)
        {
            _paths.Remove(path);
            if (on) _paths.Add(path);
        }

        private void AddPath(string path)
        {
            path = (path ?? "").Trim();
            if (path.Length == 0) { Wui.Message(_owner, "提示", "请先填写要添加的路径。"); return; }
            if (_paths.Contains(path)) { Wui.Message(_owner, "提示", "这个路径已经在列表里了。"); return; }
            _paths.Add(path);
            RefreshPathList();
        }

        private void RefreshPathList()
        {
            _pathList.Children.Clear();
            foreach (string p in _paths)
            {
                Grid row = new Grid();
                row.Margin = new Thickness(0, 1, 0, 1);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock t = Wui.Text(p, Wui.SizeBody, false, Wui.KText);
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(t);
                WinButton x = Wui.Button("移除");
                x.Padding = new Thickness(8, 2, 8, 3);
                x.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                string captured = p;
                x.Click += delegate
                {
                    _paths.Remove(captured);
                    if (captured == UserDesktop) _chkUserDesktop.IsChecked = false;
                    if (captured == PublicDesktop) _chkPublicDesktop.IsChecked = false;
                    RefreshPathList();
                };
                Grid.SetColumn(x, 1);
                row.Children.Add(x);
                _pathList.Children.Add(row);
            }
            if (_paths.Count == 0)
            {
                TextBlock empty = Wui.Text("（空）", Wui.SizeCap, false, Wui.KTextMut2);
                _pathList.Children.Add(empty);
            }
        }

        // ------------------------------------------------------------ 扫描

        private void OnScanClick()
        {
            if (_runner != null && _runner.Running) return;
            if (_busyScan) return;
            if (_paths.Count == 0) { Wui.Message(_owner, "提示", "请先在「扫描位置」勾选或添加至少一个路径。"); return; }
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            string[] paths = _paths.ToArray();
            _busyScan = true;
            _scanBtn.IsEnabled = false;
            ClearItems();
            SetButtons(false);
            Wui.PillSet(_busyPill, "扫描中…", Wui.KAmber, Wui.KAmberSoft);
            SetProgressActivity("正在扫描文件：" + t.Count + " 台");
            LogLine("开始扫描 " + t.Count + " 台机器，路径：" + string.Join("  ", paths));
            _scanStatus.Text = "正在扫描…";

            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在扫描：" + m.Name + "…（共 " + t.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                ScanMachine(m, paths);
            };
            _runner.Completed = delegate(Machine m)
            {
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                _busyScan = false;
                _scanBtn.IsEnabled = true;
                SetButtons(true);
                Wui.PillSet(_busyPill, "空闲", Wui.KTextMut, Wui.KCardSub);
                RefreshResults();
                int n;
                lock (_itemLock) n = _items.Count;
                SetProgressActivity("扫描完成：共扫出 " + n + " 项，勾选后点「开始删除」");
                LogLine("扫描结束：共扫出 " + n + " 项。勾选要删除的文件 / 文件夹后点「开始删除」。");
                _scanStatus.Text = "共扫出 " + n + " 项";
            };
            _runner.Start(t);
        }

        /// <summary>扫一台机器：对每个路径模板列第一层文件 / 文件夹（结果进 _items，UI 由 Completed 后统一刷新）。</summary>
        private void ScanMachine(Machine m, string[] paths)
        {
            StringBuilder ps = new StringBuilder();
            ps.Append("$paths=@(");
            for (int i = 0; i < paths.Length; i++)
                ps.Append(i > 0 ? "," : "").Append('\'').Append(paths[i].Replace("'", "''")).Append('\'');
            ps.Append(");");
            ps.Append("foreach($p in $paths){ ");
            ps.Append("Get-ChildItem -Path $p -Force -ErrorAction SilentlyContinue | ForEach-Object { ");
            ps.Append("if($_.PSIsContainer){ Write-Output ($_.FullName+'|D|0') } else { Write-Output ($_.FullName+'|F|'+$_.Length) } } }");

            UwfResult r = Remote.Exec(TargetFor(m), Remote.EncodedPowerShell(ps.ToString()), 120000);
            List<CleanItem> found = new List<CleanItem>();
            if (r.Ok)
            {
                foreach (string raw in (r.StdOut ?? "").Split('\n'))
                {
                    string line = raw.Trim('\r');
                    if (line.Length == 0) continue;
                    string[] p = line.Split('|');
                    if (p.Length < 3) continue;
                    CleanItem it = new CleanItem();
                    it.M = m;
                    it.Path = p[0];
                    it.IsDir = p[1] == "D";
                    long.TryParse(p[2], out it.Size);
                    found.Add(it);
                    if (found.Count >= 500) break;   // 单机最多列 500 项，防止 Temp 目录刷爆列表
                }
            }
            lock (_itemLock)
            {
                _items.AddRange(found);
            }
            m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
        }

        /// <summary>某项是否命中搜索关键字（空关键字 = 全部命中）。</summary>
        private static bool MatchItem(CleanItem it, string kw)
        {
            if (kw.Length == 0) return true;
            return (it.Path + " " + it.M.DisplayName + " " + it.M.Name)
                .IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string SearchKeyword()
        {
            return _search == null ? "" : (_search.Text ?? "").Trim();
        }

        /// <summary>把当前扫描结果整块刷进结果列表（UI 线程调用）；有搜索关键字时只显示匹配的项。</summary>
        private void RefreshResults()
        {
            string kw = SearchKeyword();
            List<CleanItem> snapshot;
            lock (_itemLock)
            {
                snapshot = new List<CleanItem>(_items);
                snapshot.Sort(delegate(CleanItem a, CleanItem b)
                {
                    int c = string.Compare(a.M.Name, b.M.Name, StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                    return string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
                });
            }
            _resultList.Children.Clear();
            foreach (CleanItem it in snapshot)
            {
                if (!MatchItem(it, kw)) continue;

                Grid row = new Grid();
                row.Margin = new Thickness(0, 1, 0, 1);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                CheckBox chk = Wui.Check("");
                // 重建行（搜索过滤会频繁触发）必须保留原有勾选状态，不能一刀切清掉
                chk.IsChecked = it.Chk != null && it.Chk.IsChecked == true;
                chk.Checked += delegate { UpdateResultCount(); };
                chk.Unchecked += delegate { UpdateResultCount(); };
                chk.VerticalAlignment = VerticalAlignment.Center;
                it.Chk = chk;
                row.Children.Add(chk);

                // 名字在前：长路径被截断时也能看到文件 / 文件夹叫什么，而不是只剩〔文件夹〕标记
                string name = System.IO.Path.GetFileName(it.Path.TrimEnd('\\'));
                if (name.Length == 0) name = it.Path;
                TextBlock t = Wui.Text(it.M.DisplayName + "（" + it.M.Name + "）  " + name +
                    (it.IsDir ? "  〔文件夹〕" : "  " + FmtSize(it.Size)) + "   " + it.Path,
                    Wui.SizeBody, false, Wui.KText);
                t.ToolTip = it.Path;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
                Grid.SetColumn(t, 1);
                row.Children.Add(t);
                Grid.SetColumn(chk, 0);
                Grid.SetColumn(t, 1);
                _resultList.Children.Add(row);
            }
            _resultSv.Visibility = _resultList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateResultCount();
        }

        private void UpdateResultCount()
        {
            int total, sel;
            CountItems(out total, out sel);
            string kw = SearchKeyword();
            if (kw.Length == 0)
            {
                _resultCount.Text = total == 0
                    ? "还没扫描。选好扫描位置和目标机器后点「扫描文件」。"
                    : "共 " + total + " 项，已勾选 " + sel + " 项。";
                return;
            }
            int matched = 0;
            lock (_itemLock)
                foreach (CleanItem it in _items)
                    if (MatchItem(it, kw)) matched++;
            _resultCount.Text = "共 " + total + " 项，匹配 " + matched + " 项，已勾选 " + sel + " 项。";
        }

        private void CountItems(out int total, out int selected)
        {
            total = 0;
            selected = 0;
            lock (_itemLock)
            {
                foreach (CleanItem it in _items)
                {
                    total++;
                    if (it.Chk != null && it.Chk.IsChecked == true) selected++;
                }
            }
        }

        /// <summary>全选 / 全不选：有搜索关键字时只作用于匹配出来的项，没搜索才作用于全部。</summary>
        private void SetAllItems(bool on)
        {
            string kw = SearchKeyword();
            lock (_itemLock)
                foreach (CleanItem it in _items)
                    if (it.Chk != null && MatchItem(it, kw)) it.Chk.IsChecked = on;
            UpdateResultCount();
        }

        private void ClearItems()
        {
            lock (_itemLock) _items.Clear();
            if (_search != null && _search.Text.Length > 0) _search.Text = "";   // 触发 TextChanged → RefreshResults
            _resultList.Children.Clear();
            _resultSv.Visibility = Visibility.Collapsed;
            UpdateResultCount();
        }

        private static string FmtSize(long bytes)
        {
            if (bytes >= 1024 * 1024) return (bytes / 1024 / 1024.0).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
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

        /// <summary>开始删除：取当前勾选的文件快照，确认后进入 6 阶段流程。</summary>
        private void OnStartClick()
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> t = Checked();
            if (t.Count == 0) { Wui.Message(_owner, "提示", "请先勾选计算机。"); return; }

            // 按勾选机器筛一遍要删的项（UI 线程拍快照）
            List<CleanItem> picked = new List<CleanItem>();
            lock (_itemLock)
            {
                foreach (CleanItem it in _items)
                    if (it.Chk != null && it.Chk.IsChecked == true && t.Contains(it.M)) picked.Add(it);
            }
            if (picked.Count == 0) { Wui.Message(_owner, "提示", "请先扫描并勾选要删除的文件。"); return; }

            int machines = 0;
            long totalBytes = 0;
            _deleteMap.Clear();
            foreach (CleanItem it in picked)
            {
                if (!it.IsDir) totalBytes += it.Size;
                List<string> list;
                if (!_deleteMap.TryGetValue(it.M, out list)) { list = new List<string>(); _deleteMap[it.M] = list; }
                if (!list.Contains(it.Path)) list.Add(it.Path);
            }
            foreach (Machine m in t)
                if (_deleteMap.ContainsKey(m)) machines++;

            string text =
                "将自动连续执行 6 个阶段（中途不再逐步确认）：关保护 → 重启 → 等在线 → 删除所选 → 恢复还原 → 重启生效。\r\n" +
                "目标 " + machines + " 台机器，共 " + picked.Count + " 项" + (totalBytes > 0 ? "（文件合计 " + FmtSize(totalBytes) + "）" : "") + "。\r\n" +
                "删除不可恢复（不走回收站）；文件夹会连同内容一起删除；重启期间机器离线 1–2 分钟。\r\n\r\n" +
                "确认开始删除？";
            if (!Wui.ConfirmDanger(_owner, "开始删除文件", text, "开始删除")) return;

            _stopAuto = false;
            lock (_alreadyOffLock) _alreadyOff.Clear();
            LogLine("删除流程开始：" + machines + " 台机器，共 " + picked.Count + " 项。");
            RunPhase(0);
        }

        // 每台机器要删的路径快照（开始时拍下，执行阶段直接用）
        private readonly Dictionary<Machine, List<string>> _deleteMap = new Dictionary<Machine, List<string>>();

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
                DoDelete(delegate { AfterPhase(3); });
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

        /// <summary>
        /// 内层列表滚到头（或内容不足一屏）时把滚轮转给外层页面继续滚：
        /// WPF 嵌套 ScrollViewer 会把滚轮事件“吞”在内层，鼠标悬在列表上页面就滚不动。
        /// </summary>
        private static void BubbleWheel(ScrollViewer inner)
        {
            inner.PreviewMouseWheel += delegate(object sender, System.Windows.Input.MouseWheelEventArgs e)
            {
                int delta = e.Delta;
                bool atTop = inner.VerticalOffset <= 0;
                bool atBottom = inner.VerticalOffset + inner.ViewportHeight >= inner.ExtentHeight - 1;
                if ((delta > 0 && atTop) || (delta < 0 && atBottom))
                {
                    e.Handled = true;
                    DependencyObject d = VisualTreeHelper.GetParent(inner);
                    while (d != null)
                    {
                        UIElement parent = d as UIElement;
                        if (parent != null)
                        {
                            System.Windows.Input.MouseWheelEventArgs up =
                                new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, delta);
                            up.RoutedEvent = UIElement.MouseWheelEvent;
                            parent.RaiseEvent(up);
                            return;
                        }
                        d = VisualTreeHelper.GetParent(d);
                    }
                }
            };
        }

        private RemoteTarget TargetFor(Machine m)
        {
            return _targetFactory(m);
        }

        /// <summary>执行一个批量阶段（非模态）：进度显示在阶段 Pill 上，完成后回调 done 续接下一阶段。</summary>
        private void RunStep(string title, Func<Machine, UwfResult> action, StepUi step, Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = _deleteMap.Count > 0 ? new List<Machine>(_deleteMap.Keys) : Checked();
            if (targets.Count == 0) { if (done != null) done(); return; }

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

        // ------------------------------------------------------------ 阶段 4：删除所选文件

        private void DoDelete(Action done)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = new List<Machine>();
            foreach (Machine m in _deleteMap.Keys) targets.Add(m);
            if (targets.Count == 0) { if (done != null) done(); return; }

            SetStatusRunning(_s4);
            SetButtons(false);
            int itemCount = 0;
            foreach (List<string> l in _deleteMap.Values) itemCount += l.Count;
            LogLine("开始删除所选文件：" + targets.Count + " 台机器，共 " + itemCount + " 项。");
            ShowBusy("正在删除文件：" + targets.Count + " 台");

            int ok = 0, bad = 0;
            _runner = new FleetRunner(_alive);
            _runner.Parallelism = Math.Max(1, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                UpdateBusy(-1, -1, "正在删除：" + m.Name + "…（共 " + targets.Count + " 台）");
            };
            _runner.Work = delegate(Machine m)
            {
                List<string> paths;
                if (!_deleteMap.TryGetValue(m, out paths) || paths.Count == 0) { m.LastError = ""; return; }
                StringBuilder ps = new StringBuilder();
                ps.Append("$paths=@(");
                for (int i = 0; i < paths.Count; i++)
                    ps.Append(i > 0 ? "," : "").Append('\'').Append(paths[i].Replace("'", "''")).Append('\'');
                ps.Append(");");
                ps.Append("foreach($p in $paths){ try { Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction Stop; Write-Output ('OK|'+$p) } ");
                ps.Append("catch { Write-Output ('FAIL|'+$p+'|'+$_.Exception.Message) } }");
                UwfResult r = Remote.Exec(TargetFor(m), Remote.EncodedPowerShell(ps.ToString()), 600000);
                if (!r.Ok) { m.LastError = Wui.Short(r.All, 200); return; }
                int fail = 0;
                foreach (string raw in (r.StdOut ?? "").Split('\n'))
                {
                    if (raw.Trim('\r').StartsWith("FAIL|")) fail++;
                }
                m.LastError = fail > 0 ? fail + " 项删除失败（文件被占用或路径已不存在）" : "";
            };
            _runner.Completed = delegate(Machine m)
            {
                if (m.LastError.Length == 0) { ok++; LogLine("  √ " + m.Name + "：所选文件已删除"); }
                else { bad++; LogLine("  × " + m.Name + "：" + m.LastError); }
            };
            _runner.Progress = delegate(int doneCount, int total) { UpdateBusy(doneCount, total, null); };
            _runner.Finished = delegate
            {
                SetButtons(_autoPhase < 0);
                _runningStep = null;
                if (_stopAuto) SetStatus(_s4, "已取消", Wui.KAmber);
                else SetStatus(_s4, "完成 " + ok + " / 失败 " + bad, bad == 0 ? Wui.KGreen : Wui.KAmber);
                LogLine("删除结束：成功 " + ok + " 台，失败 " + bad + " 台。");
                _lastOk = ok;
                _lastBad = bad;
                CloseBusy();
                if (done != null) done();
            };
            _runner.Start(targets);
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
            LogLine("删除流程全部完成：成功 " + _lastOk + " 台，失败 " + _lastBad + " 台。学生机已回到保护状态。");
            Wui.Message(_owner, "删除完成",
                "删除结束：成功 " + _lastOk + " 台，失败 " + _lastBad + " 台。\r\n" +
                "学生机已回到保护状态，删掉的文件重启后也不会回来。失败原因见下方日志。");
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
                    "可在下方日志查看失败原因；处理后再点「开始删除」。");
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
            Log.Info("[删除文件] " + text);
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
            _startButton.IsEnabled = enabled;
            if (_inputCard1 != null) _inputCard1.IsEnabled = enabled;
            if (_inputCard2 != null) _inputCard2.IsEnabled = enabled;
            if (_inputCard3 != null) _inputCard3.IsEnabled = enabled;
        }
    }
}
