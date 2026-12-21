using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>机器清单页（WPF 版）：添加/导入/扫描 + 连接账号设置 + 清单表。</summary>
    public partial class WShell
    {
        private ListView _invList;
        private GridView _invView;
        private TextBlock _invEmpty;
        private TextBox _invUser;
        private TextBox _invPass;
        private TextBlock _invPassSaved;
        private TextBox _invParallel;
        private TextBlock _invCount;
        private Border _credHost;
        private WinButton _acctBtn;
        private int _invSortCol = -1;   // 当前排序列（-1 = 未排序）
        private bool _invSortAsc = true;
        private bool _invHeadDragged;   // 表头这次按下发生了拖列宽：松手时不触发排序
        private static readonly string[] InvSortNames = { "名称", "地址", "分组", "备注" };

        // ------------------------------------------------------------------ page

        private Grid BuildInventoryPage()
        {
            Grid page = new Grid();
            page.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Md, Wui.Space.Xxl, Wui.Space.Lg);
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 动作栏（两行）
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 账号设置（可收起）
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // 清单表

            // ---- 动作栏
            StackPanel bar = new StackPanel();
            bar.SetValue(Grid.RowProperty, 0);
            bar.Margin = new Thickness(0, Wui.Space.Sm, 0, Wui.Space.Md);

            StackPanel bar1 = Wui.HStack();
            _invCount = Wui.Text("已配置 0 台", Wui.SizeH2, true, Wui.KText);
            _invCount.Width = 116;   // 固定宽度（按 4 位数预留）：台数变化时右侧按钮不再左右挪
            _invCount.VerticalAlignment = VerticalAlignment.Center;
            _invCount.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            bar1.Children.Add(_invCount);
            WinButton add = BarBtn("手动添加", delegate { AddMachines(); }, true);
            WinButton addRange = BarBtn("按编号添加", delegate { AddMachineRange(); }, false);
            WinButton import = BarBtn("从文件导入", delegate { ImportMachines(); }, false);
            WinButton scan = BarBtn("扫描网段", delegate { ScanSubnet(); }, false);
            _acctBtn = BarBtn("账号设置", delegate { ToggleCredPanel(); }, false);
            WinButton del = Wui.DangerButton("删除所选");
            del.Padding = BarPad();
            del.Margin = new Thickness(Wui.Space.Xl, 0, Wui.Space.Sm, 0);
            del.Click += delegate { DeleteSelectedMachines(); };
            WinButton clear = Wui.DangerButton("清空清单");
            clear.Padding = BarPad();
            clear.Click += delegate
            {
                if (_fleet.Count == 0) return;
                if (!Confirm("清空机器清单", "将从清单中移除全部 " + _fleet.Count + " 台计算机（不会影响机器本身）。\r\n\r\n确定继续？")) return;
                _fleet.Clear();
                AfterFleetChanged();
            };
            WinButton[] row1 = { add, addRange, import, scan, _acctBtn, del, clear };
            for (int i = 0; i < row1.Length; i++) bar1.Children.Add(row1[i]);
            bar.Children.Add(bar1);

            StackPanel bar2 = Wui.HStack();
            bar2.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock hint = Wui.Text("双击行编辑：显示名 / IP / 分组 / 备注；Ctrl、Shift 可多选批量改", Wui.SizeTiny, false, Wui.KTextMut);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            bar2.Children.Add(hint);
            WinButton check = BarBtn("连接体检", delegate { DiagnoseChecked(); }, false);
            WinButton diagAll = BarBtn("全部体检", delegate { DiagnoseMachines(new List<Machine>(_fleet)); }, false);
            WinButton exportList = BarBtn("导出清单", delegate { ExportMachines(); }, false);
            WinButton rename = BarBtn("批量重命名", delegate { RenameSelectedMachines(); }, false);
            check.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            diagAll.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            exportList.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            bar2.Children.Add(check);
            bar2.Children.Add(diagAll);
            bar2.Children.Add(exportList);
            bar2.Children.Add(rename);
            bar.Children.Add(bar2);
            page.Children.Add(bar);

            // ---- 账号设置（默认收起）
            Border credCard = new Border();
            credCard.SetValue(Grid.RowProperty, 1);
            credCard.CornerRadius = new CornerRadius(Wui.Radius.Card);
            credCard.BorderThickness = new Thickness(1);
            credCard.Padding = new Thickness(Wui.Space.Lg, Wui.Space.Md, Wui.Space.Lg, Wui.Space.Md);
            credCard.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            credCard.Visibility = Visibility.Collapsed;
            credCard.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            credCard.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            _credHost = credCard;

            StackPanel credRow = Wui.HStack();
            TextBlock ul = Wui.Text("用户名", Wui.SizeCap, false, Wui.KTextMut);
            ul.VerticalAlignment = VerticalAlignment.Center;
            credRow.Children.Add(ul);
            _invUser = Wui.Input();
            _invUser.Width = 150;
            _invUser.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            ToolTipService.SetToolTip(_invUser, "工作组填「计算机名\\管理员」，域环境填「域\\账号」");
            credRow.Children.Add(_invUser);
            TextBlock pl = Wui.Text("密码", Wui.SizeCap, false, Wui.KTextMut);
            pl.VerticalAlignment = VerticalAlignment.Center;
            credRow.Children.Add(pl);
            // 密码明文显示（用户要求）：只存在本机、DPAPI 加密，界面上直接可见方便核对
            _invPass = Wui.Input();
            _invPass.Width = 140;
            _invPass.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            ToolTipService.SetToolTip(_invPass, "明文显示已保存的密码；只保存在本机（DPAPI 加密），不会上传");
            credRow.Children.Add(_invPass);
            _invPassSaved = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut2);
            _invPassSaved.VerticalAlignment = VerticalAlignment.Center;
            _invPassSaved.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            credRow.Children.Add(_invPassSaved);
            TextBlock nl = Wui.Text("并发数", Wui.SizeCap, false, Wui.KTextMut);
            nl.VerticalAlignment = VerticalAlignment.Center;
            credRow.Children.Add(nl);
            _invParallel = Wui.Input("12");
            _invParallel.Width = 56;
            _invParallel.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            ToolTipService.SetToolTip(_invParallel, "同时连接的机器数上限（1–32）");
            credRow.Children.Add(_invParallel);
            WinButton save = Wui.PrimaryButton("保存账号");
            save.Padding = BarPad();
            save.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            ToolTipService.SetToolTip(save, "清单与账号保存在：" + Paths.DataDir + "（换教师机复制整个文件夹）");
            save.Click += delegate
            {
                _settings.User = (_invUser.Text ?? "").Trim();
                // 明文显示：输入框里是什么就存什么
                _settings.Password = _invPass.Text ?? "";
                int parallel;
                if (!int.TryParse(_invParallel.Text.Trim(), out parallel)) parallel = 12;
                _settings.Parallel = Math.Max(1, Math.Min(32, parallel));
                if (!SettingsStore.Save(_settings))
                {
                    Log.Error("连接账号没能保存到磁盘。");
                    Wui.Message(this, "保存失败", "保存失败：账号设置没能写入磁盘（详见操作日志）。\r\n\r\n密码没能加密保存，请重试。");
                    return;
                }
                Log.Info("已保存连接账号（密码用当前用户密钥加密保存在本机）。");
                UpdatePassSaved();
                Wui.Message(this, "完成", "已保存。\r\n\r\n密码使用 Windows 的 DPAPI 加密，只有当前 Windows 账号能解密，不会出现在日志和配置文件之外。");
            };
            credRow.Children.Add(save);
            TextBlock credTip = Wui.Text("全部机器共用；密码 DPAPI 加密、仅本机可解", Wui.SizeTiny, false, Wui.KTextMut2);
            credTip.VerticalAlignment = VerticalAlignment.Center;
            credRow.Children.Add(credTip);
            credCard.Child = credRow;
            page.Children.Add(credCard);

            // ---- 清单卡
            // 不用 Wui.Card（内部是 StackPanel，会把列表撑成无限高裁掉底部），
            // 这里手动搭 Grid 卡片：标题行自适应，列表占满剩余高度、自身出滚动条。
            Border listCard = new Border();
            listCard.SetValue(Grid.RowProperty, 2);
            listCard.CornerRadius = new CornerRadius(Wui.Radius.Card);
            listCard.BorderThickness = new Thickness(1);
            listCard.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            listCard.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            listCard.Padding = new Thickness(Wui.Space.Xl, Wui.Space.Lg + 2, Wui.Space.Xl, Wui.Space.Lg + 2);

            StackPanel head = new StackPanel();
            head.Orientation = Orientation.Horizontal;
            head.Margin = new Thickness(0, 0, 0, Wui.Space.Md + 2);
            System.Windows.Shapes.Ellipse dot = new System.Windows.Shapes.Ellipse();
            dot.Width = 8;
            dot.Height = 8;
            dot.Margin = new Thickness(0, 0, 8, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, Wui.KAccent);
            head.Children.Add(dot);
            TextBlock cardTitle = Wui.Text("机器清单", Wui.SizeH2, true, Wui.KText);
            cardTitle.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(cardTitle);

            // ListView + GridView：列宽能拖动调整，悬浮有整行详情
            _invList = new ListView();
            GridView view = new GridView();
            // 名称和地址拆成两列：克隆机常同名，地址（IP）才是区分它们的依据，
            // 挤在一列里既看不全也没法按地址排序核对
            view.Columns.Add(InvCol("名称", 150, delegate(TextBlock t, Machine m)
            {
                t.Text = m.Alias.Length > 0 ? m.Alias : "—";
                t.FontWeight = FontWeights.SemiBold;
            }));
            view.Columns.Add(InvCol("地址", 170, delegate(TextBlock t, Machine m)
            {
                t.Text = m.Name;
                t.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
            }));
            view.Columns.Add(InvCol("分组", 110, delegate(TextBlock t, Machine m) { t.Text = m.Group; }));
            view.Columns.Add(InvCol("备注", 380, delegate(TextBlock t, Machine m)
            {
                t.Text = m.Note;
                t.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
            }));
            _invList.View = view;
            view.ColumnHeaderContainerStyle = (Style)Application.Current.Resources["GridHead"];
            _invList.ItemContainerStyle = (Style)Application.Current.Resources["LvRow"];
            _invList.BorderThickness = new Thickness(0);
            _invList.SetResourceReference(Panel.BackgroundProperty, Wui.KCard);
            // Extended：Ctrl 点选 / Shift 区间选，删除所选、批量改分组备注才能一次操作多台
            _invList.SelectionMode = SelectionMode.Extended;
            _invList.MouseDoubleClick += delegate
            {
                if (_invList.SelectedItems.Count >= 1) EditSelectedMachine();
            };
            // 左键拖拽框选多选（Ctrl / Shift 仍走原生多选；双击让位给编辑）
            RubberSelect.Attach(_invList,
                delegate { _invList.SelectedItems.Clear(); },
                delegate(object item)
                {
                    if (!_invList.SelectedItems.Contains(item)) _invList.SelectedItems.Add(item);
                });
            // 表头交互：单击表头按该列排序（再点换方向）；按住表头中部左右拖 = 调列宽（拖过的那次点击不排序）。
            // 表头模板里盖着一层 Thumb 把手，按下捕获鼠标、松开时把 MouseUp 标记为已处理，
            // 所以必须用「冒泡 MouseUp + handledEventsToo」才能稳定收到；Preview 在部分情况下收不到
            _invList.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(InvHeadDragStart));
            _invList.AddHandler(Thumb.DragDeltaEvent, new DragDeltaEventHandler(InvHeadDragDelta));
            _invList.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate(object s, MouseButtonEventArgs e)
            {
                GridViewColumnHeader hd = InvHeadOf(e.OriginalSource);
                if (hd == null || hd.Column == null) return;
                if (_invHeadDragged) { _invHeadDragged = false; return; }   // 这下是拖列宽，不是点排序
                int col = _invView.Columns.IndexOf(hd.Column);
                if (col >= 0) SortInventory(col);
            }), true);
            // 右键菜单：选中有编辑/体检/复制/删除；空白处给添加入口
            _invList.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e)
            {
                List<Machine> sel = SelectedInventoryMachines();
                ContextMenu menu = new ContextMenu();
                if (sel.Count > 0)
                {
                    menu.Items.Add(MenuItemOf("编辑所选（" + sel.Count + " 台）…", delegate { EditSelectedMachine(); }));
                    menu.Items.Add(MenuItemOf("批量重命名（" + sel.Count + " 台）…", delegate { RenameSelectedMachines(); }));
                    menu.Items.Add(MenuItemOf("复制地址", delegate
                    {
                        List<string> addrs = new List<string>();
                        foreach (Machine m in sel) addrs.Add(m.Name);
                        try { Clipboard.SetText(string.Join("\r\n", addrs.ToArray())); Log.Info("已复制 " + addrs.Count + " 个地址。"); }
                        catch { }
                    }));
                    menu.Items.Add(MenuItemOf("连接体检（所选）", delegate { DiagnoseMachines(sel); }));
                    menu.Items.Add(new Separator());
                    menu.Items.Add(MenuItemOf("删除所选", delegate { DeleteSelectedMachines(); }));
                    menu.Items.Add(new Separator());
                }
                menu.Items.Add(MenuItemOf("手动添加…", delegate { AddMachines(); }));
                menu.Items.Add(MenuItemOf("按编号添加…", delegate { AddMachineRange(); }));
                menu.Items.Add(MenuItemOf("从文件导入…", delegate { ImportMachines(); }));
                menu.Items.Add(MenuItemOf("扫描网段…", delegate { ScanSubnet(); }));
                _invList.ContextMenu = menu;
            };
            // 备注列自动吃掉剩余宽度：GridView 不支持 * 列宽，用 SizeChanged 手动补齐，
            // 消掉行右侧灰白割裂的空白；老师拖过列宽后以拖动的为准
            _invView = view;
            _invList.SizeChanged += delegate { AutofillLastColumn(); };

            // 空清单占位提示
            _invEmpty = Wui.Text("清单还是空的：点上方「手动添加 / 按编号添加 / 从文件导入 / 扫描网段」开始配置学生机。",
                Wui.SizeCap, false, Wui.KTextMut2);
            _invEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _invEmpty.VerticalAlignment = VerticalAlignment.Center;

            Grid listHost = new Grid();
            listHost.Children.Add(_invList);
            listHost.Children.Add(_invEmpty);

            Grid cardRoot = new Grid();
            cardRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            head.SetValue(Grid.RowProperty, 0);
            listHost.SetValue(Grid.RowProperty, 1);
            cardRoot.Children.Add(head);
            cardRoot.Children.Add(listHost);
            listCard.Child = cardRoot;
            page.Children.Add(listCard);

            return page;
        }

        /// <summary>把最后一列（备注）宽度补成容器剩余宽度，行底色就不会在列尾提前断掉。</summary>
        private void AutofillLastColumn()
        {
            if (_invList == null || _invView == null || _invList.ActualWidth <= 0) return;
            double others = 0;
            for (int i = 0; i < _invView.Columns.Count - 1; i++) others += _invView.Columns[i].Width;
            double w = _invList.ActualWidth - others - 24; // 留出纵向滚动条与边距余量
            if (w < 240) w = 240;
            int last = _invView.Columns.Count - 1;
            if (Math.Abs(_invView.Columns[last].Width - w) > 0.5) _invView.Columns[last].Width = w;
        }

        /// <summary>清单列：单元内容在容器加载时按 Machine 填写，悬浮 tooltip 带整行详情。</summary>
        private static GridViewColumn InvCol(string header, double width, Action<TextBlock, Machine> fill)
        {
            DataTemplate dt = new DataTemplate();
            FrameworkElementFactory tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            tb.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(delegate(object s, RoutedEventArgs e)
            {
                TextBlock t = (TextBlock)s;
                Machine m = t.DataContext as Machine;
                if (m == null) return;
                fill(t, m);
                // 悬浮详情：名称 / 地址 / 分组 / 备注 / 当前状态一次看全，列被截断也不怕
                StringBuilder tip = new StringBuilder();
                if (m.Alias.Length > 0) tip.AppendLine("名称：" + m.Alias);
                tip.AppendLine("连接地址：" + m.Name);
                if (m.Group.Length > 0) tip.AppendLine("分组：" + m.Group);
                if (m.Note.Length > 0) tip.AppendLine("备注：" + m.Note);
                tip.Append("状态：" + (m.Busy ? "处理中" : (m.StatusText.Length > 0 ? m.StatusText : "未查询")));
                t.ToolTip = tip.ToString();
            }));
            dt.VisualTree = tb;
            GridViewColumn col = new GridViewColumn();
            col.Header = Wui.Text(header, Wui.SizeTiny, true, Wui.KTextMut);
            col.Width = width;
            col.CellTemplate = dt;
            return col;
        }

        private static Thickness BarPad()
        {
            return new Thickness(12, 5, 12, 6);
        }

        // ------------------------------------------------------------------ 表头：双击排序 / 拖动调宽

        /// <summary>从事件源向上找所属的表头（模板里嵌着文本和拖拽把手，得逐层往外找）。</summary>
        private static GridViewColumnHeader InvHeadOf(object src)
        {
            DependencyObject d = src as DependencyObject;
            while (d != null && !(d is GridViewColumnHeader)) d = VisualTreeHelper.GetParent(d);
            return d as GridViewColumnHeader;
        }

        /// <summary>拖动开始：记下列宽起点（拖动量是累计值，起点算错宽度会漂），并标记这次是拖拽、松手时不排序。</summary>
        private void InvHeadDragStart(object s, DragStartedEventArgs e)
        {
            GridViewColumnHeader head = InvHeadOf(e.OriginalSource);
            if (head == null || head.Column == null) return;
            ((Thumb)e.OriginalSource).Tag = head.ActualWidth;
            _invHeadDragged = true;
        }

        /// <summary>按住表头任意位置横向拖 = 调列宽，最小 36px。</summary>
        private void InvHeadDragDelta(object s, DragDeltaEventArgs e)
        {
            Thumb t = e.OriginalSource as Thumb;
            GridViewColumnHeader head = InvHeadOf(t);
            if (t == null || head == null || head.Column == null || !(t.Tag is double)) return;
            double w = (double)t.Tag + e.HorizontalChange;
            if (w < 36) w = 36;
            head.Column.Width = w;
        }

        /// <summary>单击表头排序：按列值重排清单，键相同保持原相对顺序；同列再点换方向。</summary>
        private void SortInventory(int col)
        {
            if (_fleet.Count == 0) { _invSortCol = col; _invSortAsc = true; MarkInvSortHeader(); return; }
            if (col == _invSortCol) _invSortAsc = !_invSortAsc;
            else { _invSortCol = col; _invSortAsc = true; }

            Machine[] arr = _fleet.ToArray();
            string[] keys = new string[arr.Length];
            for (int i = 0; i < arr.Length; i++) keys[i] = InvSortKey(col, arr[i]);
            int[] idx = new int[arr.Length];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            Array.Sort<int>(idx, delegate(int a, int b)
            {
                int c;
                if (col == 1) c = CompareAddr(arr[a].Name, arr[b].Name);   // 地址列：按 IP 各段数值排（最后一段不再当字符串）
                else c = string.Compare(keys[a], keys[b], StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return _invSortAsc ? c : -c;
                return a - b;   // 键相同保持原顺序，分组一样的机器不乱跳
            });

            _fleet.Clear();
            for (int i = 0; i < idx.Length; i++) _fleet.Add(arr[idx[i]]);
            AfterFleetChanged();    // 保存新顺序并刷新清单 / 机房总览
            MarkInvSortHeader();
        }

        /// <summary>地址排序：IP 按各段数值比较（192.168.1.2 排在 192.168.1.10 前面），不是 IP 的串退回字典序。</summary>
        private static int CompareAddr(string x, string y)
        {
            int[] a = ParseOctets(x), b = ParseOctets(y);
            if (a == null || b == null) return string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
            for (int i = 0; i < 4; i++)
            {
                if (a[i] != b[i]) return a[i] - b[i];
            }
            return 0;
        }

        /// <summary>解析点分地址的 4 段数值；不是合法 IP（数值超界/段数不对）返回 null。</summary>
        private static int[] ParseOctets(string s)
        {
            string[] parts = (s ?? "").Trim().Split('.');
            if (parts.Length != 4) return null;
            int[] v = new int[4];
            for (int i = 0; i < 4; i++)
            {
                int n;
                if (!int.TryParse(parts[i], out n) || n < 0 || n > 255) return null;
                v[i] = n;
            }
            return v;
        }

        private static string InvSortKey(int col, Machine m)
        {
            if (col == 0) return m.Alias;
            if (col == 1) return m.Name;
            if (col == 2) return m.Group;
            return m.Note;
        }

        /// <summary>表头标记排序方向：当前列名后带 ↑ / ↓，其余列还原。</summary>
        private void MarkInvSortHeader()
        {
            if (_invView == null) return;
            for (int i = 0; i < _invView.Columns.Count; i++)
            {
                TextBlock h = _invView.Columns[i].Header as TextBlock;
                if (h == null || i >= InvSortNames.Length) continue;
                h.Text = i == _invSortCol ? InvSortNames[i] + (_invSortAsc ? " ↑" : " ↓") : InvSortNames[i];
            }
        }

        private static WinButton BarBtn(string text, Action onClick, bool primary)
        {
            WinButton b = primary ? Wui.PrimaryButton(text) : Wui.Button(text);
            b.Padding = BarPad();
            b.Click += delegate { onClick(); };
            return b;
        }

        private void ToggleCredPanel()
        {
            bool show = _credHost.Visibility != Visibility.Visible;
            _credHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _acctBtn.Content = show ? "收起设置" : "账号设置";
        }

        // ------------------------------------------------------------------ 清单刷新

        private void RefreshInventory()
        {
            if (_invList == null) return;
            // ListView 的 CellTemplate 在容器加载时按 Machine 填内容和 tooltip，这里只管塞数据
            _invList.Items.Clear();
            foreach (Machine m in _fleet) _invList.Items.Add(m);
            _invCount.Text = "已配置 " + _fleet.Count + " 台";
            if (_invEmpty != null) _invEmpty.Visibility = _fleet.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AutofillLastColumn();
            // 只在输入框为空时回填：切页刷新不能把老师刚输入、还没点“保存账号设置”的账号冲掉
            if ((_invUser.Text ?? "").Trim().Length == 0) _invUser.Text = _settings.User;
            _invParallel.Text = Math.Max(1, Math.Min(32, _settings.Parallel)).ToString();
            UpdatePassSaved();
        }

        /// <summary>密码明文回显到输入框（用户要求）：只回填空框，不冲掉正在编辑的内容。</summary>
        private void UpdatePassSaved()
        {
            if (_invPassSaved == null) return;
            _invPassSaved.Text = _settings.Password.Length > 0 ? "已保存" : "未设置";
            if (_invPass != null && (_invPass.Text ?? "").Length == 0) _invPass.Text = _settings.Password;
        }

        /// <summary>
        /// 远程安装前的母盘检查闸口：以本机实测结果为准，不再用"用户说他确认过了"放行。
        /// </summary>
        private bool EnsureMasterChecks()
        {
            List<AuditResult> results = MasterAudit.HasFresh ? MasterAudit.Last : null;
            if (results == null)
            {
                // 母盘检查十几项、每项最坏几秒：放后台 + 遮罩
                WaitWindow busy = ShowWait("正在检查母盘条件", "正在逐项检查 WMI / 共享 / 防火墙 / UWF…");
                List<AuditResult>[] slot = new List<AuditResult>[1];
                System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
                System.Threading.Tasks.Task.Factory.StartNew(delegate
                {
                    try { slot[0] = MasterAudit.RunAll(); }
                    catch (Exception ex) { Log.Error("母盘检查异常：" + ex.Message); }
                }).ContinueWith(delegate
                {
                    Action done = delegate { busy.CloseFromOwner(); };
                    if (ui != null) ui.Post(delegate { try { done(); } catch { } }, null);
                    else try { done(); } catch { }
                });
                busy.ShowDialog();
                results = slot[0];
                if (results == null) results = new List<AuditResult>();
            }

            AuditVerdict v = MasterAudit.Verdict(results);
            if (v.RemoteReady) return true;

            StringBuilder tips = new StringBuilder();
            foreach (AuditResult r in results)
            {
                if (!r.Ok && r.Required && !string.Equals(r.Category, MasterAudit.CatMaster, StringComparison.Ordinal))
                    tips.AppendLine("• " + r.Name + "：" + Wui.Short(r.Message, 70));
            }

            if (Wui.Confirm(this, "母盘放行检查",
                "母盘放行检查没有通过：\r\n\r\n" + v.Headline + "\r\n\r\n" + tips +
                "\r\n没放行就做母盘，对拷后会出现「全部连不上、装不进软件」。\r\n\r\n" +
                "点「确定」去「母盘放行检查」处理（推荐）；点「取消」先不管，继续远程安装。"))
            {
                SelectPage(2);
                return false;
            }
            Log.Warn("母盘放行检查未通过，用户选择继续：" + Wui.Short(v.Detail, 200));
            return true;
        }

        /// <summary>严格 IPv4（点分四段、每段 0-255）；IPv6 直接放行。
        /// IPAddress.TryParse 会把 "1234" 解成 0.0.4.210，所以四段必须逐段校验。</summary>
        private static bool IsValidIp(string s)
        {
            System.Net.IPAddress addr;
            if (!System.Net.IPAddress.TryParse(s ?? "", out addr)) return false;
            if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return true;
            string[] parts = s.Split('.');
            if (parts.Length != 4) return false;
            foreach (string part in parts)
            {
                int v;
                if (!int.TryParse(part, out v) || v < 0 || v > 255) return false;
            }
            return true;
        }

        private void AfterFleetChanged()
        {
            _byName.Clear();
            foreach (Machine m in _fleet) _byName[m.Name] = m;
            if (!FleetStore.Save(_fleet))
                Log.Warn("机器清单没能保存到磁盘：本次改动只在内存里，重启后会丢。");
            RebuildGrid();
            RefreshInventory();
            UpdateFleetStats();
        }

        // ------------------------------------------------------------------ 添加 / 导入 / 导出

        private void AddMachines()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "手动添加学生机", out body, 460, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("学生机 IP 地址", Wui.SizeCap, true, Wui.KText));
            TextBox ip = Wui.Input();
            ip.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(ip);
            p.Children.Add(Wui.Text("此学生机管理员账号（留空则使用默认账号）", Wui.SizeCap, true, Wui.KText));
            TextBox user = Wui.Input();
            user.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(user);
            p.Children.Add(Wui.Text("密码", Wui.SizeCap, true, Wui.KText));
            PasswordBox pass = Wui.PwdInput();
            pass.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(pass);
            p.Children.Add(Wui.Text("分组（可选）", Wui.SizeCap, true, Wui.KText));
            TextBox group = Wui.Input();
            group.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Lg);
            p.Children.Add(group);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            WinButton ok = Wui.PrimaryButton("添加学生机");
            ok.Padding = BarPad();
            ok.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = BarPad();
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            p.Children.Add(btns);
            body.Children.Add(p);

            bool okClicked = false;
            ok.Click += delegate { okClicked = true; w.Close(); };
            cancel.Click += delegate { w.Close(); };
            w.ShowDialog();
            if (!okClicked) return;

            string host = ip.Text.Trim();
            if (host.Length == 0) { Wui.Message(this, "提示", "请输入学生机 IP 地址。"); return; }
            // 连接地址只收 IP：主机名扫不到、克隆机还会重名，名字应该放显示名
            if (!IsValidIp(host))
            {
                Wui.Message(this, "提示", "这里只能填 IP 地址（例：192.168.1.23）；计算机名请先用「搜索学生机」自动发现，主机名会自动进显示名。");
                return;
            }
            Machine existing;
            if (_byName.TryGetValue(host, out existing))
            {
                existing.User = user.Text.Trim();
                existing.Password = pass.Password;
                if (group.Text.Trim().Length > 0) existing.Group = group.Text.Trim();
                Log.Info("更新学生机独立连接账号：" + host);
            }
            else
            {
                Machine m = new Machine();
                m.Name = host;
                m.User = user.Text.Trim();
                m.Password = pass.Password;
                m.Group = group.Text.Trim();
                _fleet.Add(m);
                _byName[host] = m;
                Log.Info("手动添加学生机：" + host);
            }
            AfterFleetChanged();
            SelectPage(0);
        }

        private int MergeNames(string text, string group, string note)
        {
            int added = 0;
            foreach (string raw in SplitNames(text))
            {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                if (_byName.ContainsKey(name)) continue;
                Machine m = new Machine();
                m.Name = name;
                m.Group = group ?? "";
                m.Note = note ?? "";
                _fleet.Add(m);
                _byName[name] = m;
                added++;
            }
            if (added > 0) Log.Info("添加了 " + added + " 台计算机。");
            return added;
        }

        private IEnumerable<string> SplitNames(string text)
        {
            if (text == null) yield break;
            foreach (string line in text.Replace("\r", "\n").Split('\n'))
            {
                foreach (string part in line.Split(new char[] { ',', '，', ';', '；', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return part;
                }
            }
        }

        private static int ParseNum(TextBox t, int def)
        {
            int v;
            if (!int.TryParse((t.Text ?? "").Trim(), out v)) return def;
            return v;
        }

        private void AddMachineRange()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "按编号批量添加", out body, 500, 0, false);            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);

            // 第一行：IP 前缀 / 起始 / 结束
            Grid row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock l1 = Wui.Text("IP 前缀", Wui.SizeCap, false, Wui.KTextMut);
            l1.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l1, 0);
            row1.Children.Add(l1);
            TextBox prefix = Wui.Input("192.168.1.");
            prefix.Width = 120;
            prefix.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(prefix, 1);
            row1.Children.Add(prefix);
            TextBlock l2 = Wui.Text("起始", Wui.SizeCap, false, Wui.KTextMut);
            l2.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l2, 2);
            row1.Children.Add(l2);
            TextBox from = Wui.Input("1");
            from.Width = 56;
            from.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(from, 3);
            row1.Children.Add(from);
            TextBlock lEnd = Wui.Text("结束", Wui.SizeCap, false, Wui.KTextMut);
            lEnd.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lEnd, 4);
            row1.Children.Add(lEnd);
            TextBox to = Wui.Input("50");
            to.Width = 56;
            to.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            Grid.SetColumn(to, 5);
            row1.Children.Add(to);
            p.Children.Add(row1);

            // 第二行：名字前缀 / 编号位数 / 编号格式
            Grid row2 = new Grid();
            row2.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lName = Wui.Text("名字前缀", Wui.SizeCap, false, Wui.KTextMut);
            lName.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lName, 0);
            row2.Children.Add(lName);
            TextBox namePrefix = Wui.Input("PC-");
            namePrefix.Width = 80;
            namePrefix.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(namePrefix, 1);
            row2.Children.Add(namePrefix);
            TextBlock lDig = Wui.Text("编号位数", Wui.SizeCap, false, Wui.KTextMut);
            lDig.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lDig, 2);
            row2.Children.Add(lDig);
            TextBox digits = Wui.Input("2");
            digits.Width = 50;
            digits.Margin = new Thickness(Wui.Space.Sm, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(digits, 3);
            row2.Children.Add(digits);
            TextBlock lFmt = Wui.Text("编号格式", Wui.SizeCap, false, Wui.KTextMut);
            lFmt.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lFmt, 4);
            row2.Children.Add(lFmt);
            Wui.Dropdown fmt = new Wui.Dropdown();
            fmt.Items = new string[] { "按IP来", "顺序递增" };
            fmt.SetIndex(0);
            fmt.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            Grid.SetColumn(fmt, 5);
            row2.Children.Add(fmt);
            p.Children.Add(row2);

            // 第三行：分组
            Grid row3 = new Grid();
            row3.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l5 = Wui.Text("分组", Wui.SizeCap, false, Wui.KTextMut);
            l5.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l5, 0);
            row3.Children.Add(l5);
            TextBox group = Wui.Input("机房1");
            group.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            Grid.SetColumn(group, 1);
            row3.Children.Add(group);
            p.Children.Add(row3);

            TextBlock example = Wui.Text("", Wui.SizeCap, true, Wui.KText);
            example.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(example);
            TextBlock preview = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            preview.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Lg);
            p.Children.Add(preview);

            Action update = delegate
            {
                int a = Math.Max(1, ParseNum(from, 1));
                int b = Math.Max(1, ParseNum(to, 50));
                int d = Math.Max(1, Math.Min(4, ParseNum(digits, 2)));
                bool byIp = fmt.SelectedIndex == 0;
                int firstNum = byIp ? a : 1;                    // 按IP来：编号=IP 末段；顺序递增：从 1 开始
                int lastNum = byIp ? b : Math.Max(1, b - a + 1);
                string np = namePrefix.Text;
                example.Text = "示例：" + np + firstNum.ToString("D" + d) + " --> " + prefix.Text + a;
                preview.Text = "将添加 " + Math.Max(0, b - a + 1) + " 台：" +
                    np + firstNum.ToString("D" + d) + " --> " + prefix.Text + a +
                    " … " + np + lastNum.ToString("D" + d) + " --> " + prefix.Text + b;
            };
            prefix.TextChanged += delegate { update(); };
            from.TextChanged += delegate { update(); };
            to.TextChanged += delegate { update(); };
            namePrefix.TextChanged += delegate { update(); };
            digits.TextChanged += delegate { update(); };
            fmt.SelectionChanged += delegate { update(); };
            update();

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            WinButton ok = Wui.PrimaryButton("添加");
            ok.Padding = BarPad();
            ok.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = BarPad();
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            p.Children.Add(btns);
            body.Children.Add(p);

            bool okClicked = false;
            ok.Click += delegate { okClicked = true; w.Close(); };
            cancel.Click += delegate { w.Close(); };
            w.ShowDialog();
            if (!okClicked) return;

            int a2 = Math.Max(1, ParseNum(from, 1)), b2 = Math.Max(1, ParseNum(to, 50));
            int d2 = Math.Max(1, Math.Min(4, ParseNum(digits, 2)));
            bool byIp2 = fmt.SelectedIndex == 0;
            string np2 = namePrefix.Text;
            if (b2 < a2) { Wui.Message(this, "提示", "结束编号不能小于起始编号。"); return; }
            // 连接地址只收 IP：整段先校验，有一个不是合法 IP 就整批不加
            for (int i = a2; i <= b2; i++)
            {
                string ip2 = prefix.Text + i;
                if (!IsValidIp(ip2))
                {
                    Wui.Message(this, "提示", "「" + ip2 + "」不是合法的 IP 地址。\r\n\r\nIP 前缀要写到第三段（例：192.168.1.），这里只生成 IP，主机名请用「搜索学生机」自动发现。");
                    return;
                }
            }
            // 显示名 = 名字前缀 + 编号（按IP来：编号=IP 末段；顺序递增：从 1 开始）；IP 已在清单里的跳过
            int added = 0, dup = 0;
            for (int i = a2; i <= b2; i++)
            {
                string ip = prefix.Text + i;
                if (_byName.ContainsKey(ip)) { dup++; continue; }
                int num = byIp2 ? i : i - a2 + 1;
                Machine m = new Machine();
                m.Name = ip;
                m.Alias = np2.Length > 0 ? np2 + num.ToString("D" + d2) : "";
                m.Group = group.Text.Trim();
                _fleet.Add(m);
                _byName[ip] = m;
                added++;
            }
            if (added == 0 && dup > 0)
            {
                Wui.Message(this, "提示", "这些 IP 都已经在清单里了，没有新增。");
                return;
            }
            Log.Info("按编号添加 " + added + " 台计算机" + (dup > 0 ? "（" + dup + " 个 IP 已存在被跳过）" : "") + "。");
            AfterFleetChanged();
        }

        private void ImportMachines()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "导入机器清单";
            dlg.Filter = "文本 / CSV|*.txt;*.csv|所有文件|*.*";
            if (dlg.ShowDialog(this) != true) return;

            int added = 0, skipped = 0;
            string[] lines = File.ReadAllLines(dlg.FileName, Encoding.UTF8);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#")) continue;
                string[] parts = line.Split(new char[] { ',', '\t', ';' });
                string name = parts.Length > 0 ? parts[0].Trim() : "";
                if (name.Length == 0) continue;
                if (name == "IP" || name == "计算机" || string.Equals(name, "name", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "计算机名", StringComparison.OrdinalIgnoreCase)) continue;
                // 连接地址只收 IP：非 IP 的行（主机名等）跳过，不往清单里塞连不上的条目
                if (!IsValidIp(name)) { skipped++; continue; }
                if (_byName.ContainsKey(name)) continue;
                Machine m = new Machine();
                m.Name = name;
                m.Group = parts.Length > 1 ? parts[1].Trim() : "";
                m.Note = parts.Length > 2 ? parts[2].Trim() : "";
                _fleet.Add(m);
                _byName[name] = m;
                added++;
            }
            Log.Info("从文件导入 " + added + " 台计算机（跳过非 IP " + skipped + " 行）：" + dlg.FileName);
            Wui.Message(this, "完成", "导入了 " + added + " 台计算机。" + (skipped > 0 ? "\r\n\r\n另有 " + skipped + " 行不是 IP 地址，已跳过；主机名请用「搜索学生机」自动发现。": ""));
            AfterFleetChanged();
        }

        private void ExportMachines()
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.FileName = "机器清单.csv";
            dlg.Filter = "CSV 文件|*.csv";
            if (dlg.ShowDialog(this) != true) return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("显示名,IP,分组,备注");
            foreach (Machine m in _fleet)
                sb.AppendLine(Csv(m.Alias) + "," + Csv(m.Name) + "," + Csv(m.Group) + "," + Csv(m.Note));
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Log.Info("已导出机器清单：" + dlg.FileName);
        }

        private List<Machine> SelectedInventoryMachines()
        {
            List<Machine> list = new List<Machine>();
            foreach (object o in _invList.SelectedItems)
            {
                Machine m = o as Machine;
                if (m != null) list.Add(m);
            }
            return list;
        }

        private void DeleteSelectedMachines()
        {
            List<Machine> sel = SelectedInventoryMachines();
            if (sel.Count == 0) { Wui.Message(this, "提示", "请先在列表中选择要删除的计算机。"); return; }
            if (!Confirm("删除计算机", "将从清单中移除 " + sel.Count + " 台计算机（不影响机器本身）。")) return;
            foreach (Machine m in sel) _fleet.Remove(m);
            AfterFleetChanged();
        }

        /// <summary>
        /// 批量重命名：把选中的机器按顺序改成「前缀 + 序号」，只改显示名。
        /// 连接地址（IP）不动：地址栏只收 IP，改错就连不上。
        /// </summary>
        private void RenameSelectedMachines()
        {
            List<Machine> sel = SelectedInventoryMachines();
            if (sel.Count == 0) { Wui.Message(this, "提示", "请先选中要重命名的计算机（Ctrl / Shift 可多选）。"); return; }
            // 按清单里的先后排：SelectedItems 是点击顺序，拿它编号会乱
            List<Machine> ordered = new List<Machine>();
            foreach (Machine m in _fleet) if (sel.Contains(m)) ordered.Add(m);
            sel = ordered;

            Window w = new Window();
            Grid body;
            Wui.Frame(w, "批量重命名", out body, 600, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);

            TextBlock intro = Wui.Wrap(Wui.Text("按顺序给选中的 " + sel.Count + " 台计算机改名。", Wui.SizeCap, false, Wui.KTextMut));
            intro.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            p.Children.Add(intro);

            p.Children.Add(Wui.Text("重命名对象", Wui.SizeCap, true, Wui.KText));
            TextBlock objHint = Wui.Text("只改显示名（连接地址 / IP 不变，不影响远程操作）", Wui.SizeCap, false, Wui.KTextMut);
            objHint.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(objHint);

            p.Children.Add(Wui.Text("名称格式", Wui.SizeCap, true, Wui.KText));
            StackPanel fmt = Wui.HStack();
            fmt.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            TextBox prefix = Wui.Input("PC-");
            prefix.Width = 120;
            prefix.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            fmt.Children.Add(prefix);
            TextBlock fl1 = Wui.Text("起始", Wui.SizeCap, false, Wui.KTextMut);
            fl1.VerticalAlignment = VerticalAlignment.Center;
            fl1.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            fmt.Children.Add(fl1);
            TextBox from = Wui.Input("1");
            from.Width = 56;
            from.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            fmt.Children.Add(from);
            TextBlock fl2 = Wui.Text("位数（2 → PC-01）", Wui.SizeCap, false, Wui.KTextMut);
            fl2.VerticalAlignment = VerticalAlignment.Center;
            fl2.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            fmt.Children.Add(fl2);
            TextBox digits = Wui.Input("2");
            digits.Width = 56;
            fmt.Children.Add(digits);
            p.Children.Add(fmt);

            p.Children.Add(Wui.Text("编号顺序", Wui.SizeCap, true, Wui.KText));
            StackPanel sortBox = Wui.HStack();
            sortBox.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            RadioButton rnOrder = Wui.Radio("按清单顺序");
            rnOrder.IsChecked = true;
            rnOrder.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            RadioButton rnAddr = Wui.Radio("按地址（IP）排序");
            rnAddr.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            RadioButton rnName = Wui.Radio("按现有名称排序");
            sortBox.Children.Add(rnOrder);
            sortBox.Children.Add(rnAddr);
            sortBox.Children.Add(rnName);
            p.Children.Add(sortBox);

            TextBlock preview = Wui.Text("", Wui.SizeTiny, false, Wui.KAccent);
            preview.Margin = new Thickness(0, 0, 0, Wui.Space.Lg);
            p.Children.Add(preview);

            Action update = delegate
            {
                List<Machine> list = SortForRename(sel, rnAddr.IsChecked == true, rnName.IsChecked == true);
                int a = Math.Max(1, ParseNum(from, 1));
                int d = Math.Max(1, Math.Min(4, ParseNum(digits, 2)));
                string pf = prefix.Text ?? "";
                preview.Text = "将改名为：" + pf + a.ToString("D" + d) + " … " +
                               pf + (a + list.Count - 1).ToString("D" + d) + "（共 " + list.Count + " 台）";
            };
            prefix.TextChanged += delegate { update(); };
            from.TextChanged += delegate { update(); };
            digits.TextChanged += delegate { update(); };
            rnOrder.Checked += delegate { update(); };
            rnAddr.Checked += delegate { update(); };
            rnName.Checked += delegate { update(); };
            update();

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            WinButton ok = Wui.PrimaryButton("开始重命名");
            ok.Padding = BarPad();
            ok.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = BarPad();
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            p.Children.Add(btns);
            body.Children.Add(p);

            bool okClicked = false;
            ok.Click += delegate { okClicked = true; w.Close(); };
            cancel.Click += delegate { w.Close(); };
            w.ShowDialog();
            if (!okClicked) return;

            List<Machine> targets = SortForRename(sel, rnAddr.IsChecked == true, rnName.IsChecked == true);
            int start = Math.Max(1, ParseNum(from, 1));
            int d2 = Math.Max(1, Math.Min(4, ParseNum(digits, 2)));
            string pfx = prefix.Text ?? "";

            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].Alias = pfx + (start + i).ToString("D" + d2);
            }
            Log.Info("批量重命名 " + targets.Count + " 台：" + pfx + start.ToString("D" + d2) + " 起（只改显示名）");
            AfterFleetChanged();
            Wui.Message(this, "完成", "已重命名 " + targets.Count + " 台计算机。");
        }

        /// <summary>重命名用的排序：清单顺序 / 按地址（IP 数值，主机名排在后面）/ 按现有名称。</summary>
        private static List<Machine> SortForRename(List<Machine> sel, bool byAddress, bool byName)
        {
            List<Machine> list = new List<Machine>(sel);
            if (byAddress)
            {
                list.Sort(delegate(Machine a, Machine b)
                {
                    long x = IpSortKey(a.Name), y = IpSortKey(b.Name);
                    if (x != y) return x < y ? -1 : 1;
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            else if (byName)
            {
                list.Sort(delegate(Machine a, Machine b)
                {
                    return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                });
            }
            return list;
        }

        private static long IpSortKey(string s)
        {
            System.Net.IPAddress ip;
            if (!System.Net.IPAddress.TryParse(s ?? "", out ip)) return long.MaxValue;
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return long.MaxValue;
            return ((long)b[0] << 24) | ((long)b[1] << 16) | ((long)b[2] << 8) | b[3];
        }

        private void EditSelectedMachine()
        {
            List<Machine> sel = SelectedInventoryMachines();
            if (sel.Count == 0) { Wui.Message(this, "提示", "请先选择计算机。"); return; }
            if (sel.Count > 1)
            {
                EditMachinesBatch(sel);
                return;
            }
            Machine m = sel[0];

            Window w = new Window();
            Grid body;
            Wui.Frame(w, "编辑计算机", out body, 470, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);

            p.Children.Add(Wui.Text("显示名（机房总览里显示的名字，留空则显示地址）", Wui.SizeCap, true, Wui.KText));
            TextBox alias = Wui.Input(m.Alias);
            alias.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(alias);

            p.Children.Add(Wui.Text("IP 地址（连接地址，只准填 IP，改了会按新地址连接）", Wui.SizeCap, true, Wui.KText));
            TextBox host = Wui.Input(m.Name);
            host.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(host);

            p.Children.Add(Wui.Text("分组", Wui.SizeCap, true, Wui.KText));
            TextBox group = Wui.Input(m.Group);
            group.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Md);
            p.Children.Add(group);

            p.Children.Add(Wui.Text("备注", Wui.SizeCap, true, Wui.KText));
            TextBox note = Wui.Input(m.Note);
            note.Margin = new Thickness(0, Wui.Space.Xs, 0, Wui.Space.Lg);
            p.Children.Add(note);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            WinButton ok = Wui.PrimaryButton("保存");
            ok.Padding = BarPad();
            ok.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = BarPad();
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            p.Children.Add(btns);
            body.Children.Add(p);

            bool okClicked = false;
            ok.Click += delegate
            {
                string newHost = (host.Text ?? "").Trim();
                if (newHost.Length == 0) { Wui.Message(w, "提示", "IP 地址不能为空。"); return; }
                // 这里只收 IP：主机名连不上也扫不到，名字一律填上面的「显示名」
                if (!IsValidIp(newHost))
                {
                    Wui.Message(w, "提示", "这里只能填 IP 地址（例：192.168.1.23）；计算机名请填到「显示名」。");
                    return;
                }
                Machine other;
                if (_byName.TryGetValue(newHost, out other) && !ReferenceEquals(other, m))
                {
                    Wui.Message(w, "提示", "清单里已有 " + newHost + "，不能重复。");
                    return;
                }
                m.Alias = (alias.Text ?? "").Trim();
                m.Name = newHost;
                m.Group = (group.Text ?? "").Trim();
                m.Note = (note.Text ?? "").Trim();
                okClicked = true;
                w.Close();
            };
            cancel.Click += delegate { w.Close(); };
            w.ShowDialog();
            if (!okClicked) return;

            Log.Info("编辑计算机：" + m.DisplayName + "（地址 " + m.Name + "）");
            AfterFleetChanged();
        }

        /// <summary>多选时批量改分组 / 备注：留空的字段不改，避免把几十台的备注一键清空。</summary>
        private void EditMachinesBatch(List<Machine> sel)
        {
            string group = WuiPrompt("批量修改分组（" + sel.Count + " 台）",
                "将应用到选中的 " + sel.Count + " 台计算机。留空 = 保持各自原分组不变：", "");
            if (group == null) return;
            string note = WuiPrompt("批量修改备注（" + sel.Count + " 台）",
                "将应用到选中的 " + sel.Count + " 台计算机。留空 = 保持各自原备注不变：", "");
            if (note == null) return;

            int changed = 0;
            foreach (Machine m in sel)
            {
                bool touched = false;
                if (group.Trim().Length > 0 && m.Group != group.Trim()) { m.Group = group.Trim(); touched = true; }
                if (note.Trim().Length > 0 && m.Note != note.Trim()) { m.Note = note.Trim(); touched = true; }
                if (touched) changed++;
            }
            Log.Info("批量修改 " + changed + " 台计算机的分组 / 备注。");
            AfterFleetChanged();
        }

        // ------------------------------------------------------------------ 扫描网段

        private void ScanSubnet()
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "扫描网段", out body, 500, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);

            Grid row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock l1 = Wui.Text("网段前缀（写到第三段，例如 192.168.1.）", Wui.SizeCap, false, Wui.KTextMut);
            Grid.SetColumn(l1, 0);
            row1.Children.Add(l1);
            TextBlock l2 = Wui.Text("起始", Wui.SizeCap, false, Wui.KTextMut);
            Grid.SetColumn(l2, 1);
            row1.Children.Add(l2);
            TextBlock l3 = Wui.Text("结束", Wui.SizeCap, false, Wui.KTextMut);
            l3.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            Grid.SetColumn(l3, 2);
            row1.Children.Add(l3);
            p.Children.Add(row1);

            Grid row2 = new Grid();
            row2.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBox prefix = Wui.Input();
            List<string> local = WDiscoveryWindow.LocalPrefixes();
            prefix.Text = local.Count > 0 ? local[0] : "192.168.1.";
            Grid.SetColumn(prefix, 0);
            row2.Children.Add(prefix);
            TextBox from = Wui.Input("1");
            from.Width = 60;
            from.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            Grid.SetColumn(from, 1);
            row2.Children.Add(from);
            TextBox to = Wui.Input("254");
            to.Width = 60;
            to.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            Grid.SetColumn(to, 2);
            row2.Children.Add(to);
            p.Children.Add(row2);

            CheckBox resolve = Wui.Check("尝试解析计算机名（慢）");
            resolve.Margin = new Thickness(0, Wui.Space.Md, 0, Wui.Space.Sm);
            p.Children.Add(resolve);

            TextBlock hintTxt = Wui.Wrap(Wui.Text(
                "先 ping，再探 445 / 135 端口，最后用 ARP 兜底：禁 ping 的机器也能被发现。", Wui.SizeTiny, false, Wui.KTextMut));
            p.Children.Add(hintTxt);

            ProgressBar bar = new ProgressBar();
            bar.Style = (Style)Application.Current.Resources["Progress"];
            bar.Height = 5;
            bar.Minimum = 0;
            bar.Maximum = 100;
            bar.Visibility = Visibility.Collapsed;
            bar.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(bar);

            TextBlock status = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            status.Margin = new Thickness(0, Wui.Space.Sm, 0, Wui.Space.Lg);
            p.Children.Add(status);

            StackPanel btns = Wui.HStack();
            WinButton start = Wui.PrimaryButton("开始扫描");
            start.Padding = BarPad();
            start.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            WinButton close = Wui.Button("关闭");
            close.Padding = BarPad();
            btns.Children.Add(start);
            btns.Children.Add(close);
            p.Children.Add(btns);
            body.Children.Add(p);

            close.Click += delegate { w.Close(); };
            start.Click += delegate
            {
                string pf = prefix.Text.Trim();
                if (!pf.EndsWith(".")) pf += ".";
                int i1 = Math.Max(1, Math.Min(254, ParseNum(from, 1)));
                int i2 = Math.Max(1, Math.Min(254, ParseNum(to, 254)));
                if (i1 > i2) { Wui.Message(w, "提示", "起始不能大于结束。"); return; }

                // 前缀写错（多写一段、乱码）时别白扫 254 个地址
                System.Net.IPAddress probeAddr;
                if (!System.Net.IPAddress.TryParse(pf + "1", out probeAddr) ||
                    probeAddr.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    Wui.Message(w, "提示", "网段格式不对，只能写到第三段再加点，例如：192.168.1.");
                    return;
                }
                bool needNames = resolve.IsChecked == true;
                start.IsEnabled = false;
                bar.Visibility = Visibility.Visible;
                bar.Value = 0;
                status.Text = "扫描中…";

                // 扫描放后台线程：界面保持可响应，进度与结果封送回 UI 线程
                System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
                // 停止信号只能用普通 bool：w.IsLoaded 是依赖属性，后台线程访问会抛异常，
                // 被 Parallel.For 包成“发生一个或多个错误”整次扫描直接失败。
                bool[] stopFlag = new bool[1];
                w.Closed += delegate { stopFlag[0] = true; };
                System.Threading.Tasks.Task.Factory.StartNew(delegate
                {
                    List<string> found = null;
                    Exception scanErr = null;
                    try
                    {
                        found = SubnetScanner.Scan(pf, i1, i2, needNames,
                            delegate(int done, int total, string curIp)
                            {
                                int pct = Math.Min(100, done * 100 / Math.Max(1, total));
                                if (ui != null) ui.Post(delegate
                                {
                                    if (_closed) return;
                                    bar.Value = pct;
                                    // 显示正在扫哪个 IP：两百多个地址扫几十秒，只有一个百分比看着像卡死
                                    status.Text = "正在探测 " + curIp + "…（" + done + " / " + total + "）";
                                }, null);
                            },
                            delegate { return stopFlag[0] || _closed; });
                    }
                    catch (Exception ex)
                    {
                        scanErr = ex;
                    }
                    List<string> result = found;
                    Exception err = scanErr;
                    if (ui == null) return;
                    ui.Post(delegate
                    {
                        if (_closed || stopFlag[0]) return;
                        start.IsEnabled = true;
                        bar.Visibility = Visibility.Collapsed;
                        if (err != null)
                        {
                            status.Text = "扫描失败。";
                            Wui.Message(w, "提示", "扫描失败：" + err.Message);
                            return;
                        }
                        status.Text = "找到 " + (result == null ? 0 : result.Count) + " 台在线主机。";
                        if (result == null) return;
                        int added = 0;
                        foreach (string item in result)
                        {
                            // 扫描结果格式是“主机名|IP”：连接地址必须是 IP（远程操作直接连它），
                            // 解析出的主机名放显示名；以前把主机名当地址、IP 塞备注，全弄反了
                            string[] parts = item.Split('|');
                            string host = parts.Length > 0 ? parts[0] : "";
                            string ip = parts.Length > 1 ? parts[1] : parts[0];
                            if (_byName.ContainsKey(ip)) continue;
                            // 旧版本扫出来的机器地址是主机名：按主机名也查一遍，避免同一台重复入库
                            if (!string.Equals(host, ip, StringComparison.OrdinalIgnoreCase) && _byName.ContainsKey(host)) continue;
                            Machine m = new Machine();
                            m.Name = ip;
                            if (!string.Equals(host, ip, StringComparison.OrdinalIgnoreCase)) m.Alias = host;
                            m.Group = "扫描 " + pf + "x";
                            _fleet.Add(m);
                            _byName[ip] = m;
                            added++;
                        }
                        Log.Info("扫描 " + pf + " 段，找到 " + result.Count + " 台，新增 " + added + " 台。");
                        AfterFleetChanged();
                        w.Close();
                        Wui.Message(this, "完成", "扫描完成：在线 " + result.Count + " 台，新增 " + added + " 台。");
                    }, null);
                });
            };
            w.ShowDialog();
        }
    }
}
