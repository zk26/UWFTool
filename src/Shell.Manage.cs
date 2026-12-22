using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>排除管理页 + 磁盘与缓存页（WPF 版）。</summary>
    public partial class WShell
    {
        private ListBox _fileList;
        private ListBox _regList;
        private TextBox _regInput;
        private List<bool> _volChecks = new List<bool>();   // 每个卷「重启后是否保护」的目标状态（原 CheckedListBox）
        private StackPanel _volRows;
        private Border _volPill;
        private TextBlock _volHint;
        private FrameworkElement _volEmpty;
        private TextBlock _exSummary;
        private TextBlock _ovlUsage;
        private TextBox _ovlRamSize, _ovlRamWarn, _ovlRamCrit, _ovlDiskSize, _ovlDiskWarn, _ovlDiskCrit;

        // ------------------------------------------------------------------ 排除管理页

        private Grid BuildExclusionPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // 动作栏
            StackPanel bBody;
            Border bar = Wui.Card("", out bBody, Wui.KAccent);
            Grid barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel bLeft = Wui.VStack();
            _exSummary = Wui.Text("", Wui.SizeH2, true, Wui.KText);
            bLeft.Children.Add(_exSummary);
            TextBlock barHint = Wui.Wrap(Wui.Text("排除项的添加 / 移除都要重启一次才生效。", Wui.SizeCap, false, Wui.KTextMut));
            barHint.Margin = new Thickness(0, 3, Wui.Space.Xl, 0);
            bLeft.Children.Add(barHint);
            Grid.SetColumn(bLeft, 0);
            barGrid.Children.Add(bLeft);
            StackPanel bOps = Wui.HStack();
            bOps.SetValue(Grid.ColumnProperty, 1);
            bOps.VerticalAlignment = VerticalAlignment.Center;
            WinButton addFolder = Wui.PrimaryButton("添加文件夹…");
            addFolder.Padding = new Thickness(14, 6, 14, 7);
            WinButton refreshEx = Wui.Button("刷新");
            refreshEx.Padding = new Thickness(14, 6, 14, 7);
            refreshEx.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            refreshEx.Click += delegate { ReloadState(true); };
            addFolder.Click += delegate
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = "选择要永久保存的文件夹";
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) AddFileExclusionInteractive(dlg.SelectedPath);
            };
            bOps.Children.Add(refreshEx);
            bOps.Children.Add(addFolder);
            barGrid.Children.Add(bOps);
            bBody.Children.Add(barGrid);
            AddCard(stack, bar);

            // 文件 / 文件夹排除
            StackPanel fBody;
            Border fileCard = Wui.Card("文件 / 文件夹排除", out fBody, null);
            Grid fTop = new Grid();
            fTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock fileHint = Wui.Wrap(Wui.Text("支持通配符 *，例如 C:\\AA\\*.DAT；不要排除 Windows、Program Files 整个目录。", Wui.SizeTiny, false, Wui.KTextMut));
            Grid.SetColumn(fileHint, 0);
            fTop.Children.Add(fileHint);
            StackPanel fBtns = Wui.HStack();
            fBtns.SetValue(Grid.ColumnProperty, 1);
            WinButton fileClear = Wui.DangerButton("清空");
            fileClear.Padding = new Thickness(12, 4, 12, 5);
            fileClear.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            fileClear.Click += delegate { ClearFileExclusions(); };
            WinButton fileDel = Wui.DangerButton("删除所选");
            fileDel.Padding = new Thickness(12, 4, 12, 5);
            fileDel.Click += delegate
            {
                if (_fileList.SelectedItem == null) return;
                List<string> paths = new List<string>();
                foreach (object o in _fileList.SelectedItems)
                {
                    ListBoxItem it = o as ListBoxItem;
                    if (it != null) paths.Add((string)it.Content);
                }
                if (paths.Count == 0) return;
                if (!Confirm("删除排除", "从排除列表移除 " + paths.Count + " 项：\r\n" +
                    string.Join("\r\n", paths.ToArray()) +
                    "\r\n\r\n移除后该位置会重新受还原保护（重启后生效）。")) return;
                StringBuilder fails = new StringBuilder();
                RunMasked(delegate
                {
                    foreach (string path in paths)
                    {
                        UwfResult r = Uwf.RemoveFileExclusion(path);
                        if (!r.Ok) fails.AppendLine("• " + path + " → " + Wui.Short(r.All, 160));
                    }
                });
                Log.Info("已删除 " + paths.Count + " 条文件排除。");
                ReloadState(false);
                if (fails.Length > 0)
                {
                    Log.Error("删除文件排除部分失败：" + fails);
                    Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
                }
            };
            fBtns.Children.Add(fileClear);
            fBtns.Children.Add(fileDel);
            fTop.Children.Add(fBtns);
            fBody.Children.Add(fTop);

            _fileList = new ListBox();
            _fileList.Height = 230;
            _fileList.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _fileList.Style = (Style)Application.Current.Resources["LogBox"];
            _fileList.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
            _fileList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _fileList.SetResourceReference(Panel.BackgroundProperty, Wui.KCardSub);
            _fileList.SelectionMode = SelectionMode.Extended;
            // 框选 + 右键删除（与机器清单一致的交互习惯）
            RubberSelect.Attach(_fileList,
                delegate { _fileList.SelectedItems.Clear(); },
                delegate(object item)
                {
                    if (!_fileList.SelectedItems.Contains(item)) _fileList.SelectedItems.Add(item);
                });
            _fileList.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e)
            {
                ContextMenu menu = new ContextMenu();
                if (_fileList.SelectedItems.Count > 0)
                {
                    List<string> paths = new List<string>();
                    foreach (object o in _fileList.SelectedItems)
                    {
                        ListBoxItem it = o as ListBoxItem;
                        if (it != null) paths.Add((string)it.Content);
                    }
                    menu.Items.Add(MenuItemOf("删除所选（" + paths.Count + " 项）", delegate
                    {
                        if (!Confirm("删除排除", "从排除列表移除 " + paths.Count + " 项（重启后生效）？")) return;
                        StringBuilder fails = new StringBuilder();
                        RunMasked(delegate
                        {
                            foreach (string path in paths)
                            {
                                UwfResult r = Uwf.RemoveFileExclusion(path);
                                if (!r.Ok) fails.AppendLine("• " + path + " → " + Wui.Short(r.All, 160));
                            }
                        });
                        Log.Info("右键删除 " + paths.Count + " 条文件排除。");
                        ReloadState(false);
                        if (fails.Length > 0) Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
                    }));
                }
                _fileList.ContextMenu = menu;
            };
            fBody.Children.Add(_fileList);

            Grid fInputRow = new Grid();
            fInputRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            fInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBox fileInput = Wui.Input();
            fileInput.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fileInput, 0);
            fileInput.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.Key == Key.Enter)
                {
                    ev.Handled = true;
                    AddFileExclusionInteractive(fileInput.Text);
                }
            };
            fInputRow.Children.Add(fileInput);
            WinButton addDir = Wui.Button("浏览文件夹…");
            addDir.SetValue(Grid.ColumnProperty, 1);
            addDir.Padding = new Thickness(12, 6, 12, 7);
            addDir.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            addDir.Click += delegate
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = "选择要永久保存的文件夹";
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) AddFileExclusionInteractive(dlg.SelectedPath);
            };
            fInputRow.Children.Add(addDir);
            WinButton addFile = Wui.Button("浏览文件…");
            addFile.SetValue(Grid.ColumnProperty, 2);
            addFile.Padding = new Thickness(12, 6, 12, 7);
            addFile.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            addFile.Click += delegate
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择要永久保存的文件";
                if (dlg.ShowDialog(this) == true) AddFileExclusionInteractive(dlg.FileName);
            };
            fInputRow.Children.Add(addFile);
            fBody.Children.Add(fInputRow);
            AddCard(stack, fileCard);

            // 注册表排除
            StackPanel rBody;
            Border regCard = Wui.Card("注册表排除", out rBody, null);
            Grid rTop = new Grid();
            rTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock regHint = Wui.Wrap(Wui.Text("键名以 HKLM\\ 或 HKCU\\ 开头，例如 HKLM\\SOFTWARE\\MyApp。", Wui.SizeTiny, false, Wui.KTextMut));
            Grid.SetColumn(regHint, 0);
            rTop.Children.Add(regHint);
            StackPanel rBtns = Wui.HStack();
            rBtns.SetValue(Grid.ColumnProperty, 1);
            WinButton regClear = Wui.DangerButton("清空");
            regClear.Padding = new Thickness(12, 4, 12, 5);
            regClear.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            regClear.Click += delegate { ClearRegExclusions(); };
            WinButton regDel = Wui.DangerButton("删除所选");
            regDel.Padding = new Thickness(12, 4, 12, 5);
            regDel.Click += delegate
            {
                if (_regList.SelectedItem == null) return;
                List<string> keys = new List<string>();
                foreach (object o in _regList.SelectedItems)
                {
                    ListBoxItem it = o as ListBoxItem;
                    if (it != null) keys.Add((string)it.Content);
                }
                if (keys.Count == 0) return;
                if (!Confirm("删除注册表排除", "移除 " + keys.Count + " 项（重启后生效）：\r\n" + string.Join("\r\n", keys.ToArray()))) return;
                StringBuilder fails = new StringBuilder();
                RunMasked(delegate
                {
                    foreach (string key in keys)
                    {
                        UwfResult r = Uwf.RemoveRegExclusion(key);
                        if (!r.Ok) fails.AppendLine("• " + key + " → " + Wui.Short(r.All, 160));
                    }
                });
                Log.Info("已删除 " + keys.Count + " 条注册表排除。");
                ReloadState(false);
                if (fails.Length > 0)
                {
                    Log.Error("删除注册表排除部分失败：" + fails);
                    Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
                }
            };
            rBtns.Children.Add(regClear);
            rBtns.Children.Add(regDel);
            rTop.Children.Add(rBtns);
            rBody.Children.Add(rTop);

            _regList = new ListBox();
            _regList.Height = 180;
            _regList.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            _regList.Style = (Style)Application.Current.Resources["LogBox"];
            _regList.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
            _regList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _regList.SetResourceReference(Panel.BackgroundProperty, Wui.KCardSub);
            _regList.SelectionMode = SelectionMode.Extended;
            RubberSelect.Attach(_regList,
                delegate { _regList.SelectedItems.Clear(); },
                delegate(object item)
                {
                    if (!_regList.SelectedItems.Contains(item)) _regList.SelectedItems.Add(item);
                });
            _regList.ContextMenuOpening += delegate(object s, ContextMenuEventArgs e)
            {
                ContextMenu menu = new ContextMenu();
                if (_regList.SelectedItems.Count > 0)
                {
                    List<string> keys = new List<string>();
                    foreach (object o in _regList.SelectedItems)
                    {
                        ListBoxItem it = o as ListBoxItem;
                        if (it != null) keys.Add((string)it.Content);
                    }
                    menu.Items.Add(MenuItemOf("删除所选（" + keys.Count + " 项）", delegate
                    {
                        if (!Confirm("删除注册表排除", "移除 " + keys.Count + " 项（重启后生效）？")) return;
                        StringBuilder fails = new StringBuilder();
                        RunMasked(delegate
                        {
                            foreach (string key in keys)
                            {
                                UwfResult r = Uwf.RemoveRegExclusion(key);
                                if (!r.Ok) fails.AppendLine("• " + key + " → " + Wui.Short(r.All, 160));
                            }
                        });
                        Log.Info("右键删除 " + keys.Count + " 条注册表排除。");
                        ReloadState(false);
                        if (fails.Length > 0) Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
                    }));
                }
                _regList.ContextMenu = menu;
            };
            rBody.Children.Add(_regList);

            Grid rInputRow = new Grid();
            rInputRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            rInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _regInput = Wui.Input(@"HKLM\SOFTWARE\");
            _regInput.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_regInput, 0);
            _regInput.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.Key == Key.Enter)
                {
                    ev.Handled = true;
                    AddRegExclusionInteractive(_regInput.Text);
                }
            };
            rInputRow.Children.Add(_regInput);
            WinButton regAdd = Wui.PrimaryButton("添加");
            regAdd.SetValue(Grid.ColumnProperty, 1);
            regAdd.Padding = new Thickness(14, 6, 14, 7);
            regAdd.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            regAdd.Click += delegate { AddRegExclusionInteractive(_regInput.Text); };
            rInputRow.Children.Add(regAdd);
            rBody.Children.Add(rInputRow);
            AddCard(stack, regCard);

            return page;
        }

        /// <summary>添加文件 / 文件夹排除的统一入口：确认后提交（保留原有确认文案）。</summary>
        private void AddFileExclusionInteractive(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!Confirm("添加文件排除",
                "路径：" + path + "\r\n\r\n加入后需要重启一次生效。该位置内的写入会永久保留。")) return;
            RunAction(delegate { return Uwf.AddFileExclusion(path); }, "已添加，请重启一次生效。");
        }

        /// <summary>添加注册表排除的统一入口：校验前缀 → 确认 → 提交（回车和「添加」共用）。</summary>
        private void AddRegExclusionInteractive(string key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0) return;
            if (!key.StartsWith("HKLM\\") && !key.StartsWith("HKCU\\"))
            {
                Wui.Message(this, "提示", "注册表路径请以 HKLM\\ 或 HKCU\\ 开头，例如 HKLM\\SOFTWARE\\MyApp");
                return;
            }
            if (!Confirm("添加注册表排除", "键：" + key + "\r\n\r\n该键下的写入将不再被还原（重启后生效）。")) return;
            RunAction(delegate { return Uwf.AddRegExclusion(key); }, "已添加，重启后生效。");
        }

        /// <summary>一键移除全部文件排除：每条单独执行，失败的逐条记录。</summary>
        private void ClearFileExclusions()
        {
            if (_fileList.Items.Count == 0) { Wui.Message(this, "提示", "文件排除列表已经是空的。"); return; }
            if (!Confirm("清空文件排除",
                "将移除全部 " + _fileList.Items.Count + " 条文件排除，这些位置会重新受还原保护（重启后生效）。\r\n\r\n确定继续？")) return;
            List<string> items = new List<string>();
            foreach (object it in _fileList.Items) items.Add((string)((ListBoxItem)it).Content);
            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                foreach (string s in items)
                {
                    UwfResult r = Uwf.RemoveFileExclusion(s);
                    if (!r.Ok) fails.AppendLine("• " + s + " → " + Wui.Short(r.All, 160));
                }
            });
            Log.Info("已清空文件排除列表（" + items.Count + " 条）。");
            ReloadState(false);
            if (fails.Length > 0)
            {
                Log.Error("清空文件排除部分失败：" + fails);
                Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
            }
        }

        /// <summary>一键移除全部注册表排除：每条单独执行，失败的逐条记录。</summary>
        private void ClearRegExclusions()
        {
            if (_regList.Items.Count == 0) { Wui.Message(this, "提示", "注册表排除列表已经是空的。"); return; }
            if (!Confirm("清空注册表排除",
                "将移除全部 " + _regList.Items.Count + " 条注册表排除，这些键会重新受还原保护（重启后生效）。\r\n\r\n确定继续？")) return;
            List<string> items = new List<string>();
            foreach (object it in _regList.Items) items.Add((string)((ListBoxItem)it).Content);
            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                foreach (string s in items)
                {
                    UwfResult r = Uwf.RemoveRegExclusion(s);
                    if (!r.Ok) fails.AppendLine("• " + s + " → " + Wui.Short(r.All, 160));
                }
            });
            Log.Info("已清空注册表排除列表（" + items.Count + " 条）。");
            ReloadState(false);
            if (fails.Length > 0)
            {
                Log.Error("清空注册表排除部分失败：" + fails);
                Wui.Message(this, "部分失败", "部分排除项没有移除成功：\r\n\r\n" + fails);
            }
        }

        private void UpdateExclusionPage()
        {
            if (_fileList == null) return;
            _fileList.Items.Clear();
            foreach (string s in _state.FileExclusions)
            {
                ListBoxItem it = new ListBoxItem();
                it.Style = (Style)Application.Current.Resources["LbItem"];
                it.Content = s;
                ToolTipService.SetToolTip(it, s);
                _fileList.Items.Add(it);
            }
            _regList.Items.Clear();
            foreach (string s in _state.RegExclusions)
            {
                ListBoxItem it = new ListBoxItem();
                it.Style = (Style)Application.Current.Resources["LbItem"];
                it.Content = s;
                ToolTipService.SetToolTip(it, s);
                _regList.Items.Add(it);
            }
            if (_exSummary != null)
                _exSummary.Text = "文件排除 " + _state.FileExclusions.Count + " 项 · 注册表排除 " + _state.RegExclusions.Count + " 项";
        }

        // ------------------------------------------------------------------ 磁盘与缓存页

        private Grid BuildVolumePage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // 动作栏
            StackPanel bBody;
            Border bar = Wui.Card("", out bBody, Wui.KAccent);
            Grid barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _ovlUsage = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _ovlUsage.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_ovlUsage, 0);
            barGrid.Children.Add(_ovlUsage);
            StackPanel bOps = Wui.HStack();
            bOps.SetValue(Grid.ColumnProperty, 1);
            bOps.VerticalAlignment = VerticalAlignment.Center;
            WinButton rescan = Wui.Button("重新扫描");
            rescan.Padding = new Thickness(14, 6, 14, 7);
            rescan.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            rescan.Click += delegate { ReloadState(true); };
            WinButton apply = Wui.PrimaryButton("应用磁盘保护设置");
            apply.Padding = new Thickness(16, 6, 16, 7);
            apply.Click += delegate { ApplyVolumeChanges(); };
            bOps.Children.Add(rescan);
            bOps.Children.Add(apply);
            barGrid.Children.Add(bOps);
            bBody.Children.Add(barGrid);
            AddCard(stack, bar);

            // 磁盘卷保护
            StackPanel vBody;
            Border volCard = Wui.Card("磁盘卷保护", out vBody, null);
            Grid vHead = new Grid();
            vHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            vHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock volTitle = Wui.Text("卷", Wui.SizeTiny, true, Wui.KTextMut);
            Grid.SetColumn(volTitle, 0);
            vHead.Children.Add(volTitle);
            _volPill = Wui.Pill("", Wui.KTextMut, Wui.KCardSub);
            Grid.SetColumn(_volPill, 1);
            vHead.Children.Add(_volPill);
            vBody.Children.Add(vHead);

            _volRows = new StackPanel();
            _volRows.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            vBody.Children.Add(_volRows);

            _volHint = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _volHint.TextWrapping = TextWrapping.Wrap;
            _volHint.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            vBody.Children.Add(_volHint);

            FrameworkElement empty = Wui.EmptyState("database", "没有读取到磁盘卷信息", "可能是权限不足，或本机尚未启用 UWF");
            empty.Visibility = Visibility.Collapsed;
            vBody.Children.Add(empty);
            _volEmpty = empty;
            AddCard(stack, volCard);

            // 缓存设置
            StackPanel oBody;
            Border ovlCard = Wui.Card("缓存设置", out oBody, null);
            Grid ramRow = OvlRow("内存（RAM）", out _ovlRamSize, out _ovlRamWarn, out _ovlRamCrit);
            oBody.Children.Add(ramRow);
            Grid diskRow = OvlRow("磁盘（DISK）", out _ovlDiskSize, out _ovlDiskWarn, out _ovlDiskCrit);
            diskRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            oBody.Children.Add(diskRow);

            StackPanel oBtns = Wui.HStack();
            oBtns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            WinButton ovlApply = Wui.PrimaryButton("应用缓存设置");
            ovlApply.Padding = new Thickness(14, 6, 14, 7);
            ovlApply.Click += delegate { ApplyOverlay(); };
            WinButton ovlSwitch = Wui.Button("切换生效类型…");
            ovlSwitch.Padding = new Thickness(12, 6, 12, 7);
            ovlSwitch.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            ovlSwitch.Click += delegate { SwitchOverlayType(); };
            oBtns.Children.Add(ovlApply);
            oBtns.Children.Add(ovlSwitch);
            TextBlock sizeHint = Wui.Text("提交当前生效类型；另一套参数一起记住，重启后生效。", Wui.SizeTiny, false, Wui.KTextMut);
            sizeHint.VerticalAlignment = VerticalAlignment.Center;
            sizeHint.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            oBtns.Children.Add(sizeHint);
            oBody.Children.Add(oBtns);
            AddCard(stack, ovlCard);

            // 持久缓存
            StackPanel aBody;
            Border adv = Wui.Card("持久缓存", out aBody, null);
            TextBlock at = Wui.Wrap(Wui.Text("开启后学生写入跨重启保留；公共机房换班前请先清空。", Wui.SizeTiny, false, Wui.KTextMut));
            aBody.Children.Add(at);
            StackPanel aBtns = Wui.HStack();
            aBtns.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton pOn = Wui.Button("开启持久缓存");
            pOn.Padding = new Thickness(12, 6, 12, 7);
            pOn.Click += delegate
            {
                if (!Confirm("开启持久缓存", "开启后学生写入的内容在重启后仍会保留，直到手动清空。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.SetPersistent(true); }, "已开启持久缓存（重启后生效）。");
            };
            WinButton pOff = Wui.Button("关闭持久缓存");
            pOff.Padding = new Thickness(12, 6, 12, 7);
            pOff.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            pOff.Click += delegate
            {
                if (!Confirm("关闭持久缓存", "关闭后，之后的改动会在重启时丢弃（已有缓存内容可能保留到下次清空）。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.SetPersistent(false); }, "已关闭持久缓存。");
            };
            WinButton pClear = Wui.DangerButton("清空持久缓存（换班复位）");
            pClear.Padding = new Thickness(12, 6, 12, 7);
            pClear.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            pClear.Click += delegate
            {
                if (!Confirm("清空持久缓存", "将清空缓存中保留的学生数据，重启后系统恢复到母盘状态。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.ResetPersistent(); }, "已安排清空，重启后生效。");
            };
            aBtns.Children.Add(pOn);
            aBtns.Children.Add(pOff);
            aBtns.Children.Add(pClear);
            aBody.Children.Add(aBtns);
            AddCard(stack, adv);

            return page;
        }

        private Grid OvlRow(string name, out TextBox size, out TextBox warn, out TextBox crit)
        {
            Grid g = new Grid();
            // 平铺列：类型名 | 上限标签 | 输入 | 警告标签 | 输入 | 危险标签 | 输入 | 弹性
            // 八列一个都不能少：少一列会让类型名和「上限」标签挤进同一列叠字
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock nm = Wui.Text(name, Wui.SizeBody, true, Wui.KText);
            nm.VerticalAlignment = VerticalAlignment.Center;
            nm.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(nm, 0);
            g.Children.Add(nm);

            size = NumField(g, 2, "上限");
            warn = NumField(g, 4, "警告");
            crit = NumField(g, 6, "危险");
            return g;
        }

        private TextBox NumField(Grid g, int col, string label)
        {
            TextBlock l = Wui.Text(label, Wui.SizeCap, false, Wui.KTextMut);
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 0, Wui.Space.Xs, 0);
            Grid.SetColumn(l, col - 1);
            g.Children.Add(l);
            TextBox t = Wui.Input();
            t.Width = 80;
            t.Margin = new Thickness(0, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(t, col);
            g.Children.Add(t);
            return t;
        }

        private static int NumVal(TextBox t, int min, int max, int def)
        {
            int v;
            if (!int.TryParse((t.Text ?? "").Trim(), out v)) return def;
            return Math.Min(max, Math.Max(min, v));
        }

        private static void SetNum(TextBox t, int min, int max, int value)
        {
            t.Text = Math.Min(max, Math.Max(min, value)).ToString();
        }

        private void UpdateVolumePage()
        {
            if (_volRows == null) return;
            _volChecks.Clear();
            foreach (VolumeState v in _state.Volumes) _volChecks.Add(v.ProtectedNext);

            _volRows.Children.Clear();
            for (int i = 0; i < _state.Volumes.Count; i++) _volRows.Children.Add(MakeVolumeRow(i));

            UpdateVolumeHint();

            _ovlUsage.Text = "磁盘卷 " + _state.Volumes.Count + " 个 · 缓存 " +
                             (_state.OverlayType == 0 ? "内存 RAM" : (_state.OverlayType == 1 ? "磁盘 DISK" : "未知")) +
                             " · 已用 " + (_state.OverlayUsedMb >= 0 ? _state.OverlayUsedMb + "" : "未知") +
                             " / 剩余 " + (_state.OverlayFreeMb >= 0 ? _state.OverlayFreeMb + "" : "未知") +
                             " / 上限 " + (_state.OverlayMaxMb >= 0 ? _state.OverlayMaxMb + "" : "未知") + " MB";

            // 生效类型的三个框显示机器当前值；另一种类型显示本地记住的配置（两套分别设置、分别记住）
            int active = _state.OverlayType;
            SetNum(_ovlRamSize, 256, 65536, active == 0 && _state.OverlayMaxMb > 0 ? _state.OverlayMaxMb : _settings.RamSizeMb);
            SetNum(_ovlRamWarn, 0, 65536, active == 0 && _state.OverlayWarnMb > 0 ? _state.OverlayWarnMb : _settings.RamWarnMb);
            SetNum(_ovlRamCrit, 0, 65536, active == 0 && _state.OverlayCritMb > 0 ? _state.OverlayCritMb : _settings.RamCritMb);
            SetNum(_ovlDiskSize, 1024, 65536, active == 1 && _state.OverlayMaxMb > 0 ? _state.OverlayMaxMb : _settings.DiskSizeMb);
            SetNum(_ovlDiskWarn, 0, 65536, active == 1 && _state.OverlayWarnMb > 0 ? _state.OverlayWarnMb : _settings.DiskWarnMb);
            SetNum(_ovlDiskCrit, 0, 65536, active == 1 && _state.OverlayCritMb > 0 ? _state.OverlayCritMb : _settings.DiskCritMb);
        }

        /// <summary>生成一行卷：盘符 + 卷标 / 容量 + 保护状态 Pill + 「保护 / 取消保护」按钮。</summary>
        private FrameworkElement MakeVolumeRow(int index)
        {
            VolumeState v = _state.Volumes[index];
            Border row = new Border();
            row.CornerRadius = new CornerRadius(Wui.Radius.Control);
            row.Padding = new Thickness(Wui.Space.Lg, 7, Wui.Space.Lg, 7);
            row.Margin = new Thickness(0, 0, 0, Wui.Space.Sm);
            row.SetResourceReference(Border.BackgroundProperty, Wui.KCardSub);
            row.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            row.BorderThickness = new Thickness(1);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock letter = Wui.Text(v.Letter.Length > 0 ? v.Letter : "(无盘符)", Wui.SizeBody, true, Wui.KText);
            letter.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(letter, 0);
            g.Children.Add(letter);

            string info = v.Label.Length > 0 ? v.Label : v.VolumeName;
            if (info.Length == 0) info = "本地磁盘";
            if (v.CapacityGb > 0) info = info + " · " + Math.Round(v.CapacityGb) + " GB";
            TextBlock infoL = Wui.Text(info, Wui.SizeTiny, false, Wui.KTextMut);
            infoL.VerticalAlignment = VerticalAlignment.Center;
            infoL.Margin = new Thickness(Wui.Space.Lg, 0, Wui.Space.Lg, 0);
            Grid.SetColumn(infoL, 1);
            g.Children.Add(infoL);

            Border pill = Wui.Pill("", Wui.KTextMut, Wui.KCardSub);
            pill.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            Grid.SetColumn(pill, 2);
            g.Children.Add(pill);

            WinButton toggle = Wui.Button("");
            toggle.Padding = new Thickness(12, 4, 12, 5);
            Grid.SetColumn(toggle, 3);
            g.Children.Add(toggle);
            row.Child = g;

            ApplyRowVisual(pill, toggle, index);
            toggle.Click += delegate
            {
                if (index < _volChecks.Count)
                {
                    _volChecks[index] = !_volChecks[index];
                    ApplyRowVisual(pill, toggle, index);
                    UpdateVolumeHint();
                }
            };
            return row;
        }

        /// <summary>按 _volChecks 的状态（重启后的目标）刷新一行的 Pill 和按钮文案。</summary>
        private void ApplyRowVisual(Border pill, WinButton toggle, int index)
        {
            if (index < 0 || index >= _state.Volumes.Count || index >= _volChecks.Count) return;
            VolumeState v = _state.Volumes[index];
            bool next = _volChecks[index];
            string text, fgKey, bgKey;
            if (next != v.ProtectedCurrent)
            {
                text = next ? "重启后保护" : "重启后取消";
                fgKey = Wui.KAmber;
                bgKey = Wui.KAmberSoft;
            }
            else if (v.ProtectedCurrent)
            {
                text = "已保护";
                fgKey = Wui.KGreen;
                bgKey = Wui.KGreenSoft;
            }
            else
            {
                text = "未保护";
                fgKey = Wui.KTextMut;
                bgKey = Wui.KCardSub;
            }
            Wui.PillSet(pill, text, fgKey, bgKey);
            toggle.Content = next ? "取消保护" : "保护";
        }

        private bool HasPendingVolumeChanges()
        {
            if (_volChecks == null) return false;
            for (int i = 0; i < _volChecks.Count && i < _state.Volumes.Count; i++)
            {
                if (_volChecks[i] != _state.Volumes[i].ProtectedNext) return true;
            }
            return false;
        }

        private void UpdateVolumeHint()
        {
            if (_volHint == null || _state == null) return;
            if (HasPendingVolumeChanges())
            {
                _volHint.Text = "有未应用的更改：点右上「应用磁盘保护设置」提交，重启一次后生效。";
                _volHint.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAmber);
                if (_volPill != null)
                    Wui.PillSet(_volPill, "有未应用的更改", Wui.KAmber, Wui.KAmberSoft);
                _volEmpty.Visibility = Visibility.Collapsed;
                _volRows.Visibility = Visibility.Visible;
                _volHint.Visibility = Visibility.Visible;
                return;
            }

            bool noVolume = _state.Volumes.Count == 0;
            _volEmpty.Visibility = noVolume ? Visibility.Visible : Visibility.Collapsed;
            _volRows.Visibility = noVolume ? Visibility.Collapsed : Visibility.Visible;
            _volHint.Visibility = noVolume ? Visibility.Collapsed : Visibility.Visible;
            if (noVolume)
            {
                if (_volPill != null)
                    Wui.PillSet(_volPill, "未启用", Wui.KTextMut, Wui.KCardSub);
                return;
            }
            _volHint.Text = "点行内「保护 / 取消保护」= 重启后是否受保护；系统盘（C:）必须保护，数据盘可留给学生作业。";
            _volHint.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
            if (_volPill != null)
            {
                int prot = 0;
                foreach (VolumeState v in _state.Volumes) { if (v.ProtectedCurrent) prot++; }
                string t = "已保护 " + prot + " / 共 " + _state.Volumes.Count;
                string fgKey = (prot > 0 && prot == _state.Volumes.Count) ? Wui.KGreen : (prot == 0 ? Wui.KTextMut : Wui.KAccent);
                string bgKey = (prot > 0 && prot == _state.Volumes.Count) ? Wui.KGreenSoft : (prot == 0 ? Wui.KCardSub : Wui.KAccentSoft);
                Wui.PillSet(_volPill, t, fgKey, bgKey);
            }
        }

        private void ApplyVolumeChanges()
        {
            List<string> protect = new List<string>();
            List<string> unprotect = new List<string>();
            for (int i = 0; i < _volChecks.Count && i < _state.Volumes.Count; i++)
            {
                bool want = _volChecks[i];
                VolumeState v = _state.Volumes[i];
                if (want == v.ProtectedNext) continue;
                if (want) protect.Add(v.Letter); else unprotect.Add(v.Letter);
            }

            if (protect.Count == 0 && unprotect.Count == 0)
            {
                Wui.Message(this, "无需应用", "磁盘保护设置没有变化。");
                return;
            }
            string sysLetter = SystemVolumeLetter();
            if (!string.IsNullOrEmpty(sysLetter) && unprotect.Contains(sysLetter))
            {
                if (!Confirm("取消 " + sysLetter + " 盘保护",
                    "取消系统盘（" + sysLetter + "）保护后，学生对系统的所有改动都会永久生效，且无法通过重启恢复。\r\n\r\n真的要继续吗？")) return;
            }
            if (!Confirm("应用磁盘保护设置",
                (protect.Count > 0 ? "将保护：" + string.Join(", ", protect.ToArray()) + "\r\n" : "") +
                (unprotect.Count > 0 ? "将取消保护：" + string.Join(", ", unprotect.ToArray()) + "\r\n" : "") +
                "\r\n需要重启一次生效。确定继续？")) return;

            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                foreach (string s in protect) CheckVol("保护 " + s, Uwf.ProtectVolume(s), fails);
                foreach (string s in unprotect) CheckVol("取消保护 " + s, Uwf.UnprotectVolume(s), fails);
            });
            Log.Info("已应用磁盘保护设置：" + (protect.Count > 0 ? "保护 " + string.Join(",", protect.ToArray()) + "；" : "") +
                     (unprotect.Count > 0 ? "取消 " + string.Join(",", unprotect.ToArray()) : ""));
            ReloadState(false);
            UpdateVolumeHint();

            if (fails.Length > 0)
            {
                Wui.Message(this, "提交失败", "磁盘保护设置没有完全成功：\r\n\r\n" + fails +
                    "\r\n可以打开命令提示符（管理员）手工执行，看看系统返回什么：\r\n" +
                    "uwfmgr.exe volume protect C:\r\n\r\n再把报错发给我。");
                return;
            }
            if (protect.Count > 0 || unprotect.Count > 0)
            {
                if (Wui.Confirm(this, "完成", "已提交，重启后生效。\r\n\r\n请用『重启』，不要用关机再开机——Windows 快速启动会跳过配置应用。\r\n\r\n现在重启吗？"))
                {
                    UwfResult r = Uwf.RestartNow();
                    if (!r.Ok)
                        Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + r.All);
                }
            }
        }

        private void CheckVol(string title, UwfResult r, StringBuilder fails)
        {
            if (r.Ok) return;
            fails.AppendLine("• " + title + " → " + (string.IsNullOrEmpty(r.All) ? "失败（无输出）" : r.All) +
                             "（退出码 " + r.ExitCode + " / 0x" + r.ExitCode.ToString("X8") + "）");
        }

        private void RunActionSilent(UwfResult r)
        {
            if (!r.Ok) Log.Error("失败：" + r.Command + " → " + Wui.Short(r.All, 240));
        }

        /// <summary>
        /// 把一段“要跑 uwfmgr 命令”的代码放到后台线程，UI 上给遮罩。
        /// 传进去的代码不要碰控件（读控件请在调用前、刷控件请在调用后）。
        /// </summary>
        private void RunMasked(Action body)
        {
            if (body == null) return;
            WaitWindow busy = ShowWait("正在执行", "正在提交命令到系统，请等待…");
            Exception[] err = new Exception[1];
            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                try { body(); }
                catch (Exception ex) { err[0] = ex; }
            }).ContinueWith(delegate
            {
                Action done = delegate { busy.CloseFromOwner(); };
                if (ui != null) ui.Post(delegate { try { done(); } catch { } }, null);
                else try { done(); } catch { }
            });
            busy.ShowDialog();
            if (err[0] != null)
            {
                Log.Error("执行命令时异常：" + err[0].Message);
                Wui.Message(this, "出错", "执行命令时出错：\r\n\r\n" + err[0].Message);
            }
        }

        /// <summary>校验一整套覆盖层参数：上限不能低于最小值，阈值不能超过上限，严重阈值不能小于警告阈值。</summary>
        private static string ValidateOverlaySet(int size, int warn, int crit, int minSize, string name)
        {
            if (size < minSize)
                return name + "缓存上限至少 " + minSize + " MB" + (minSize >= 1024 ? "——切到磁盘缓存时，UWF 会按这个大小在系统盘上创建缓存文件。" : "。");
            if (warn > size) return name + "的警告阈值不能大于它的缓存上限（" + size + " MB）。";
            if (crit > size) return name + "的严重阈值不能大于它的缓存上限（" + size + " MB）。";
            if (warn > 0 && crit > 0 && crit < warn) return name + "的严重阈值不能小于警告阈值。";
            return null;
        }

        private void ReadOverlayInputs(out int ramSize, out int ramWarn, out int ramCrit,
                                       out int diskSize, out int diskWarn, out int diskCrit)
        {
            ramSize = NumVal(_ovlRamSize, 256, 65536, 4096);
            ramWarn = NumVal(_ovlRamWarn, 0, 65536, 3072);
            ramCrit = NumVal(_ovlRamCrit, 0, 65536, 3840);
            diskSize = NumVal(_ovlDiskSize, 1024, 65536, 8192);
            diskWarn = NumVal(_ovlDiskWarn, 0, 65536, 6144);
            diskCrit = NumVal(_ovlDiskCrit, 0, 65536, 7680);
        }

        /// <summary>把页面上两套参数都写进设置：切到哪种类型，就自动用哪套。</summary>
        private void RememberOverlaySettings(int ramSize, int ramWarn, int ramCrit,
                                             int diskSize, int diskWarn, int diskCrit)
        {
            if (_settings.RamSizeMb == ramSize && _settings.RamWarnMb == ramWarn && _settings.RamCritMb == ramCrit &&
                _settings.DiskSizeMb == diskSize && _settings.DiskWarnMb == diskWarn && _settings.DiskCritMb == diskCrit)
                return;
            _settings.RamSizeMb = ramSize; _settings.RamWarnMb = ramWarn; _settings.RamCritMb = ramCrit;
            _settings.DiskSizeMb = diskSize; _settings.DiskWarnMb = diskWarn; _settings.DiskCritMb = diskCrit;
            SettingsStore.Save(_settings);
        }

        /// <summary>缓存设置提交成功后：若保护未开启则自动启用保护（系统盘没在保护列表时一并加入），然后询问是否重启。</summary>
        private void EnableRestoreAndAskRestart(string doneText)
        {
            bool needEnable = !_state.FilterCurrent;
            bool needProtect = !_state.HasProtectedVolume && !_state.HasProtectedVolumeNext;
            if (needEnable || needProtect)
            {
                StringBuilder fails = new StringBuilder();
                RunMasked(delegate
                {
                    if (needEnable) CheckResult(Uwf.EnableProtection(), fails);
                    if (needProtect) CheckResult(Uwf.ProtectVolume(SystemVolumeLetter()), fails);
                });
                if (fails.Length > 0)
                {
                    Log.Error("缓存设置已提交，但自动启用保护失败：" + fails);
                    ReloadState(false);
                    Wui.Message(this, "部分失败", "缓存设置已提交，但自动打开还原没有成功：\r\n\r\n" + fails +
                        "\r\n请到「本机状态」手动点「启用保护」。");
                    return;
                }
                Log.Info("缓存设置已提交，" + (needEnable ? "已自动启用保护" : "") +
                         (needEnable && needProtect ? "并把系统盘加入保护列表" : (needProtect ? "系统盘已加入保护列表" : "")) + "（重启后生效）。");
                ReloadState(false);
            }
            string stateText = needEnable
                ? "已自动打开还原（启用保护" + (needProtect ? "，并把系统盘加入保护列表" : "") + "），重启一次后生效。"
                : (needProtect ? "系统盘已加入保护列表，重启一次后生效。" : "保护保持开启，重启一次后生效。");
            if (Wui.Confirm(this, "完成", doneText + "\r\n\r\n" + stateText + "\r\n\r\n现在重启吗？"))
            {
                UwfResult r = Uwf.RestartNow();
                if (!r.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + r.All);
            }
        }

        /// <summary>应用：提交“当前生效类型”的那一套参数，另一套一起记住。</summary>
        private void ApplyOverlay()
        {
            int activeType = _state.OverlayType;
            if (activeType != 0 && activeType != 1)
            {
                Wui.Message(this, "当前状态未知", "读不到当前生效的缓存类型（状态刷新可能失败了）。\r\n请先点上方「刷新状态」，再修改缓存设置。");
                return;
            }
            int ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit;
            ReadOverlayInputs(out ramSize, out ramWarn, out ramCrit, out diskSize, out diskWarn, out diskCrit);

            // 两套都校验：就算另一种类型现在没生效，也要保证切过去时是合法值
            string err = ValidateOverlaySet(ramSize, ramWarn, ramCrit, 256, "内存（RAM）");
            if (err != null) { Wui.Message(this, "数值不正确", err); return; }
            err = ValidateOverlaySet(diskSize, diskWarn, diskCrit, 1024, "磁盘（DISK）");
            if (err != null) { Wui.Message(this, "数值不正确", err); return; }

            int aSize = activeType == 0 ? ramSize : diskSize;
            int aWarn = activeType == 0 ? ramWarn : diskWarn;
            int aCrit = activeType == 0 ? ramCrit : diskCrit;
            bool sizeChanged = !(_state.OverlayMaxMb > 0) || aSize != _state.OverlayMaxMb;
            bool warnChanged = !(_state.OverlayWarnMb > 0) || aWarn != _state.OverlayWarnMb;
            bool critChanged = !(_state.OverlayCritMb > 0) || aCrit != _state.OverlayCritMb;

            if (!sizeChanged && !warnChanged && !critChanged)
            {
                // 当前生效类型没变化：另一种类型的参数可能改过，仍然记下来（否则改了白改）
                bool saved = _settings.RamSizeMb != ramSize || _settings.RamWarnMb != ramWarn || _settings.RamCritMb != ramCrit ||
                             _settings.DiskSizeMb != diskSize || _settings.DiskWarnMb != diskWarn || _settings.DiskCritMb != diskCrit;
                RememberOverlaySettings(ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
                if (saved) Log.Info("当前生效类型的缓存设置没有变化；另一套参数已记住（切换生效类型时自动套用）。");
                Wui.Message(this, "无需应用", saved
                    ? "当前生效类型的缓存设置没有变化，不需要提交。\r\n\r\n另一套参数的修改已记住，切换生效类型时会自动套用。"
                    : "当前生效类型的缓存设置没有变化，不需要提交。");
                return;
            }

            if (!Confirm("应用缓存设置",
                "当前生效：" + (activeType == 1 ? "磁盘（DISK）" : "内存（RAM）") + "\r\n" +
                "上限：" + aSize + " MB\r\n警告阈值：" + aWarn + " MB\r\n严重阈值：" + aCrit + " MB\r\n\r\n" +
                "另一种类型的参数会一起记住，切换生效类型时自动套用。\r\n需要重启一次生效。确定继续？")) return;

            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                if (sizeChanged) CheckResult(Uwf.SetOverlaySize(aSize), fails);
                if (warnChanged) CheckResult(Uwf.SetOverlayWarning(aWarn), fails);
                if (critChanged) CheckResult(Uwf.SetOverlayCritical(aCrit), fails);
            });
            RememberOverlaySettings(ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
            ReloadState(false);

            if (fails.Length > 0)
            {
                Log.Error("缓存设置失败：" + fails);
                Wui.Message(this, "部分失败", "有设置没有成功：\r\n\r\n" + fails +
                    "\r\n可以把这条命令复制到管理员命令提示符里执行，看完整报错：\r\n" +
                    "uwfmgr.exe overlay set-size " + aSize);
                return;
            }
            EnableRestoreAndAskRestart("已提交缓存设置。\r\n\r\n生效类型：" + (activeType == 1 ? "磁盘（DISK）" : "内存（RAM）") +
                "，上限 " + aSize + " MB。");
        }

        /// <summary>切换生效类型（内存 RAM ↔ 磁盘 DISK）：切过去的同时套用该类型配置好的一整套参数。</summary>
        private void SwitchOverlayType()
        {
            int activeType = _state.OverlayType;
            if (activeType != 0 && activeType != 1)
            {
                Wui.Message(this, "当前状态未知", "读不到当前生效的缓存类型（状态刷新可能失败了）。\r\n请先点上方「刷新状态」再切换。");
                return;
            }
            int ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit;
            ReadOverlayInputs(out ramSize, out ramWarn, out ramCrit, out diskSize, out diskWarn, out diskCrit);

            int target = PickOverlayType(activeType);
            if (target < 0) return;
            if (target == activeType)
            {
                Wui.Message(this, "无需切换", "这就是当前生效的类型，不用切换。");
                return;
            }

            string tName = target == 0 ? "内存（RAM）" : "磁盘（DISK）";
            int tSize = target == 0 ? ramSize : diskSize;
            int tWarn = target == 0 ? ramWarn : diskWarn;
            int tCrit = target == 0 ? ramCrit : diskCrit;
            string err = ValidateOverlaySet(tSize, tWarn, tCrit, target == 0 ? 256 : 1024, tName);
            if (err != null) { Wui.Message(this, "数值不正确", err); return; }

            // UWF 要求当前会话关闭才能切换覆盖层类型
            if (_state.FilterCurrent)
            {
                if (!Wui.Confirm(this, "需要先关闭保护",
                    "切换生效类型前，UWF 要求当前会话先『关闭保护』。\r\n\r\n现在帮你关闭保护并重启吗？\r\n" +
                    "重启后回到本页，再点一次「切换生效类型…」完成切换。")) return;
                // 重启会丢掉页面输入：先把两套参数记进设置，回来时输入框直接带出这次的值
                RememberOverlaySettings(ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
                RunMasked(delegate { RunActionSilent(Uwf.DisableProtection()); });
                Log.Info("为切换覆盖层生效类型，已排队关闭保护并记住缓存参数，等待重启。");
                ReloadState(false);
                UwfResult rr = Uwf.RestartNow();
                if (!rr.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + rr.All);
                return;
            }

            if (!Confirm("切换生效类型",
                "将生效类型切换为：" + tName + "\r\n" +
                "上限：" + tSize + " MB\r\n警告阈值：" + tWarn + " MB\r\n严重阈值：" + tCrit + " MB\r\n\r\n" +
                "重启后生效，切换后会自动打开还原（启用保护）。确定继续？")) return;

            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                CheckResult(Uwf.SetOverlayType(target == 1), fails);
                CheckResult(Uwf.SetOverlaySize(tSize), fails);
                CheckResult(Uwf.SetOverlayWarning(tWarn), fails);
                CheckResult(Uwf.SetOverlayCritical(tCrit), fails);
            });
            RememberOverlaySettings(ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
            ReloadState(false);

            if (fails.Length > 0)
            {
                Log.Error("切换覆盖层生效类型失败：" + fails);
                Wui.Message(this, "部分失败", "有设置没有成功：\r\n\r\n" + fails +
                    "\r\n提示：从内存缓存切换到磁盘缓存时，系统要求当前会话 UWF 已关闭——可以先“关闭保护”并重启，再回来切换。");
                return;
            }
            EnableRestoreAndAskRestart("已提交切换。\r\n\r\n生效类型：" + tName + "，上限 " + tSize + " MB。");
        }

        /// <summary>
        /// 选择要切换到的缓存类型（OverlaySwitchDialog 的过渡实现，W5 换正式对话框）。
        /// 返回 0=RAM / 1=DISK；取消返回 -1。
        /// </summary>
        private int PickOverlayType(int activeType)
        {
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "切换生效类型", out body, 460, 0, false);
            w.SizeToContent = SizeToContent.Height;
            Wui.Center(w, IsVisible ? this : null);

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            p.Children.Add(Wui.Text("要切换到哪种缓存？重启后生效。", Wui.SizeBody, false, Wui.KText));

            System.Windows.Controls.RadioButton rbRam = Wui.Radio("内存（RAM）：速度快，容量受内存限制");
            rbRam.IsChecked = activeType != 1;
            rbRam.Margin = new Thickness(0, Wui.Space.Lg, 0, Wui.Space.Md);
            p.Children.Add(rbRam);
            System.Windows.Controls.RadioButton rbDisk = Wui.Radio("磁盘（DISK）：容量大，占用系统盘空间");
            rbDisk.IsChecked = activeType == 1;
            p.Children.Add(rbDisk);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            int result = -1;
            WinButton ok = Wui.PrimaryButton("切换");
            ok.Padding = new Thickness(16, 7, 16, 8);
            ok.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            ok.Click += delegate
            {
                result = rbRam.IsChecked == true ? 0 : 1;
                w.Close();
            };
            WinButton cancel = Wui.Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 8);
            cancel.Click += delegate { w.Close(); };
            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            p.Children.Add(btns);
            body.Children.Add(p);
            w.ShowDialog();
            return result;
        }
    }
}
