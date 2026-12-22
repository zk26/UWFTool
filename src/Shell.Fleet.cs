using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>
    /// 机房总览页（WPF 版）：动作栏 + 五张统计卡 + 批量/筛选 + 机器表 + 详情。
    /// 业务逻辑与 MainForm.Fleet.cs 完全同源（Remote / FleetRunner / FleetView）。
    /// </summary>
    public partial class WShell
    {
        private Dictionary<string, FleetRow> _rowsByMachine = new Dictionary<string, FleetRow>(StringComparer.OrdinalIgnoreCase);

        private ListBox _rowsList;
        private Grid _gridHeader;
        private Border _gridCard;
        private FrameworkElement _emptyHint;
        private TextBox _search;
        private CheckBox _onlyIssues;
        private CheckBox _selectAll;
        private TextBlock _fleetStatus;
        private TextBox _detail;
        private TextBlock _detailTitle;
        private StatCard _fsTotal, _fsProtected, _fsMaint, _fsPending, _fsError;
        private TextBlock _selCountLabel;
        private WinButton _btnDiscover, _btnRefreshFleet, _btnUwfFleet, _btnServiceFleet, _btnRestartFleet,
                          _btnShutdownFleet, _btnCancelFleet, _btnMore, _btnPauseFleet, _btnResumeFleet;

        // 列宽：与表头/数据行共用（最后一列“说明”吃剩余宽度）。
        // 分组列加宽（网段名如“扫描 192.168.140.”能显示完整），上次操作列相应收窄
        private static readonly double[] ColW = { 36, 106, 96, 90, 84, 92, 66, 80, 60, 90 };
        private static readonly string[] ColHead =
        {
            "", "计算机", "分组", "状态", "保护", "暂停还原", "待重启", "缓存", "通道", "上次操作"
        };

        private class FleetRow
        {
            public Machine M;
            public ListBoxItem Item;
            public CheckBox Chk;
            public Ellipse Dot;
            public TextBlock Name, Group, Status, Protect, Maint, Pending, Usage, Transport, Last, Note;
        }

        // ------------------------------------------------------------------ page

        private Grid BuildFleetPage()
        {
            Grid page = new Grid();
            page.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Md, Wui.Space.Xxl, Wui.Space.Lg);
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // 动作栏
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // 统计
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });          // 批量 / 筛选
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // 表格
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(190) });      // 详情

            // ---- 动作栏
            Grid bar = new Grid();
            bar.SetValue(Grid.RowProperty, 0);
            bar.Margin = new Thickness(0, Wui.Space.Sm, 0, Wui.Space.Md);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _fleetStatus = Wui.Text("就绪。", Wui.SizeBody, true, Wui.KText);
            _fleetStatus.VerticalAlignment = VerticalAlignment.Center;
            _fleetStatus.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            bar.Children.Add(_fleetStatus);

            StackPanel barBtns = Wui.HStack();
            barBtns.SetValue(Grid.ColumnProperty, 1);
            barBtns.VerticalAlignment = VerticalAlignment.Center;
            _btnRefreshFleet = Wui.Button("刷新状态", "BtnPrimary");
            _btnDiscover = Wui.Button("搜索学生机");
            _btnUwfFleet = Wui.Button("UWF ▼");
            _btnServiceFleet = Wui.Button("维修模式 ▼");
            _btnMore = Wui.Button("更多 ▼");
            _btnCancelFleet = Wui.DangerButton("取消");
            _btnCancelFleet.Visibility = Visibility.Collapsed;
            _btnCancelFleet.Click += delegate { if (_runner != null) _runner.Cancel(); };
            _btnRefreshFleet.Click += delegate { RefreshFleet(false); };
            _btnDiscover.Click += delegate { OpenDiscovery(); };
            _btnUwfFleet.Click += delegate { ShowUwfMenu(); };
            _btnServiceFleet.Click += delegate { ShowServicingMenu(); };
            _btnMore.Click += delegate { ShowMoreMenu(); };
            WinButton[] barArr = { _btnRefreshFleet, _btnDiscover, _btnUwfFleet, _btnServiceFleet, _btnMore, _btnCancelFleet };
            for (int i = 0; i < barArr.Length; i++)
            {
                barArr[i].Padding = new Thickness(12, 5, 12, 6);
                if (i > 0) barArr[i].Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
                barBtns.Children.Add(barArr[i]);
            }
            bar.Children.Add(barBtns);
            page.Children.Add(bar);

            // ---- 统计（一行五张）
            Grid stats = new Grid();
            stats.SetValue(Grid.RowProperty, 1);
            stats.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            for (int i = 0; i < 5; i++) stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _fsTotal = new StatCard("总数");
            _fsProtected = new StatCard("保护中");
            _fsMaint = new StatCard("暂停还原");
            _fsPending = new StatCard("待重启");
            _fsError = new StatCard("离线 / 失败");
            _fsTotal.Set("0", Wui.KText, "台");
            _fsProtected.Set("0", Wui.KText, "台");
            _fsMaint.Set("0", Wui.KText, "台");
            _fsPending.Set("0", Wui.KText, "台");
            _fsError.Set("0", Wui.KText, "台");
            StatCard[] fsArr = { _fsTotal, _fsProtected, _fsMaint, _fsPending, _fsError };
            for (int i = 0; i < 5; i++)
            {
                fsArr[i].Margin = new Thickness(0, 0, i == 4 ? 0 : Wui.Space.Md, 0);
                stats.Children.Add(fsArr[i]);
                Grid.SetColumn(fsArr[i], i);
            }
            page.Children.Add(stats);

            // ---- 批量操作 + 筛选
            Grid batch = new Grid();
            batch.SetValue(Grid.RowProperty, 2);
            batch.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            batch.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            batch.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel batchBtns = Wui.HStack();
            batchBtns.SetValue(Grid.ColumnProperty, 0);
            _selCountLabel = Wui.Text("已选 0 台", Wui.SizeBody, true, Wui.KText);
            _selCountLabel.VerticalAlignment = VerticalAlignment.Center;
            _selCountLabel.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            batchBtns.Children.Add(_selCountLabel);
            _btnPauseFleet = BatchBtn("暂停还原", delegate { StartAction("disable", "暂停还原"); });
            _btnResumeFleet = BatchBtn("恢复还原", delegate { StartAction("enable", "恢复还原"); });
            _btnRestartFleet = BatchBtn("重启", delegate { StartAction("restart", "重启"); });
            _btnShutdownFleet = BatchBtn("关机", delegate { StartAction("shutdown", "关机"); });
            WinButton[] batchArr = { _btnPauseFleet, _btnResumeFleet, _btnRestartFleet, _btnShutdownFleet };
            for (int i = 0; i < batchArr.Length; i++) batchBtns.Children.Add(batchArr[i]);
            batch.Children.Add(batchBtns);

            StackPanel filterBar = Wui.HStack();
            filterBar.SetValue(Grid.ColumnProperty, 1);
            _onlyIssues = Wui.Check("只看异常");
            _onlyIssues.VerticalAlignment = VerticalAlignment.Center;
            _onlyIssues.Click += delegate { ApplyFilter(); };
            filterBar.Children.Add(_onlyIssues);
            _search = Wui.Input();
            _search.Width = 180;
            _search.Padding = new Thickness(8, 4, 8, 5);
            _search.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            _search.TextChanged += delegate { ApplyFilter(); };
            filterBar.Children.Add(_search);
            batch.Children.Add(filterBar);
            page.Children.Add(batch);

            // ---- 表格卡
            Border tableCard = new Border();
            tableCard.SetValue(Grid.RowProperty, 3);
            tableCard.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            tableCard.CornerRadius = new CornerRadius(Wui.Radius.Card);
            tableCard.BorderThickness = new Thickness(1);
            tableCard.ClipToBounds = true;
            tableCard.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            tableCard.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            _gridCard = tableCard;

            Grid tableHost = new Grid();
            tableHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tableHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _gridHeader = MakeGridHeader();
            // 表头带底色画在不带边距的外层 Border 上，铺满卡片全宽（圆角由卡片裁剪）；
            // 列内容自身保持 12px 左右缩进
            Border headBand = new Border();
            headBand.Child = _gridHeader;
            headBand.SetResourceReference(Panel.BackgroundProperty, Wui.KCardSub);
            headBand.SetValue(Grid.RowProperty, 0);
            tableHost.Children.Add(headBand);

            _rowsList = new ListBox();
            _rowsList.SetValue(Grid.RowProperty, 1);
            _rowsList.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
            _rowsList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _rowsList.BorderThickness = new Thickness(0);
            // 禁用横向滚动：行会被约束在视口宽度内，星号说明列自适应收窄（配 TextTrimming 显示省略号）
            _rowsList.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            _rowsList.SetResourceReference(Panel.BackgroundProperty, Wui.KCard);
            _rowsList.SelectionChanged += delegate { ShowDetailForSelected(); };
            _rowsList.PreviewMouseRightButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // 右键先选中鼠标所指的那一行，否则菜单会作用在别的机器上
                ListBoxItem lbi = ItemsControl.ContainerFromElement(_rowsList, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (lbi != null) lbi.IsSelected = true;
            };
            // 左键拖拽框选：相交的行直接勾上（机房总览的“选中”就是行首复选框）
            RubberSelect.Attach(_rowsList,
                delegate { },
                delegate(object item)
                {
                    FrameworkElement fe = item as FrameworkElement;
                    FleetRow r = RowOfElement(fe);
                    if (r != null && r.Chk.IsChecked != true)
                    {
                        r.Chk.IsChecked = true;
                        UpdateSelectionCount();
                    }
                });
            // 右键菜单：单机操作 + 勾选机器的批量操作
            _rowsList.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e)
            {
                FleetRow under = RowAtMouse();
                ContextMenu menu = new ContextMenu();
                if (under != null)
                {
                    Machine m = under.M;
                    if (under.Chk.IsChecked == true)
                        menu.Items.Add(MenuItemOf("取消勾选这台", delegate { under.Chk.IsChecked = false; UpdateSelectionCount(); }));
                    else
                        menu.Items.Add(MenuItemOf("勾选这台（也可框选批量勾）", delegate { under.Chk.IsChecked = true; UpdateSelectionCount(); }));
                    menu.Items.Add(MenuItemOf("复制地址", delegate
                    {
                        try { Clipboard.SetText(m.Name); Log.Info("已复制地址：" + m.Name); }
                        catch { }
                    }));
                    menu.Items.Add(MenuItemOf("打开目录（C$）", delegate { OpenMachineFolder(m); }));
                    menu.Items.Add(new Separator());
                }
                menu.Items.Add(MenuItemOf("暂停还原（勾选的机器）", delegate { StartAction("disable", "暂停还原"); }));
                menu.Items.Add(MenuItemOf("恢复还原（勾选的机器）", delegate { StartAction("enable", "恢复还原"); }));
                menu.Items.Add(MenuItemOf("重启（勾选的机器）", delegate { StartAction("restart", "重启"); }));
                menu.Items.Add(MenuItemOf("关机（勾选的机器）", delegate { StartAction("shutdown", "关机"); }));
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuItemOf("全选（当前显示）", delegate
                {
                    foreach (FleetRow r in _rowsByMachine.Values)
                        if (r.Item.Visibility == Visibility.Visible) r.Chk.IsChecked = true;
                    UpdateSelectionCount();
                }));
                menu.Items.Add(MenuItemOf("全不选", delegate
                {
                    foreach (FleetRow r in _rowsByMachine.Values) r.Chk.IsChecked = false;
                    UpdateSelectionCount();
                }));
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuItemOf("打开机器清单", delegate { SelectPage(1); }));
                _rowsList.ContextMenu = menu;
            };
            tableHost.Children.Add(_rowsList);

            // 空态提示：先组装好 layered 再一次性挂到卡片上，
            // 顺序错了会出现“元素已是另一个元素的逻辑子元素”
            FrameworkElement hint = Wui.EmptyState("monitor", "还没有计算机", "点「搜索学生机」自动发现，或到「机器清单」批量添加");
            hint.IsHitTestVisible = false;
            hint.Visibility = Visibility.Collapsed;
            Grid layered = new Grid();
            layered.Children.Add(tableHost);
            layered.Children.Add(hint);
            tableCard.Child = layered;
            _emptyHint = hint;
            page.Children.Add(tableCard);

            // ---- 详情
            Border detailCard = new Border();
            detailCard.SetValue(Grid.RowProperty, 4);
            detailCard.CornerRadius = new CornerRadius(Wui.Radius.Card);
            detailCard.BorderThickness = new Thickness(1);
            detailCard.Padding = new Thickness(Wui.Space.Lg, Wui.Space.Md, Wui.Space.Lg, Wui.Space.Md);
            detailCard.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            detailCard.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);

            Grid detailGrid = new Grid();
            detailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            detailGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid dTop = new Grid();
            dTop.SetValue(Grid.RowProperty, 0);
            dTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _detailTitle = Wui.Text("选中一台计算机查看详情", Wui.SizeBody, true, Wui.KText);
            _detailTitle.VerticalAlignment = VerticalAlignment.Center;
            dTop.Children.Add(_detailTitle);

            StackPanel db = Wui.HStack();
            db.SetValue(Grid.ColumnProperty, 1);
            WinButton bRefreshOne = SmallButton("刷新此台", delegate { RefreshOne(); });
            WinButton bDiag = SmallButton("连接体检", delegate { DiagnoseSelected(); });
            WinButton bRaw = SmallButton("原始输出", delegate { ShowRawSelected(); });
            WinButton bEx = SmallButton("排除项…", delegate { OpenExclusionsDialog(); });
            WinButton bOpen = SmallButton("打开目录", delegate
            {
                Machine m = SelectedMachine();
                if (m == null) { Wui.Message(this, "提示", "请先选中一台计算机。"); return; }
                OpenMachineFolder(m);
            });
            WinButton bCopy = SmallButton("复制详情", delegate
            {
                try { if (_detail.Text.Length > 0) Clipboard.SetText(_detail.Text); }
                catch (Exception ex) { Wui.Message(this, "复制失败", ex.Message); }
            });
            WinButton[] dArr = { bRefreshOne, bDiag, bRaw, bEx, bOpen, bCopy };
            for (int i = 0; i < dArr.Length; i++)
            {
                if (i > 0) dArr[i].Margin = new Thickness(Wui.Space.Xs, 0, 0, 0);
                db.Children.Add(dArr[i]);
            }
            dTop.Children.Add(db);
            detailGrid.Children.Add(dTop);

            _detail = Wui.MonoInput(true);
            _detail.SetValue(Grid.RowProperty, 1);
            _detail.IsReadOnly = true;
            _detail.AcceptsReturn = true;
            _detail.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.Text = "点击表格任意一行，这里显示它的连接、保护状态和最近错误；双击一行可直接打开它的 C 盘（\\\\机器名\\C$）。";
            detailGrid.Children.Add(_detail);
            detailCard.Child = detailGrid;
            page.Children.Add(detailCard);

            return page;
        }

        private static WinButton BatchBtn(string text, Action onClick)
        {
            WinButton b = Wui.Button(text);
            b.Padding = new Thickness(14, 6, 14, 7);
            b.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);   // 按钮之间统一拉开 12px
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Click += delegate { onClick(); };
            return b;
        }

        private static WinButton SmallButton(string text, Action onClick)
        {
            WinButton b = Wui.Button(text);
            b.Padding = new Thickness(10, 4, 10, 5);
            b.FontSize = Wui.SizeCap;
            b.Click += delegate { onClick(); };
            return b;
        }

        private static void AddCells(Grid g, TextBlock[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].Margin = new Thickness(0, 0, Wui.Space.Md, 0);
                Grid.SetColumn(cells[i], i + 1);   // 第 0 列是勾选框
                g.Children.Add(cells[i]);
            }
        }

        private Grid MakeGridHeader()
        {
            Grid head = new Grid();
            head.Margin = new Thickness(Wui.Space.Md, 0, Wui.Space.Md, 0);
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColW[0]) });
            for (int i = 1; i < ColW.Length; i++) head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColW[i]) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // 第 0 列：全选复选框（无文字），勾选/取消当前显示的全部机器
            _selectAll = Wui.Check("");
            _selectAll.HorizontalAlignment = HorizontalAlignment.Center;
            _selectAll.VerticalAlignment = VerticalAlignment.Center;
            _selectAll.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            _selectAll.Click += delegate
            {
                bool check = _selectAll.IsChecked == true;
                foreach (FleetRow r in _rowsByMachine.Values)
                {
                    if (r.Item.Visibility == Visibility.Visible) r.Chk.IsChecked = check;
                }
                UpdateSelectionCount();
            };
            Grid.SetColumn(_selectAll, 0);
            head.Children.Add(_selectAll);
            for (int i = 1; i < ColHead.Length; i++)
            {
                TextBlock t = Wui.Text(ColHead[i], Wui.SizeTiny, true, Wui.KTextMut);
                t.Margin = new Thickness(0, 7, Wui.Space.Md, 7);
                Grid.SetColumn(t, i);
                head.Children.Add(t);
            }
            TextBlock tNote = Wui.Text("说明", Wui.SizeTiny, true, Wui.KTextMut);
            tNote.Margin = new Thickness(0, 7, 0, 7);
            Grid.SetColumn(tNote, ColHead.Length);
            head.Children.Add(tNote);
            return head;
        }

        private FleetRow MakeRow(Machine m)
        {
            FleetRow r = new FleetRow();
            r.M = m;

            Grid g = new Grid();
            g.Margin = new Thickness(Wui.Space.Md, 0, Wui.Space.Md, 0);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColW[0]) });
            for (int i = 1; i < ColW.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColW[i]) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            r.Chk = new CheckBox();
            r.Chk.Style = (Style)Application.Current.Resources["Check"];
            r.Chk.HorizontalAlignment = HorizontalAlignment.Center;
            r.Chk.VerticalAlignment = VerticalAlignment.Center;
            r.Chk.Click += delegate { UpdateSelectionCount(); };
            g.Children.Add(r.Chk);

            r.Name = Wui.Text(m.DisplayName, Wui.SizeTiny, false, Wui.KText);
            r.Group = Wui.Text(m.Group, Wui.SizeTiny, false, Wui.KTextMut);
            r.Dot = new Ellipse();
            r.Dot.Width = 7;
            r.Dot.Height = 7;
            r.Dot.VerticalAlignment = VerticalAlignment.Center;
            r.Dot.Fill = Brushes.Transparent;
            // 状态列 = 状态点 + 文字
            StackPanel statusCell = Wui.HStack();
            statusCell.Children.Add(r.Dot);
            r.Status = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Status.Margin = new Thickness(5, 0, Wui.Space.Md, 0);
            statusCell.Children.Add(r.Status);
            statusCell.VerticalAlignment = VerticalAlignment.Center;

            r.Protect = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Maint = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Pending = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Usage = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Transport = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Last = Wui.Text("", Wui.SizeTiny, false, Wui.KText);
            r.Note = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut2);

            UIElement[] cells =
            {
                r.Name, r.Group, statusCell, r.Protect, r.Maint,
                r.Pending, r.Usage, r.Transport, r.Last
            };
            for (int i = 0; i < cells.Length; i++)
            {
                UIElement c = cells[i];
                FrameworkElement fe = c as FrameworkElement;
                if (fe != null)
                {
                    TextBlock tb = fe as TextBlock;
                    if (tb != null)
                    {
                        tb.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
                        tb.TextTrimming = TextTrimming.CharacterEllipsis;   // 超宽显示省略号，不再硬裁
                    }
                    fe.VerticalAlignment = VerticalAlignment.Center;
                }
                Grid.SetColumn(c, i + 1);
                g.Children.Add(c);
            }
            // 说明列：超出宽度显示省略号，悬停有完整 ToolTip
            r.Note.VerticalAlignment = VerticalAlignment.Center;
            r.Note.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(r.Note, ColW.Length);
            g.Children.Add(r.Note);
            g.Height = 34;

            ListBoxItem item = new ListBoxItem();
            item.Style = (Style)Application.Current.Resources["LbItem"];
            item.Content = g;
            item.ToolTip = FleetView.NoteText(m);
            item.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
            {
                // 勾选框双击等于“打勾”，别顺手弹出资源管理器
                if (e.OriginalSource is CheckBox) return;
                OpenMachineFolder(m);
            };
            r.Item = item;
            return r;
        }

        // ------------------------------------------------------------------ fleet model

        private void RebuildGrid()
        {
            // 重建前记住已勾选的机器，重建后恢复：加机器/删机器不该把老师选好的目标清空
            HashSet<string> checkedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetRow old in _rowsByMachine.Values)
            {
                if (old.Chk.IsChecked == true) checkedNames.Add(old.M.Name);
            }

            _rowsByMachine.Clear();
            _rowsList.Items.Clear();
            for (int i = 0; i < _fleet.Count; i++)
            {
                Machine m = _fleet[i];
                FleetRow r = MakeRow(m);
                r.Chk.IsChecked = checkedNames.Contains(m.Name);
                _rowsByMachine[m.Name] = r;
                _rowsList.Items.Add(r.Item);
                FillRow(r, m);
            }
            if (_emptyHint != null)
            {
                _emptyHint.Visibility = _fleet.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            ApplyFilter();
        }

        private void FillRow(FleetRow r, Machine m)
        {
            RemoteState st = m.State;
            FleetHealth h = FleetView.Health(st);

            r.Name.Text = m.DisplayName;
            r.Group.Text = m.Group;
            r.Status.Text = FleetView.StatusText(m);
            r.Status.SetResourceReference(TextBlock.ForegroundProperty,
                m.Busy ? Wui.KAccent : HealthKey(h));
            r.Dot.SetResourceReference(Shape.FillProperty, m.Busy ? Wui.KAccent : HealthKey(h));

            r.Protect.Text = FleetView.ProtectText(st);
            r.Protect.SetResourceReference(TextBlock.ForegroundProperty,
                h == FleetHealth.Protected ? Wui.KGreen :
                h == FleetHealth.Queued ? Wui.KAccent :
                h == FleetHealth.Maintenance ? Wui.KAmber :
                h == FleetHealth.Unprotected ? Wui.KRed : Wui.KTextMut);

            r.Maint.Text = FleetView.MaintText(st);
            r.Maint.SetResourceReference(TextBlock.ForegroundProperty,
                st != null && st.Ok && st.UwfPresent && st.InMaintenance ? Wui.KAmber : Wui.KText);

            r.Pending.Text = FleetView.PendingText(st);
            r.Pending.SetResourceReference(TextBlock.ForegroundProperty,
                st != null && st.Ok && st.UwfPresent && (st.PendingReboot || st.QueuedProtect) ? Wui.KAccent : Wui.KText);

            r.Usage.Text = st != null && st.Ok && st.UwfPresent && st.Used >= 0 ? st.Used + " MB" : "—";
            r.Transport.Text = st == null ? "—" : st.TransportText;
            r.Transport.SetResourceReference(TextBlock.ForegroundProperty, st != null && st.Ok ? Wui.KText : Wui.KTextMut);
            r.Last.Text = m.LastAction;
            r.Last.SetResourceReference(TextBlock.ForegroundProperty, m.LastAction.Length > 0 ? Wui.KText : Wui.KTextMut);

            string note = FleetView.NoteText(m);
            r.Note.Text = note;   // 超宽由 TextTrimming 截断显示省略号，悬停有完整 ToolTip
            // 显示名和连接地址不同时，工具提示里带上地址，免得老师对不上哪台是哪台
            r.Item.ToolTip = m.Alias.Length > 0 && !string.Equals(m.Alias, m.Name, StringComparison.Ordinal)
                ? "地址：" + m.Name + "\r\n" + note
                : note;
            r.Note.SetResourceReference(TextBlock.ForegroundProperty,
                h == FleetHealth.Offline || h == FleetHealth.Unprotected ? Wui.KRed :
                h == FleetHealth.Queued || h == FleetHealth.Maintenance ? Wui.KAmber :
                h == FleetHealth.NoUwf ? Wui.KTextMut : Wui.KTextMut2);
        }

        private static string HealthKey(FleetHealth h)
        {
            switch (h)
            {
                case FleetHealth.Protected: return Wui.KGreen;
                case FleetHealth.Queued: return Wui.KAccent;
                case FleetHealth.Maintenance: return Wui.KAmber;
                case FleetHealth.Unprotected: return Wui.KRed;
                case FleetHealth.Offline: return Wui.KRed;
                default: return Wui.KTextMut2;
            }
        }

        private void UpdateFleetRow(Machine m)
        {
            FleetRow r;
            if (_rowsByMachine.TryGetValue(m.Name, out r)) FillRow(r, m);
        }

        private void UpdateFleetStats()
        {
            FleetSummary s = FleetSummary.Of(_fleet);
            int checkedCount = CheckedMachines().Count;

            _fsTotal.Set(s.Total.ToString(), Wui.KText, s.Total == 0 ? "先搜索或添加机器" : "在线 " + s.Online + " 台");
            _fsProtected.Set(s.Protected.ToString(), s.Protected > 0 ? Wui.KGreen : Wui.KText,
                s.Total == 0 ? "" : (s.Queued > 0 ? s.Queued + " 台排队待重启" : "当前受保护"));
            _fsMaint.Set(s.Maintenance.ToString(), s.Maintenance > 0 ? Wui.KAmber : Wui.KText,
                s.Maintenance > 0 ? "装完记得恢复还原" : "");
            _fsPending.Set(s.Pending.ToString(), s.Pending > 0 ? Wui.KAccent : Wui.KText, s.Pending > 0 ? "重启后生效" : "");
            _fsError.Set(s.Error.ToString(), s.Error > 0 ? Wui.KRed : Wui.KText,
                s.NoUwf > 0 ? "其中 " + s.NoUwf + " 台无 UWF" :
                (s.Unprotected > 0 ? s.Unprotected + " 台未保护磁盘" : ""));

            string text;
            if (s.Total == 0)
            {
                text = "清单是空的：点「搜索学生机」自动发现，或到「机器清单」批量添加。";
            }
            else
            {
                text = "共 " + s.Total + " 台 · 在线 " + s.Online + " · 已选 " + checkedCount + " 台";
                if (s.Maintenance > 0) text += " · 暂停还原 " + s.Maintenance;
                if (s.Error > 0) text += " · 异常 " + s.Error;
            }
            if (_runner != null && _runner.Running) text = "正在处理… " + text;
            _fleetStatus.Text = text;

            if (_emptyHint != null)
            {
                _emptyHint.Visibility = s.Total == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            UpdateHeader();
        }

        private List<Machine> CheckedMachines()
        {
            List<Machine> list = new List<Machine>();
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                // 只看当前筛选后能看见的行：否则“筛出 20 台”会连带操作到隐藏的 30 台
                if (r.Item.Visibility != Visibility.Visible) continue;
                if (r.Chk.IsChecked == true) list.Add(r.M);
            }
            return list;
        }

        /// <summary>
        /// 离线 = 已经查过、而且查询失败（无法连接）。
        /// 没查过的（State == null）不算离线，否则刚添加的清单会什么都点不了。
        /// </summary>
        private static bool IsOffline(Machine m)
        {
            return m != null && m.State != null && !m.State.Ok;
        }

        /// <summary>离线时远程动作只会白等超时，还会被误当成“操作失败”，这里直接挡掉。</summary>
        private bool BlockIfOffline(Machine m, string action)
        {
            if (!IsOffline(m)) return false;
            Log.Warn("跳过离线机器：" + m.Name + "（" + action + "）");
            Wui.Message(this, "设备离线",
                m.Name + " 现在处于离线状态，不能" + action + "。\r\n\r\n" +
                "请先确认这台机器已开机、网络通了，再点「刷新此台」或「刷新状态」，" +
                "等状态变成「正常」后再操作。");
            return true;
        }

        /// <summary>
        /// 批量操作前剔掉离线机器：全离线直接拦下，部分离线则先告知要跳过哪几台。
        /// 返回 false 表示调用方应当中止。
        /// </summary>
        private bool FilterOffline(ref List<Machine> targets, string action)
        {
            List<Machine> online = new List<Machine>();
            List<Machine> offline = new List<Machine>();
            foreach (Machine m in targets)
            {
                if (IsOffline(m)) offline.Add(m); else online.Add(m);
            }
            if (offline.Count == 0) return true;

            StringBuilder names = new StringBuilder();
            for (int i = 0; i < offline.Count && i < 10; i++)
            {
                names.Append(i > 0 ? "、" : "").Append(offline[i].Name);
            }
            if (offline.Count > 10) names.Append(" 等 " + offline.Count + " 台");

            foreach (Machine m in offline)
            {
                m.StatusText = "离线，已跳过";
                UpdateFleetRow(m);
            }
            Log.Warn("批量" + action + "：跳过 " + offline.Count + " 台离线机器（" + names + "）。");

            if (online.Count == 0)
            {
                Wui.Message(this, "设备全部离线",
                    "勾选的 " + targets.Count + " 台计算机现在全部离线，无法" + action + "。\r\n\r\n" +
                    names + "\r\n\r\n请先确认机器已开机、网络通了，再点「刷新状态」。");
                return false;
            }

            Wui.Message(this, "部分机器离线",
                "有 " + offline.Count + " 台机器离线，已自动跳过：\r\n\r\n" + names +
                "\r\n\r\n其余 " + online.Count + " 台继续" + action + "。");
            targets = online;
            return true;
        }

        private Machine SelectedMachine()
        {
            FleetRow r = SelectedRow();
            return r == null ? null : r.M;
        }

        private FleetRow SelectedRow()
        {
            if (_rowsList == null || _rowsList.SelectedIndex < 0) return null;
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                if (r.Item == _rowsList.SelectedItem) return r;
            }
            return null;
        }

        private void UpdateSelectionCount()
        {
            int n = CheckedMachines().Count;
            if (_selCountLabel != null) _selCountLabel.Text = "已选 " + n + " 台";
            if (_fleetStatus != null && !(_runner != null && _runner.Running)) UpdateFleetStats();
        }

        private void ApplyFilter()
        {
            string q = (_search.Text ?? "").Trim();
            bool onlyBad = _onlyIssues.IsChecked == true;
            int visibleRows = 0;
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                Machine m = r.M;
                bool visible = true;
                if (q.Length > 0 && m != null)
                {
                    visible = m.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                              || (m.Group ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                              || (m.Note ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                if (onlyBad && m != null)
                {
                    FleetHealth h = FleetView.Health(m.State);
                    visible = visible && (h == FleetHealth.Offline || h == FleetHealth.NoUwf ||
                                          h == FleetHealth.Unprotected || h == FleetHealth.Unknown);
                }
                r.Item.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible) visibleRows++;
            }
            if (_emptyHint != null && _fleet.Count > 0)
            {
                if (visibleRows == 0)
                {
                    SetEmptyHint("没有符合筛选的机器", "清空搜索或取消「只看异常」");
                    _emptyHint.Visibility = Visibility.Visible;
                }
                else
                {
                    SetEmptyHint("还没有计算机", "点「搜索学生机」自动发现，或到「机器清单」批量添加");
                    _emptyHint.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void SetEmptyHint(string title, string desc)
        {
            // EmptyState 结构：StackPanel[icon, title, desc]
            StackPanel p = _emptyHint as StackPanel;
            if (p == null || p.Children.Count < 3) return;
            TextBlock t1 = p.Children[1] as TextBlock;
            TextBlock t2 = p.Children[2] as TextBlock;
            if (t1 != null) t1.Text = title;
            if (t2 != null) t2.Text = desc;
        }

        // ------------------------------------------------------------------ refresh

        private RemoteTarget TargetFor(Machine m)
        {
            RemoteTarget t = new RemoteTarget();
            t.Host = m.Name;
            t.User = string.IsNullOrWhiteSpace(m.User) ? _settings.User : m.User;
            t.Password = string.IsNullOrWhiteSpace(m.User) ? _settings.Password : m.Password;
            return t;
        }

        private RemoteTarget TargetForHost(string host)
        {
            RemoteTarget t = new RemoteTarget();
            t.Host = host;
            t.User = _settings.User;
            t.Password = _settings.Password;
            return t;
        }

        private void RefreshFleet(bool selectedOnly)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = selectedOnly ? CheckedMachines() : new List<Machine>(_fleet);
            if (targets.Count == 0)
            {
                Wui.Message(this, "没有目标", targets.Count == 0 && _fleet.Count == 0
                    ? "还没有添加计算机。请先到“机器清单”页添加，或扫描网段。"
                    : "请先勾选要操作的计算机。");
                return;
            }

            Log.Info("开始刷新 " + targets.Count + " 台计算机的 UWF 状态。");
            StartBatchButtons(false);

            foreach (Machine m in targets)
            {
                m.Busy = true;
                m.StatusText = "查询中";
                UpdateFleetRow(m);
            }

            WaitWindow busy = ShowWait("正在刷新机器状态",
                "正在读取 " + targets.Count + " 台计算机的 UWF 状态。离线机器会先探活、快速跳过，不会一台台干等超时。",
                targets.Count, delegate { if (_runner != null) _runner.Cancel(); });
            int badSoFar = 0;
            int doneSoFar = 0;
            bool[] aliasChanged = new bool[1];   // C#5 匿名方法不能捕获外层局部变量再赋值

            _runner = new FleetRunner(delegate { return !_closed; });
            // 至少 16 路并发：机房里几十台机器，一次刷一台太慢；老配置里的 12 也一并提上来
            _runner.Parallelism = Math.Max(16, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                busy.SetProgress(-1, -1, "正在读取 " + m.Name + " 的 UWF 状态…（已完成 " + doneSoFar + " / " + targets.Count + "）");
            };
            _runner.Work = delegate(Machine m)
            {
                RemoteState st = Remote.Query(TargetFor(m), 15000);
                m.State = st;
                m.Busy = false;
                m.LastSeen = DateTime.Now;
                m.StatusText = st.Ok ? "正常" : "失败";
                m.LastError = st.Ok ? "" : st.Error;
                // 远程读到了主机名就自动补成显示名：机房总览显示“名字”而不是一串 IP
                if (st.Ok && st.MachineName.Length > 0 && m.Alias.Length == 0 &&
                    !string.Equals(st.MachineName, m.Name, StringComparison.OrdinalIgnoreCase))
                {
                    m.Alias = st.MachineName;
                    aliasChanged[0] = true;
                }
            };
            _runner.Completed = delegate(Machine m)
            {
                doneSoFar++;
                if (m.State == null || !m.State.Ok) badSoFar++;
                UpdateFleetRow(m);
            };
            _runner.Progress = delegate(int done, int total)
            {
                _fleetStatus.Text = "已处理 " + done + " / " + total + " 台…";
                busy.SetProgress(done, total, "已完成 " + done + " / " + total + " 台" +
                    (badSoFar > 0 ? "，离线 / 失败 " + badSoFar + " 台" : "") + "。");
            };
            _runner.Finished = delegate
            {
                StartBatchButtons(true);
                UpdateFleetStats();
                if (aliasChanged[0])
                {
                    FleetStore.Save(_fleet);   // 自动带出的显示名落盘，不用老师手动保存
                    RefreshInventory();
                }
                int ok = 0, bad = 0;
                foreach (Machine m in targets)
                {
                    if (m.State != null && m.State.Ok) ok++; else bad++;
                }
                _fleetStatus.Text = "刷新完成：成功 " + ok + " 台，失败 " + bad + " 台。";
                Log.Info("刷新完成：成功 " + ok + " 台，失败 " + bad + " 台。");
                ShowDetailForSelected();   // 刷新后同步更新选中机器的详情，不再停留在旧缓存大小
                busy.CloseFromOwner();
            };
            _runner.Start(targets);
            busy.ShowDialog();

            // 被“取消”提前关掉时后台还在收尾：先把界面和按钮放出来
            if (_runner != null && _runner.Running)
            {
                StartBatchButtons(true);
                UpdateFleetStats();
                _fleetStatus.Text = "已请求取消刷新，正在结束已经发出的查询…";
            }
        }

        private List<Machine> VisibleMachines()
        {
            List<Machine> list = new List<Machine>();
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                if (r.Item.Visibility == Visibility.Visible) list.Add(r.M);
            }
            return list;
        }

        private void RefreshOne()
        {
            Machine m = SelectedMachine();
            if (m == null) return;
            if (_runner != null && _runner.Running) return;
            StartBatchButtons(false);
            m.Busy = true;
            m.StatusText = "查询中";
            UpdateFleetRow(m);

            WaitWindow busy = ShowWait("正在读取 " + m.Name, "正在连接这台计算机并读取 UWF 状态，请等待。", 1, null);

            _runner = new FleetRunner(delegate { return !_closed; });
            _runner.Parallelism = 1;
            _runner.Work = delegate(Machine x)
            {
                RemoteState st = Remote.Query(TargetFor(x), 15000);
                x.State = st;
                x.StatusText = st.Ok ? "正常" : "失败";
                x.LastError = st.Ok ? "" : st.Error;
                x.LastSeen = DateTime.Now;
            };
            _runner.Completed = delegate(Machine x)
            {
                UpdateFleetRow(x);
                busy.SetProgress(1, 1, null);
            };
            _runner.Finished = delegate
            {
                StartBatchButtons(true);
                UpdateFleetStats();
                ShowDetailForSelected();
                busy.CloseFromOwner();
            };
            _runner.Start(new List<Machine> { m });
            busy.ShowDialog();
        }

        // ------------------------------------------------------------------ actions

        private void StartAction(string verb, string title)
        {
            if (_runner != null && _runner.Running) return;
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0)
            {
                Wui.Message(this, "没有选中计算机", "请先勾选要操作的计算机（表格最左边的复选框）。");
                return;
            }
            if (!FilterOffline(ref targets, title)) return;

            // 把机器名一起列出来：筛选/勾选不一致时能当场发现打错了目标
            string nameList = "";
            for (int i = 0; i < targets.Count && i < 8; i++) nameList += (i > 0 ? "、" : "") + targets[i].Name;
            if (targets.Count > 8) nameList += " 等 " + targets.Count + " 台";

            // 维修模式：微软留给 Windows 更新用的模式，退出条件很硬，必须用带加粗的风险提示，不能一句“确定继续”带过
            if (verb == "servicing-enable")
            {
                if (!WarnSimple("进入维修模式（仅 Windows 更新用）",
                    "即将让 " + targets.Count + " 台计算机进入维修模式",
                    "维修模式是微软专门留给 Windows 更新的模式：进去后机器会重启并自动检查更新，期间 UWF 不还原。\r\n\r\n" +
                    "维修模式必须等机房所有电脑的 Windows 更新全部安装完成，才能退出。更新装到一半就退出、断电或强制重启，" +
                    "机器会停在“正在配置更新”，甚至黑屏进不了桌面。\r\n\r\n" +
                    "装软件、改设置不要用维修模式 —— 请用「UWF ▼ → 关闭 UWF」或远程安装向导的「暂停还原」，那只是临时关闭保护，随时可以恢复。\r\n\r\n" +
                    "日常请保持 UWF 保护开启，一般不要进入维修模式。\r\n\r\n" +
                    "本次目标：" + nameList,
                    "确认进入维修模式")) return;
            }
            else if (verb == "servicing-disable")
            {
                if (!WarnSimple("退出维修模式",
                    "即将让 " + targets.Count + " 台计算机退出维修模式",
                    "退出前必须确认所有这些机器的 Windows 更新已经全部装完。更新没装完就退出并重启，机器可能停在“正在配置更新”或直接黑屏。\r\n\r\n" +
                    "退出后要重启才回到正常保护：系统会先把更新配置完，再恢复 UWF 还原。\r\n\r\n" +
                    "重启过程中不要断电、不要反复重启，耐心等它自己回到桌面。\r\n\r\n" +
                    "本次目标：" + nameList,
                    "确认退出维修模式")) return;
            }
            else
            {
                string extra = "";
                if (verb == "disable")
                    extra = "\r\n\r\n暂停还原后，这些机器重启就不再还原；安装完成后必须再执行“恢复还原”，否则会一直不还原。";
                if (verb == "enable")
                    extra = "\r\n\r\n恢复还原后重启，机器会重新保护，本次安装的软件保留。";
                if (verb == "restart" || verb == "shutdown")
                    extra = "\r\n\r\n这个操作会立即执行，请确认没有学生还在使用。";

                if (!Confirm("批量" + title + "（" + targets.Count + " 台）",
                    "将对以下 " + targets.Count + " 台计算机执行：" + title + extra +
                    "\r\n\r\n" + nameList + "\r\n\r\n确定继续？")) return;
            }

            Log.Info("开始批量" + title + "，共 " + targets.Count + " 台。");
            // 维修模式进出时学生机会自己重启，不再额外提示“现在重启”
            bool servicing = verb == "servicing-enable" || verb == "servicing-disable";
            bool rebootRequired = !servicing && (verb == "enable" || verb == "disable");
            List<Machine> finalTargets = targets;
            RunBatchAction(targets, title, delegate(Machine m)
            {
                UwfResult r = Remote.Action(TargetFor(m), verb, m.State);
                if (!r.Ok)
                {
                    m.StatusText = "失败";
                    m.LastError = Wui.Short(r.All, 300);
                    return;
                }
                m.LastAction = title;
                m.StatusText = "已提交";
                m.LastError = "";

                if (verb == "restart" || verb == "shutdown" || servicing)
                {
                    // 重启 / 关机 / 进出维修模式之后旧状态立即作废：
                    // 否则会拿重启前的状态去回读，把“机器正在重启”误报成失败。
                    m.State = null;
                    m.StatusText = verb == "restart" ? "已重启"
                                 : verb == "shutdown" ? "已关机"
                                 : (verb == "servicing-enable" ? "维修模式" : "已退出维修");
                    m.LastAction = title;
                    return;
                }

                System.Threading.Thread.Sleep(400);
                RemoteState st = Remote.Query(TargetFor(m), 15000);
                if (st.Ok)
                {
                    m.State = st;
                    m.LastSeen = DateTime.Now;
                    m.StatusText = "正常";
                    m.LastError = "";
                }
                else
                {
                    m.StatusText = "失败";
                    m.LastError = st.Error;
                }
            }, rebootRequired ? (Action<int, int>)delegate(int ok, int bad)
            {
                if (ok > 0) PromptRestartAfterChange(title, ok, bad, finalTargets);
            } : null);
        }

        private void PromptRestartAfterChange(string title, int ok, int bad, List<Machine> targets)
        {
            if (!Wui.Confirm(this, "需要重启才能生效",
                title + "已提交到 " + ok + " 台计算机" + (bad > 0 ? "，另有 " + bad + " 台失败" : "") +
                "。该设置需要重启后生效。\r\n\r\n是否现在重启已成功提交操作的计算机？")) return;
            List<Machine> restartTargets = new List<Machine>();
            // 只看本次操作的机器：Work 里会把 StatusText 改成“正常”，不能再靠它判断
            foreach (Machine m in targets)
            {
                if (m.LastAction == title) restartTargets.Add(m);
            }
            if (restartTargets.Count == 0)
            {
                Wui.Message(this, "提示", "没有找到本次成功提交的机器，请手动点“重启”。");
                return;
            }
            RunBatchAction(restartTargets, "重启以应用设置", delegate(Machine m)
            {
                UwfResult r = Remote.Action(TargetFor(m), "restart", m.State);
                if (r.Ok)
                {
                    m.State = null;
                    m.StatusText = "已重启";
                    m.LastAction = "重启以应用设置";
                    m.LastError = "";
                }
                else
                {
                    m.StatusText = "失败";
                    m.LastError = Wui.Short(r.All, 300);
                }
            });
        }

        private void RunBatchAction(List<Machine> targets, string title, Action<Machine> work, Action<int, int> afterFinished = null)
        {
            StartBatchButtons(false);
            foreach (Machine m in targets)
            {
                m.Busy = true;
                m.StatusText = "处理中";
                UpdateFleetRow(m);
            }

            WaitWindow busy = ShowWait(title,
                "正在对 " + targets.Count + " 台计算机执行「" + title + "」。每台都要等远程返回，请等待，不要重复点击。",
                targets.Count, delegate { if (_runner != null) _runner.Cancel(); });

            int finishedOk = 0, finishedBad = 0;
            int doneSoFar = 0;
            _runner = new FleetRunner(delegate { return !_closed; });
            _runner.Parallelism = Math.Max(16, _settings.Parallel);
            _runner.Started = delegate(Machine m)
            {
                busy.SetProgress(-1, -1, "正在" + title + "：" + m.Name + "…（已完成 " + doneSoFar + " / " + targets.Count + "）");
            };
            _runner.Work = work;
            _runner.Completed = delegate(Machine m)
            {
                doneSoFar++;
                m.Busy = false;
                UpdateFleetRow(m);
            };
            _runner.Progress = delegate(int done, int total)
            {
                _fleetStatus.Text = title + "：已处理 " + done + " / " + total + " 台…";
                busy.SetProgress(done, total, "已完成 " + done + " / " + total + " 台。");
            };
            _runner.Finished = delegate
            {
                StartBatchButtons(true);
                UpdateFleetStats();
                int ok = 0, bad = 0;
                foreach (Machine m in targets)
                {
                    if (m.StatusText == "失败") bad++; else ok++;
                }
                finishedOk = ok;
                finishedBad = bad;
                _fleetStatus.Text = title + "完成：成功 " + ok + " 台，失败 " + bad + " 台。";
                Log.Info(title + "完成：成功 " + ok + " 台，失败 " + bad + " 台。");
                ShowDetailForSelected();   // 批量操作完成后立刻刷新详情（含刚提交的待重启缓存值）
                busy.CloseFromOwner();
            };
            _runner.Start(targets);
            busy.ShowDialog();

            // 遮罩被“取消”提前关掉时后台还在收尾：先把界面放出来，别让老师对着禁用的按钮等
            if (_runner != null && _runner.Running)
            {
                StartBatchButtons(true);
                UpdateFleetStats();
                Log.Info(title + "：已请求取消，正在结束已经发出的操作…");
                return;
            }

            // 遮罩关掉后再弹后续对话框，否则提示框会被模态遮罩压住、点不到
            if (afterFinished != null) afterFinished(finishedOk, finishedBad);
        }

        private void StartBatchButtons(bool enabled)
        {
            _btnDiscover.IsEnabled = enabled;
            _btnRefreshFleet.IsEnabled = enabled;
            _btnUwfFleet.IsEnabled = enabled;
            _btnServiceFleet.IsEnabled = enabled;
            _btnPauseFleet.IsEnabled = enabled;
            _btnResumeFleet.IsEnabled = enabled;
            _btnRestartFleet.IsEnabled = enabled;
            _btnShutdownFleet.IsEnabled = enabled;
            _btnMore.IsEnabled = enabled;
            _btnCancelFleet.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        }

        // ------------------------------------------------------------------ 菜单

        private static MenuItem MenuItemOf(string header, Action onClick)
        {
            System.Windows.Controls.MenuItem mi = new System.Windows.Controls.MenuItem();
            mi.Header = header;
            mi.FontSize = Wui.SizeBody;
            mi.Click += delegate { onClick(); };
            return mi;
        }

        private static void ShowMenu(FrameworkElement target, params object[] items)
        {
            ContextMenu menu = new ContextMenu();
            for (int i = 0; i < items.Length; i++)
            {
                object it = items[i];
                if (it is string) { menu.Items.Add(new Separator()); continue; }
                menu.Items.Add(it);
            }
            menu.PlacementTarget = target;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void ShowUwfMenu()
        {
            ShowMenu(_btnUwfFleet,
                MenuItemOf("启动 UWF（恢复保护）", delegate { StartAction("enable", "启动 UWF"); }),
                MenuItemOf("关闭 UWF（装软件用这个）", delegate { StartAction("disable", "关闭 UWF"); }),
                "-",
                MenuItemOf("批量设置保护层（缓存）…", delegate { BatchSetOverlay(); }));
        }

        private void ShowServicingMenu()
        {
            ShowMenu(_btnServiceFleet,
                MenuItemOf("进入维修模式（仅 Windows 更新用，一般不要用）", delegate { StartAction("servicing-enable", "进入维修模式"); }),
                MenuItemOf("退出维修模式（先确认更新全部装完）", delegate { StartAction("servicing-disable", "退出维修模式"); }));
        }

        private void ShowMoreMenu()
        {
            ShowMenu(_btnMore,
                MenuItemOf("搜索局域网学生机…", delegate { OpenDiscovery(); }),
                "-",
                MenuItemOf("全选（当前显示）", delegate
                {
                    foreach (FleetRow r in _rowsByMachine.Values)
                        if (r.Item.Visibility == Visibility.Visible) r.Chk.IsChecked = true;
                    UpdateSelectionCount();
                }),
                MenuItemOf("全不选", delegate
                {
                    foreach (FleetRow r in _rowsByMachine.Values) r.Chk.IsChecked = false;
                    UpdateSelectionCount();
                }),
                "-",
                MenuItemOf("批量添加目录排除…", delegate { BatchAddExclusion(); }),
                MenuItemOf("批量删除目录排除…", delegate { BatchRemoveExclusion(); }),
                MenuItemOf("在目标机执行命令…", delegate { BatchRunCommand(); }),
                MenuItemOf("批量设置保护层（缓存）…", delegate { BatchSetOverlay(); }),
                "-",
                MenuItemOf("安装 / 卸载软件（更多功能）", delegate { SelectPage(8); }),
                MenuItemOf("导出结果为 CSV…", delegate { ExportCsv(); }),
                "-",
                MenuItemOf("连接体检（勾选的机器）", delegate { DiagnoseChecked(); }),
                MenuItemOf("打开目录（选中的机器 · C$）", delegate { OpenMachineFolder(SelectedMachine()); }),
                MenuItemOf("打开机器清单", delegate { SelectPage(1); }));
        }

        // ------------------------------------------------------------------ 批量小工具

        // AfterFleetChanged 实现见 Shell.Inventory.cs

        private void BatchAddExclusion()
        {
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) { Wui.Message(this, "提示", "请先勾选计算机。"); return; }
            if (!FilterOffline(ref targets, "添加排除")) return;
            string path = WuiPrompt("批量添加目录排除", "完整路径（如 D:\\作业），写进这个目录的文件不会被还原：", @"D:\作业");
            if (string.IsNullOrEmpty(path)) return;
            if (!Confirm("批量添加排除", "将给 " + targets.Count + " 台计算机添加排除：\r\n" + path + "\r\n\r\n重启后生效。确定继续？")) return;

            Log.Info("批量添加排除 " + path + "，共 " + targets.Count + " 台。");
            RunBatchAction(targets, "添加排除", delegate(Machine m)
            {
                UwfResult r = Remote.AddFileExclusion(TargetFor(m), path);
                m.StatusText = r.Ok ? "已提交" : "失败";
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                if (r.Ok) m.LastAction = "加排除 " + Wui.Short(path, 12);
            });
        }

        private void BatchRemoveExclusion()
        {
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) { Wui.Message(this, "提示", "请先勾选计算机。"); return; }
            if (!FilterOffline(ref targets, "删除排除")) return;
            string path = WuiPrompt("批量删除目录排除", "要移除的排除路径：", @"D:\作业");
            if (string.IsNullOrEmpty(path)) return;
            if (!Confirm("批量删除排除", "将从 " + targets.Count + " 台计算机移除排除：\r\n" + path)) return;

            RunBatchAction(targets, "删除排除", delegate(Machine m)
            {
                UwfResult r = Remote.RemoveFileExclusion(TargetFor(m), path);
                m.StatusText = r.Ok ? "已提交" : "失败";
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
            });
        }

        /// <summary>
        /// 批量设置保护层（UWF 缓存）：可切换缓存模式（RAM/DISK）+ 上限 / 警告 / 严重阈值一起设。
        /// 切换模式时 UWF 要求当前会话已关闭保护：受保护的机器要么先排队关闭保护（重启后重跑完成切换），要么跳过。
        /// 设置完成后回读目标机「下次启动」的配置，把「没排队成功」的机器明确标出来。
        /// </summary>
        private void BatchSetOverlay()
        {
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) { Wui.Message(this, "提示", "请先勾选计算机。"); return; }
            if (!FilterOffline(ref targets, "设置保护层")) return;

            // 取第一台查到缓存状态的机器做参考值：优先用“下次启动”的值（上次刚提交还没重启的），
            // 否则重复打开对话框时又看到重启前的旧值，容易误以为上次没设置成功
            string refName = "";
            int curMax = -1, curWarn = -1, curCrit = -1, curType = -1;
            foreach (Machine m in targets)
            {
                RemoteState st = m.State;
                if (st != null && st.Ok && st.UwfPresent && (st.Max > 0 || st.NextMax > 0))
                {
                    refName = m.Name;
                    curMax = st.NextMax > 0 ? st.NextMax : st.Max;
                    curWarn = st.NextWarn >= 0 ? st.NextWarn : st.Warn;
                    curCrit = st.NextCrit >= 0 ? st.NextCrit : st.Crit;
                    curType = st.NextType >= 0 ? st.NextType : st.Type;
                    break;
                }
            }

            int size, warn, crit, targetType;
            bool disableProtected;
            if (!Wui.OverlayBatch(this, targets.Count, refName, curMax, curWarn, curCrit, curType,
                                  out size, out warn, out crit, out targetType, out disableProtected)) return;

            string typeName = targetType == 1 ? "磁盘 DISK" : "内存 RAM";
            if (!Confirm("批量设置保护层",
                "将把 " + targets.Count + " 台机器的缓存设为：\r\n\r\n" +
                "  模式：" + typeName + "\r\n" +
                "  上限：" + size + " MB\r\n  警告阈值：" + warn + " MB\r\n  严重阈值：" + crit + " MB\r\n\r\n" +
                "（重启一次生效。机器当前已是 " + typeName + " 的只改参数；" +
                "需要切换模式的机器必须先关闭保护并重启，之后重跑本操作完成切换。）\r\n\r\n确定继续？")) return;

            Log.Info("批量设置保护层：模式 " + typeName + "、上限 " + size + " MB、警告 " + warn + " MB、严重 " + crit + " MB，共 " + targets.Count + " 台" +
                     (disableProtected ? "（受保护机器先排队关闭保护）" : ""));
            RunBatchAction(targets, "设置保护层", delegate(Machine m)
            {
                RemoteState st = m.State;
                bool filterOn = st != null && st.Ok && st.UwfPresent && st.FilterCurrent;
                bool typeKnown = st != null && st.Ok && st.Type >= 0;
                bool needSwitch = !typeKnown || st.Type != targetType;

                if (needSwitch && filterOn)
                {
                    if (disableProtected)
                    {
                        UwfResult rd = Remote.Exec(TargetFor(m), "uwfmgr.exe filter disable", 90000);
                        if (!rd.Ok)
                        {
                            m.StatusText = "失败";
                            m.LastError = "关闭保护失败：" + Wui.Short(rd.All, 200);
                            return;
                        }
                        m.StatusText = "已提交";
                        m.LastError = "";
                        m.LastAction = "排队关闭保护（重启后重跑本操作完成切换）";
                        AddMachineHistory(m, "设置保护层 " + typeName + " " + size + " MB：保护中，已排队关闭保护；重启后需重跑本操作完成切换");
                        return;
                    }
                    m.StatusText = "跳过";
                    m.LastError = "保护中：切换缓存模式要先关闭保护并重启（可在对话框里勾选自动关闭）。";
                    AddMachineHistory(m, "设置保护层跳过：" + m.LastError);
                    return;
                }

                List<string> fails = new List<string>();
                if (needSwitch)
                {
                    UwfResult rt = Remote.Exec(TargetFor(m), "uwfmgr.exe overlay set-type " + (targetType == 1 ? "DISK" : "RAM"), 90000);
                    if (!rt.Ok) fails.Add("切换模式：" + Wui.Short(rt.All, 120));
                }
                if (fails.Count == 0)
                {
                    UwfResult r = Remote.Exec(TargetFor(m), "uwfmgr.exe overlay set-size " + size, 90000);
                    if (r.Ok) r = Remote.Exec(TargetFor(m), "uwfmgr.exe overlay set-warningthreshold " + warn, 90000);
                    if (r.Ok) r = Remote.Exec(TargetFor(m), "uwfmgr.exe overlay set-criticalthreshold " + crit, 90000);
                    if (!r.Ok) fails.Add("设置参数：" + Wui.Short(r.All, 120));
                }
                if (fails.Count > 0)
                {
                    m.StatusText = "失败";
                    m.LastError = Wui.Short(string.Join("；", fails.ToArray()), 200);
                    AddMachineHistory(m, "设置保护层失败：" + m.LastError);
                    return;
                }

                // 回读目标机「下次启动」的缓存配置：uwfmgr 返回 0 不代表真的排上了，以回读为准
                UwfResult v = Remote.Exec(TargetFor(m), "uwfmgr.exe overlay get-config", 90000);
                int nMax, nWarn, nCrit, nType;
                Uwf.ParseOverlayNext(v.All, out nMax, out nWarn, out nCrit, out nType);
                if (nMax < 0)
                {
                    m.StatusText = "已提交";
                    m.LastError = "回读失败，无法确认改动是否排队成功（刷新状态后核对）。";
                    m.LastAction = "保护层 " + size + " MB";
                    AddMachineHistory(m, "设置保护层 " + typeName + " " + size + " MB：命令成功但回读失败，无法确认是否写入下次启动");
                    return;
                }
                StringBuilder mismatch = new StringBuilder();
                if (nMax != size) mismatch.Append("上限=" + nMax + " ");
                if (nWarn >= 0 && nWarn != warn) mismatch.Append("警告=" + nWarn + " ");
                if (nCrit >= 0 && nCrit != crit) mismatch.Append("严重=" + nCrit + " ");
                if (needSwitch && nType >= 0 && nType != targetType) mismatch.Append("模式=" + (nType == 1 ? "DISK" : "RAM") + " ");
                if (mismatch.Length > 0)
                {
                    m.StatusText = "未生效";
                    m.LastError = "命令成功但下次启动仍是：" + mismatch.ToString().Trim() + "（重启后如仍不对，把说明列内容发出来排查）。";
                    AddMachineHistory(m, "设置保护层未生效：" + m.LastError);
                    return;
                }
                // 回读确认的值直接记到状态里：详情/说明列立刻显示“下次启动”的新值，不用等重启后再刷新
                if (st != null)
                {
                    st.NextMax = nMax;
                    st.NextWarn = nWarn;
                    st.NextCrit = nCrit;
                    st.NextType = nType >= 0 ? nType : targetType;
                }
                m.StatusText = "已提交";
                m.LastError = "";
                m.LastAction = "保护层 " + size + " MB" + (needSwitch ? " · 切" + typeName : "");
                AddMachineHistory(m, "设置保护层：" + typeName + " · 上限 " + nMax + " MB" +
                    (nWarn >= 0 ? " · 警告 " + nWarn + " MB" : "") +
                    (nCrit >= 0 ? " · 严重 " + nCrit + " MB" : "") +
                    "（已回读确认写入下次启动，重启后生效）");
            });
        }

        /// <summary>记录一台机器的操作历史（运行期，最多保留 30 条），详情里可追溯多次操作各自的结果。</summary>
        private static void AddMachineHistory(Machine m, string text)
        {
            if (m == null || string.IsNullOrEmpty(text)) return;
            m.History.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + text);
            while (m.History.Count > 30) m.History.RemoveAt(m.History.Count - 1);
        }

        /// <summary>命令里的密码要打码再进日志：操作日志会导进诊断包，明文密码不能留在里面。</summary>
        private static string MaskSecrets(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return "";
            string s = System.Text.RegularExpressions.Regex.Replace(cmd,
                @"(?i)(/user:\S+\s+)\S+", "$1******");
            s = System.Text.RegularExpressions.Regex.Replace(s,
                @"(?i)((?:-p|--password|-password|/password|password=)\s*)\S+", "$1******");
            return s;
        }

        private void BatchRunCommand()
        {
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) { Wui.Message(this, "提示", "请先勾选计算机。"); return; }
            if (!FilterOffline(ref targets, "执行命令")) return;
            string cmd = WuiPrompt("在目标机执行命令",
                "命令会在每台机器上以管理员身份执行，例如：\r\n\\\\教师机\\软件\\setup.exe /S", "");
            if (string.IsNullOrEmpty(cmd)) return;
            if (!Confirm("批量执行命令", "将在 " + targets.Count + " 台计算机上执行：\r\n\r\n" + cmd + "\r\n\r\n确定继续？")) return;

            Log.Info("批量执行命令：" + MaskSecrets(cmd) + "（" + targets.Count + " 台）");
            RunBatchAction(targets, "执行命令", delegate(Machine m)
            {
                UwfResult r = Remote.Exec(TargetFor(m), cmd, 600000);
                m.StatusText = r.Ok ? "完成" : "失败";
                m.LastError = r.Ok ? "" : Wui.Short(r.All, 200);
                if (r.Ok) m.LastAction = "执行命令";
            });
        }

        private void ExportCsv()
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.FileName = "uwf-机房状态-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv";
            dlg.Filter = "CSV 文件|*.csv";
            if (dlg.ShowDialog(this) != true) return;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("计算机,分组,状态,保护,暂停还原,待重启,缓存MB,通道,上次操作,说明");
            foreach (Machine m in _fleet)
            {
                RemoteState st = m.State;
                sb.AppendLine(string.Join(",", new string[]
                {
                    Csv(m.Name), Csv(m.Group), Csv(FleetView.StatusText(m)),
                    Csv(FleetView.ProtectText(st)),
                    Csv(st != null && st.Ok && st.UwfPresent && st.InMaintenance ? "是" : "否"),
                    Csv(st != null && st.Ok && st.UwfPresent && (st.PendingReboot || st.QueuedProtect) ? "是" : "否"),
                    Csv(st != null && st.Ok && st.UwfPresent && st.Used >= 0 ? st.Used.ToString() : ""),
                    Csv(st == null ? "" : st.TransportText),
                    Csv(m.LastAction), Csv(FleetView.NoteText(m))
                }));
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Log.Info("已导出结果：" + dlg.FileName);
        }

        private string Csv(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        // ------------------------------------------------------------------ detail

        private void ShowDetailForSelected()
        {
            Machine m = SelectedMachine();
            if (m == null)
            {
                _detailTitle.Text = "选中一台计算机查看详情";
                _detail.Text = "点击表格任意一行，这里显示它的连接、保护状态和最近错误；双击一行可直接打开它的 C 盘（\\\\机器名\\C$）。";
                return;
            }
            RemoteState st = m.State;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(m.DisplayName + (m.Group.Length > 0 ? "    · " + m.Group : "") + (m.Note.Length > 0 ? "    · " + m.Note : ""));
            sb.AppendLine("状态：" + FleetView.StatusText(m) +
                          (m.LastSeen > DateTime.MinValue ? "（上次查询 " + Ago(m.LastSeen) + "）" : "（还没有查询过）"));
            sb.AppendLine();

            if (st == null)
            {
                sb.AppendLine("还没有读取状态：点「刷新状态」或右上「刷新此台」开始。");
                _detail.Text = sb.ToString();
                _detailTitle.Text = m.DisplayName + " · 详情";
                return;
            }

            if (!st.Ok)
            {
                sb.AppendLine("连接：失败（" + st.TransportText + "）");
                string hint = st.ErrorHint;
                if (hint.Length > 0) sb.AppendLine("建议：" + hint);
                sb.AppendLine();
                sb.AppendLine("原始错误：");
                sb.AppendLine(st.Error);
                if (m.LastAction.Length > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("上次操作：" + m.LastAction);
                }
                _detail.Text = sb.ToString();
                _detailTitle.Text = m.DisplayName + " · 无法连接";
                return;
            }

            sb.AppendLine("连接：正常 · 通道 " + st.TransportText);
            sb.AppendLine("UWF：" + (st.UwfPresent ? "已安装" : "未安装（这台机器没有 UWF 组件）"));
            if (st.UwfPresent)
            {
                sb.AppendLine("保护（当前 / 重启后）：" + (st.FilterCurrent ? "开启" : "关闭") + " / " + (st.FilterNext ? "开启" : "关闭") +
                              "    · 暂停还原：" + (st.InMaintenance ? "是" : "否") +
                              (st.ServicingCurrent ? "（维修模式：Windows 更新中）" : ""));
                sb.AppendLine("待重启：" + ((st.PendingReboot || st.QueuedProtect) ? "是（有设置排队，重启后生效）" : "否"));
                sb.AppendLine("受保护卷：" + st.VolumeText +
                              (st.PendingVolumeText != "—" ? "    · 排队保护：" + st.PendingVolumeText : ""));
                sb.AppendLine("缓存：" + (st.Used >= 0 ? st.Used + " MB" : "未知") +
                              (st.Max > 0 ? " / 上限 " + st.Max + " MB" : "") +
                              (st.Free >= 0 ? "    · 剩余 " + st.Free + " MB" : "") +
                              "    · 类型 " + (st.Type == 0 ? "内存 RAM" : (st.Type == 1 ? "磁盘 DISK" : "未知")));
                // 刚提交、还没重启：把“下次启动”的值单独列出来，避免详情只显示旧值让人以为没设置成功
                bool hasNext = st.NextMax > 0 || st.NextWarn >= 0 || st.NextCrit >= 0 || st.NextType >= 0;
                bool nextDiff = (st.NextMax > 0 && st.NextMax != st.Max) ||
                                (st.NextWarn >= 0 && st.NextWarn != st.Warn) ||
                                (st.NextCrit >= 0 && st.NextCrit != st.Crit) ||
                                (st.NextType >= 0 && st.NextType != st.Type);
                if (hasNext && nextDiff)
                {
                    StringBuilder nb = new StringBuilder("下次启动：");
                    if (st.NextMax > 0) nb.Append("上限 " + st.NextMax + " MB    ");
                    if (st.NextWarn >= 0) nb.Append("警告 " + st.NextWarn + " MB    ");
                    if (st.NextCrit >= 0) nb.Append("严重 " + st.NextCrit + " MB    ");
                    if (st.NextType >= 0) nb.Append("类型 " + (st.NextType == 0 ? "内存 RAM" : "磁盘 DISK") + "    ");
                    nb.Append("（重启后生效）");
                    sb.AppendLine(nb.ToString());
                }
            }
            else
            {
                sb.AppendLine("这台机器能连上，但没装 UWF：只能查看，不能远程开关还原。");
            }
            if (m.LastAction.Length > 0) sb.AppendLine("上次操作：" + m.LastAction);
            if (m.LastError.Length > 0) sb.AppendLine("上次错误：" + Wui.Short(m.LastError, 300));
            if (m.History.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("最近操作记录：");
                int shown = Math.Min(8, m.History.Count);
                for (int i = 0; i < shown; i++) sb.AppendLine("  " + m.History[i]);
                if (m.History.Count > shown) sb.AppendLine("  … 共 " + m.History.Count + " 条");
            }
            _detail.Text = sb.ToString();
            _detailTitle.Text = m.DisplayName + " · " + FleetView.StatusText(m);
        }

        private static string Ago(DateTime t)
        {
            TimeSpan span = DateTime.Now - t;
            if (span.TotalSeconds < 60) return Math.Max(0, (int)span.TotalSeconds) + " 秒前";
            if (span.TotalMinutes < 60) return Math.Max(1, (int)span.TotalMinutes) + " 分钟前";
            if (span.TotalHours < 24) return Math.Max(1, (int)span.TotalHours) + " 小时前";
            return Math.Max(1, (int)span.TotalDays) + " 天前";
        }

        /// <summary>行元素 → FleetRow（框选回调里按元素找行）。</summary>
        private FleetRow RowOfElement(FrameworkElement fe)
        {
            if (fe == null) return null;
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                if (ReferenceEquals(r.Item, fe)) return r;
            }
            return null;
        }

        /// <summary>鼠标正下方的那一行（右键菜单用）。</summary>
        private FleetRow RowAtMouse()
        {
            Point p = Mouse.GetPosition(_rowsList);
            foreach (FleetRow r in _rowsByMachine.Values)
            {
                FrameworkElement fe = r.Item;
                if (fe == null || fe.Visibility != Visibility.Visible) continue;
                try
                {
                    Point pos = fe.TransformToVisual(_rowsList).Transform(new Point());
                    if (new Rect(pos, fe.RenderSize).Contains(p)) return r;
                }
                catch { }
            }
            return null;
        }

        private void ShowRawSelected()
        {
            Machine m = SelectedMachine();
            if (m == null) return;
            string text;
            if (m.State == null) text = "还没有查询过这台计算机。";
            else if (m.State.Raw.Length > 0) text = m.State.Raw;
            else text = "本次读取走 " + m.State.TransportText + " 通道，没有保留原始文本。\r\n\r\n" +
                        (m.State.Ok ? "状态读取成功。" : m.State.Error);
            // 附上 uwfmgr 文本复核的原始输出：状态误报时要看目标机 uwfmgr 到底吐了什么
            if (m.State != null && m.State.TextRaw.Length > 0)
                text += "\r\n\r\n──── uwfmgr 文本复核 ────\r\n" + m.State.TextRaw;
            ShowTextDialog(m.Name + " · 原始输出", text);
        }

        /// <summary>
        /// 双击表格 → 用资源管理器打开这台机器的 C 盘（\\机器名\C$）。
        /// 先用「机器清单」里的账号连一次 IPC$：这样资源管理器复用同一次登录会话，
        /// 不会再单独弹“输入网络密码”。连不上也不拦着打开，让资源管理器自己去认证。
        /// </summary>
        private void OpenMachineFolder(Machine m)
        {
            if (m == null) return;
            if (BlockIfOffline(m, "打开它的目录")) return;

            RemoteTarget t = TargetFor(m);
            string share = @"\\" + m.Name + @"\C$";

            // 连共享可能挂到系统网络超时（机器掉线时尤其久）：放后台跑，
            // 别让双击之后整个界面冻在那里。
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                string credError = "";
                if (!string.IsNullOrEmpty(t.User))
                {
                    try { credError = Remote.ConnectShare(t) ?? ""; }
                    catch (Exception ex) { credError = ex.Message; }
                }

                string startErr = "";
                try
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + share + "\"");
                }
                catch (Exception ex) { startErr = ex.Message; }

                Log.Info("打开机器目录：" + share +
                         (credError.Length == 0 ? "" : "（按清单账号连接失败：" + Wui.Short(credError, 120) + "）") +
                         (startErr.Length == 0 ? "" : "（启动资源管理器失败：" + Wui.Short(startErr, 120) + "）"));

                if (startErr.Length == 0 && credError.Length == 0) return;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_closed) return;
                    if (startErr.Length > 0)
                    {
                        Wui.Message(this, "打开目录", "打不开 " + share + "：\r\n\r\n" + startErr);
                    }
                    else
                    {
                        Wui.Message(this, "打开目录",
                            "已经尝试打开 " + share + "，但按「机器清单」里的账号连接失败：\r\n\r\n" + Wui.Short(credError, 400) +
                            "\r\n\r\n资源管理器可能会自己弹窗让你输账号密码；如果它直接报错，先点「连接体检」看是共享没开、防火墙还是账号权限的问题。");
                    }
                }));
            });
        }

        private void DiagnoseSelected()
        {
            Machine m = SelectedMachine();
            if (m == null) { Wui.Message(this, "提示", "请先选中一台计算机。"); return; }
            DiagnoseMachines(new List<Machine> { m });
        }

        private void DiagnoseChecked()
        {
            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) targets = VisibleMachines();
            if (targets.Count == 0) { Wui.Message(this, "提示", "没有可检查的计算机。"); return; }
            DiagnoseMachines(targets);
        }

        private void DiagnoseMachines(List<Machine> targets)
        {
            // 每台体检含 ping/共享/WMI/读状态，单台最长几十秒：放后台跑，用遮罩顶住界面
            if (_fleetStatus != null) _fleetStatus.Text = "正在连接体检 " + targets.Count + " 台…";

            System.Threading.CancellationTokenSource cts = new System.Threading.CancellationTokenSource();
            string[] report = { "" };
            int[] checkedCount = { 0 };

            WaitWindow busy = ShowWait("正在连接体检",
                "正在逐台检查 " + targets.Count + " 台计算机的 ping / 共享 / WMI，单台可能要几十秒。",
                targets.Count, delegate { try { cts.Cancel(); } catch { } });

            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                StringBuilder sb = new StringBuilder();
                try
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        if (cts.IsCancellationRequested)
                        {
                            sb.AppendLine("（已取消，剩余 " + (targets.Count - i) + " 台未检查）");
                            break;
                        }
                        Machine m = targets[i];
                        busy.SetProgress(i, targets.Count, "正在检查 " + m.Name + "（" + (i + 1) + " / " + targets.Count + "）");
                        sb.AppendLine("=== " + m.Name + " ===");
                        sb.AppendLine(Remote.Diagnose(TargetFor(m)));
                        sb.AppendLine();
                        checkedCount[0] = i + 1;
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("体检中断：" + ex.Message);
                }
                report[0] = sb.ToString();
                Action close = delegate { busy.CloseFromOwner(); };
                if (ui != null) ui.Post(delegate { try { close(); } catch { } }, null);
                else try { close(); } catch { }
            });
            busy.ShowDialog();

            if (_closed) return;
            if (_fleetStatus != null)
                _fleetStatus.Text = "连接体检完成" + (checkedCount[0] < targets.Count ? "（已取消）" : "") + "。";
            if (report[0].Length > 0) ShowTextDialog("连接体检（" + targets.Count + " 台）", report[0]);
        }

        private void ShowTextDialog(string title, string text)
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, title, out body, 780, 540, true, false);
            Wui.Center(w, this);

            TextBox box = Wui.MonoInput(true);
            box.IsReadOnly = true;
            box.AcceptsReturn = true;
            box.Text = text;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.Margin = new Thickness(Wui.Space.Xl, Wui.Space.Md, Wui.Space.Xl, Wui.Space.Xl);
            body.Children.Add(box);
            w.ShowDialog();
        }

        private void OpenExclusionsDialog()
        {
            Machine m = SelectedMachine();
            if (m == null) { Wui.Message(this, "提示", "请先选中一台计算机。"); return; }
            // 远程拉取可能要几十秒：放后台，完成后回 UI 线程弹窗
            if (_fleetStatus != null) _fleetStatus.Text = "正在读取 " + m.Name + " 的排除项…";
            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            Machine machine = m;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                StringBuilder sb = new StringBuilder();
                try
                {
                    List<string> files = Remote.FetchFileExclusions(TargetFor(machine), machine.State);
                    List<string> regs = Remote.FetchRegExclusions(TargetFor(machine));
                    sb.AppendLine("文件 / 文件夹排除（" + files.Count + "）：");
                    if (files.Count == 0) sb.AppendLine("  （无）");
                    foreach (string s in files) sb.AppendLine("  " + s);
                    sb.AppendLine();
                    sb.AppendLine("注册表排除（" + regs.Count + "）：");
                    if (regs.Count == 0) sb.AppendLine("  （无）");
                    foreach (string s in regs) sb.AppendLine("  " + s);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("读取失败：" + ex.Message);
                }
                string report = sb.ToString();
                if (ui == null) return;
                ui.Post(delegate
                {
                    if (_closed) return;
                    if (_fleetStatus != null) _fleetStatus.Text = "排除项读取完成。";
                    ShowTextDialog(machine.Name + " · 排除项", report);
                }, null);
            });
        }

        // ------------------------------------------------------------------ 向导入口（W6 迁移）

        // WarnDialog 的 WPF 版：带 **加粗** 正文 + 确认勾选
        private bool WarnSimple(string title, string headline, string text, string okText)
        {
            return Wui.Warn(this, title, headline, text, "我已确认以上风险和前提条件", okText, true);
        }

        // EnsureMasterChecks 实现见 Shell.Inventory.cs（母盘检查闸口）

        private void OpenDiscovery()
        {
            if (_runner != null && _runner.Running)
            {
                Wui.Message(this, "提示", "正在执行批量任务，请等它结束再搜索。");
                return;
            }
            if (string.IsNullOrEmpty(_settings.User))
            {
                if (!Wui.Confirm(this, "还没有设置学生机账号",
                    "用当前 Windows 账号扫描也可以（同名同密码时能读到状态），但机房通常需要用学生机的管理员账号。\r\n\r\n" +
                    "点「确定」直接扫描；点「取消」先去「机器清单」填账号。"))
                {
                    SelectPage(1);
                    return;
                }
            }
            WDiscoveryWindow dlg = new WDiscoveryWindow(delegate(string host) { return TargetForHost(host); });
            Wui.Center(dlg, this);
            if (dlg.ShowDialog() != true) return;
            int added = 0;
            foreach (Machine m in dlg.Result)
            {
                if (_byName.ContainsKey(m.Name)) continue;
                _fleet.Add(m);
                _byName[m.Name] = m;
                added++;
            }
            AfterFleetChanged();
            Log.Info("搜索学生机：发现 " + dlg.Result.Count + " 台，新增 " + added + " 台。");
            if (added > 0)
            {
                SelectPage(0);
                RefreshFleet(false);
            }
            else
            {
                Wui.Message(this, "提示", "发现的机器都已经在清单里了。");
            }
        }

        // 安装 / 卸载软件已搬进「更多功能」页（更多功能 → 安装软件 / 卸载软件），流程面板直接嵌在页面里
    }
}
