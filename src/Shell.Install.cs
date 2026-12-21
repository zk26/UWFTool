using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>本机安装页（WPF 版）：保护状态横幅 + 安装包 + 安装四步 + 永久目录 + 写盘提交。</summary>
    public partial class WShell
    {
        private enum StepStatus { Pending, Current, Done }

        private class InstallStep : Border
        {
            public TextBlock NumText;
            public Border NumBox;
            public TextBlock Title;
            public TextBlock Desc;
            public WinButton Action;
            public Border Ring;
            private readonly Grid inner;

            public InstallStep(int index, string title, string desc, string buttonText)
            {
                Height = 64;
                Margin = new Thickness(0, 0, 0, Wui.Space.Sm);
                // 软底 Border 化：圆角与外层卡片一致，蓝/绿高亮行不再顶着方角出框
                CornerRadius = new CornerRadius(Wui.Radius.Card);
                Padding = new Thickness(Wui.Space.Md, 4, Wui.Space.Md, 4);
                inner = new Grid();
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Child = inner;

                Ring = new Border();
                Ring.Width = 26;
                Ring.Height = 26;
                Ring.CornerRadius = new CornerRadius(13);
                Ring.HorizontalAlignment = HorizontalAlignment.Center;
                Ring.VerticalAlignment = VerticalAlignment.Center;
                Ring.BorderThickness = new Thickness(1.5);
                Ring.SetResourceReference(Border.BorderBrushProperty, Wui.KBorderStrong);
                NumText = Wui.Text(index.ToString(), Wui.SizeTiny, true, Wui.KTextMut);
                NumText.HorizontalAlignment = HorizontalAlignment.Center;   // 数字必须在圆心
                NumText.VerticalAlignment = VerticalAlignment.Center;
                NumBox = Ring;
                Ring.Child = NumText;
                SetResourceReference(BackgroundProperty, Wui.KCard);
                inner.Children.Add(Ring);
                Grid.SetColumn(Ring, 0);

                StackPanel mid = Wui.VStack();
                mid.VerticalAlignment = VerticalAlignment.Center;
                Title = Wui.Text(title, Wui.SizeBody, true, Wui.KText);
                mid.Children.Add(Title);
                Desc = Wui.Text(desc, Wui.SizeTiny, false, Wui.KTextMut);
                Desc.TextWrapping = TextWrapping.Wrap;
                Desc.Margin = new Thickness(0, 2, 0, 0);
                mid.Children.Add(Desc);
                inner.Children.Add(mid);
                Grid.SetColumn(mid, 1);

                Action = Wui.Button(buttonText);
                Action.Padding = new Thickness(12, 6, 12, 7);
                Action.VerticalAlignment = VerticalAlignment.Center;
                inner.Children.Add(Action);
                Grid.SetColumn(Action, 2);
            }

            public void SetStatus(StepStatus status)
            {
                // Done / Current 用软底 + 深色文字：整行大色块上再叠彩色文字会看不清
                if (status == StepStatus.Done)
                {
                    SetResourceReference(Border.BackgroundProperty, Wui.KGreenSoft);
                    Ring.Child = Wui.Icon("check", Wui.KGreen, 13);
                    Ring.Background = Brushes.Transparent;
                    Ring.SetResourceReference(Border.BorderBrushProperty, Wui.KGreen);
                    Title.SetResourceReference(TextBlock.ForegroundProperty, Wui.KText);
                    Desc.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                }
                else if (status == StepStatus.Current)
                {
                    SetResourceReference(Border.BackgroundProperty, Wui.KAccentSoft);
                    Ring.Child = NumText;
                    NumText.SetResourceReference(TextBlock.ForegroundProperty, Wui.KCard);
                    Ring.Background = Brushes.Transparent;
                    Ring.SetResourceReference(Border.BorderBrushProperty, Wui.KAccent);
                    Ring.SetResourceReference(Panel.BackgroundProperty, Wui.KAccent);
                    Title.SetResourceReference(TextBlock.ForegroundProperty, Wui.KText);
                    Desc.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                }
                else
                {
                    SetResourceReference(Border.BackgroundProperty, Wui.KCard);
                    Ring.Child = NumText;
                    NumText.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                    Ring.Background = Brushes.Transparent;
                    Ring.SetResourceReference(Border.BorderBrushProperty, Wui.KBorderStrong);
                    Ring.SetResourceReference(Panel.BackgroundProperty, Wui.KCard);
                    Title.SetResourceReference(TextBlock.ForegroundProperty, Wui.KText);
                    Desc.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                }
            }
        }

        private TextBlock _bannerTitle;
        private TextBlock _bannerText;
        private WinButton _btnInstall;
        private TextBox _installerPath;
        private TextBlock _cmdPreview;
        private TextBlock _installStatus;
        private InstallStep[] _steps;
        private TextBox _p2Folder;
        private TextBlock _p2FolderHint;
        private TextBox _p2Commit;

        private Grid BuildInstallPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 横幅：左 = 保护状态摘要，右 = 主按钮「开始安装」
            StackPanel bBody;
            Border banner = Wui.Card("", out bBody, Wui.KAccent);
            Grid bannerGrid = new Grid();
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel bLeft = Wui.VStack();
            _bannerTitle = Wui.Text("", Wui.SizeH2, true, Wui.KText);
            bLeft.Children.Add(_bannerTitle);
            _bannerText = Wui.Wrap(Wui.Text("", Wui.SizeCap, false, Wui.KTextMut));
            _bannerText.Margin = new Thickness(0, 3, Wui.Space.Xl, 0);
            bLeft.Children.Add(_bannerText);
            Grid.SetColumn(bLeft, 0);
            bannerGrid.Children.Add(bLeft);
            _btnInstall = Wui.PrimaryButton("开始安装");
            _btnInstall.SetValue(Grid.ColumnProperty, 1);
            _btnInstall.Padding = new Thickness(26, 9, 26, 10);
            _btnInstall.FontSize = Wui.SizeBody;
            _btnInstall.VerticalAlignment = VerticalAlignment.Center;
            _btnInstall.Click += delegate
            {
                string p = (_installerPath.Text ?? "").Trim();
                if (p.Length == 0) DoRunInstaller(); else RunInstallerFile(p);
            };
            bannerGrid.Children.Add(_btnInstall);
            bBody.Children.Add(bannerGrid);
            AddCard(stack, banner);

            // ---------------- 安装包
            StackPanel iBody;
            Border installer = Wui.Card("安装包", out iBody, null);
            Grid iRow = new Grid();
            iRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            iRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _installerPath = Wui.Input();
            _installerPath.FontFamily = Wui.MonoFamily;
            _installerPath.VerticalAlignment = VerticalAlignment.Center;
            _installerPath.TextChanged += delegate { UpdateInstallerPreview(); };
            Grid.SetColumn(_installerPath, 0);
            iRow.Children.Add(_installerPath);
            WinButton browseExe = Wui.Button("浏览…");
            browseExe.SetValue(Grid.ColumnProperty, 1);
            browseExe.Padding = new Thickness(12, 6, 12, 7);
            browseExe.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            browseExe.Click += delegate { DoRunInstaller(); };
            iRow.Children.Add(browseExe);
            iBody.Children.Add(iRow);
            _cmdPreview = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _cmdPreview.FontFamily = Wui.MonoFamily;
            _cmdPreview.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            iBody.Children.Add(_cmdPreview);
            _installStatus = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _installStatus.Margin = new Thickness(0, Wui.Space.Xs, 0, 0);
            iBody.Children.Add(_installStatus);
            AddCard(stack, installer);

            // ---------------- 安装四步
            StackPanel wBody;
            Border wizard = Wui.Card("安装四步", out wBody, null);
            string[] titles = { "关闭保护", "重启计算机", "安装软件", "恢复保护" };
            string[] descs =
            {
                "排队暂停还原，重启后改动直接写盘。",
                "重启后这里会显示『保护已关闭』。",
                "选好安装包，按平时方式装到 C 盘。",
                "装完恢复还原并重启，装的软件保留。"
            };
            string[] buttons = { "关闭保护", "立即重启", "运行安装程序…", "恢复保护并重启" };
            _steps = new InstallStep[4];
            for (int i = 0; i < 4; i++)
            {
                InstallStep row = new InstallStep(i + 1, titles[i], descs[i], buttons[i]);
                _steps[i] = row;
                wBody.Children.Add(row);
            }
            _steps[0].Action.Click += delegate { DoPauseProtection(); };
            _steps[1].Action.Click += delegate
            {
                if (!ConfirmDanger("立即重启", "计算机将立即重启，请先保存正在编辑的文件。")) return;
                RunAction(delegate { return Uwf.RestartNow(); }, "已发送重启命令。");
            };
            _steps[2].Action.Click += delegate { DoRunInstaller(); };
            _steps[3].Action.Click += delegate { DoResumeProtection(); };
            AddCard(stack, wizard);

            // ---------------- 永久保存目录
            StackPanel fBody;
            Border folder = Wui.Card("永久保存目录", out fBody, null);
            TextBlock fl = Wui.Wrap(Wui.Text("加入排除列表后，目录里的写入不会被还原（重启一次生效）。适合作业、教学资源、绿色软件。", Wui.SizeTiny, false, Wui.KTextMut));
            fBody.Children.Add(fl);
            Grid fRow = new Grid();
            fRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _p2Folder = Wui.Input(@"D:\作业");
            _p2Folder.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_p2Folder, 0);
            fRow.Children.Add(_p2Folder);
            WinButton browse = Wui.Button("浏览…");
            browse.SetValue(Grid.ColumnProperty, 1);
            browse.Padding = new Thickness(12, 6, 12, 7);
            browse.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            browse.Click += delegate
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = "选择要永久保存的目录";
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _p2Folder.Text = dlg.SelectedPath;
            };
            fRow.Children.Add(browse);
            WinButton addEx = Wui.PrimaryButton("加入排除列表");
            addEx.SetValue(Grid.ColumnProperty, 2);
            addEx.Padding = new Thickness(14, 6, 14, 7);
            addEx.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            addEx.Click += delegate
            {
                string path = (_p2Folder.Text ?? "").Trim();
                if (path.Length < 3 || path[1] != ':')
                {
                    Wui.Message(this, "路径不正确", "请输入带盘符的完整路径，例如 D:\\作业");
                    return;
                }
                if (!Confirm("加入排除列表", "路径：" + path + "\r\n\r\n加入后需要重启一次才会生效。\r\n" +
                              "该目录内的所有写入都会永久保留，包括学生放进去的文件。")) return;
                RunAction(delegate { return Uwf.AddFileExclusion(path); }, "已加入排除列表，请重启一次生效。");
            };
            fRow.Children.Add(addEx);
            fBody.Children.Add(fRow);
            _p2FolderHint = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            _p2FolderHint.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            fBody.Children.Add(_p2FolderHint);
            AddCard(stack, folder);

            // ---------------- 改动立即写盘
            StackPanel cBody;
            Border commit = Wui.Card("改动立即写盘", out cBody, null);
            TextBlock cl = Wui.Wrap(Wui.Text("把少量已有改动（文件 / 注册表项）立即写入硬盘；装大软件请用「安装四步」。", Wui.SizeTiny, false, Wui.KTextMut));
            cBody.Children.Add(cl);
            Grid cRow = new Grid();
            cRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            cRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _p2Commit = Wui.Input();
            _p2Commit.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_p2Commit, 0);
            cRow.Children.Add(_p2Commit);
            WinButton pickFile = Wui.Button("选择文件…");
            pickFile.SetValue(Grid.ColumnProperty, 1);
            pickFile.Padding = new Thickness(12, 6, 12, 7);
            pickFile.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            pickFile.Click += delegate
            {
                Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = "选择要提交的文件";
                if (dlg.ShowDialog(this) == true) _p2Commit.Text = dlg.FileName;
            };
            cRow.Children.Add(pickFile);
            WinButton pickDir = Wui.Button("选择文件夹…");
            pickDir.SetValue(Grid.ColumnProperty, 2);
            pickDir.Padding = new Thickness(12, 6, 12, 7);
            pickDir.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            pickDir.Click += delegate
            {
                System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog();
                dlg.Description = "选择要提交的文件夹";
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _p2Commit.Text = dlg.SelectedPath;
            };
            cRow.Children.Add(pickDir);
            WinButton doCommit = Wui.PrimaryButton("提交到硬盘");
            doCommit.SetValue(Grid.ColumnProperty, 3);
            doCommit.Padding = new Thickness(14, 6, 14, 7);
            doCommit.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            doCommit.Click += delegate
            {
                string path = (_p2Commit.Text ?? "").Trim();
                if (path.Length < 3) { Wui.Message(this, "提示", "请先选择或填写要提交的文件 / 文件夹路径。"); return; }
                if (path.Length <= 3 && path.EndsWith(":\\", StringComparison.Ordinal))
                {
                    if (!Confirm("提交整个磁盘", "将提交整个 " + path + " 的改动，数据量大时可能非常久。确定继续？")) return;
                }
                if (!Confirm("提交更改", "将把 " + path + " 目前在缓存里的改动写入硬盘。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.CommitFile(path); }, "提交请求已发送。");
            };
            cRow.Children.Add(doCommit);
            cBody.Children.Add(cRow);

            StackPanel regRow = Wui.HStack();
            regRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            TextBlock regLabel = Wui.Text("注册表项：", Wui.SizeTiny, false, Wui.KTextMut);
            regLabel.VerticalAlignment = VerticalAlignment.Center;
            regRow.Children.Add(regLabel);
            TextBox regBox = Wui.Input(@"HKLM\SOFTWARE\");
            regBox.Width = 440;
            regBox.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            regRow.Children.Add(regBox);
            WinButton regCommit = Wui.Button("提交注册表项");
            regCommit.Padding = new Thickness(12, 6, 12, 7);
            regCommit.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            regCommit.Click += delegate
            {
                string key = (regBox.Text ?? "").Trim();
                if (!key.StartsWith("HKLM\\") && !key.StartsWith("HKCU\\"))
                {
                    Wui.Message(this, "提示", "注册表路径请以 HKLM\\ 或 HKCU\\ 开头。");
                    return;
                }
                if (!Confirm("提交注册表", "将把 " + key + " 的当前改动写入硬盘。确定继续？")) return;
                RunAction(delegate { return Uwf.CommitReg(key); }, "注册表提交请求已发送。");
            };
            regRow.Children.Add(regCommit);
            cBody.Children.Add(regRow);
            AddCard(stack, commit);

            UpdateInstallPage();
            return page;
        }

        private void UpdateInstallPage()
        {
            if (_steps == null) return;

            bool installed = _state.Installed;
            bool paused = installed && !_state.FilterCurrent && !_state.FilterNext;       // 保护已关闭（暂停还原中）
            bool pausePending = installed && _state.FilterCurrent && !_state.FilterNext;  // 已排队关闭保护
            bool resumePending = installed && !_state.FilterCurrent && _state.FilterNext; // 已排队恢复保护

            for (int i = 0; i < 4; i++)
            {
                _steps[i].Action.IsEnabled = false;
                _steps[i].SetStatus(StepStatus.Pending);
            }
            if (_btnInstall != null) _btnInstall.IsEnabled = installed;

            if (!installed)
            {
                _bannerTitle.Text = "这台电脑没有启用 UWF";
                _bannerText.Text = "下面的步骤用不上。请先确认系统版本（教育版 / 企业版 / IoT 版）并安装 UWF 组件。";
                _steps[0].SetStatus(StepStatus.Current);
                _p2FolderHint.Text = "UWF 未启用时，所有改动本来就会保留，不需要排除或提交。";
                return;
            }

            if (paused)
            {
                _bannerTitle.Text = "UWF 保护已关闭：现在的所有改动都会永久保存";
                _bannerText.Text = "安装 / 设置完成后，请立刻执行第 4 步『恢复保护并重启』，否则学生使用期间改动不会被还原。";
                _steps[0].SetStatus(StepStatus.Done);
                _steps[1].SetStatus(StepStatus.Done);
                _steps[2].SetStatus(StepStatus.Current);
                _steps[2].Action.IsEnabled = true;
                _steps[3].Action.IsEnabled = true;
                _p2FolderHint.Text = "保护关闭期间添加的排除项也会一并保留。";
            }
            else if (pausePending)
            {
                _bannerTitle.Text = "关闭保护已排队，等待重启";
                _bannerText.Text = "重启后本页会切换成『UWF 保护已关闭』，那时再安装软件。重启前系统仍在还原。";
                _steps[0].SetStatus(StepStatus.Done);
                _steps[1].SetStatus(StepStatus.Current);
                _steps[1].Action.IsEnabled = true;
                _p2FolderHint.Text = "重启之前系统仍在还原，此时安装的软件不会保留。";
            }
            else if (resumePending)
            {
                _bannerTitle.Text = "保护已排队恢复，等待重启";
                _bannerText.Text = "重启后系统恢复还原，本次安装的内容仍然保留。如果没有自动重启，请点第 2 步。";
                _steps[0].SetStatus(StepStatus.Done);
                _steps[1].SetStatus(StepStatus.Done);
                _steps[2].SetStatus(StepStatus.Done);
                _steps[3].SetStatus(StepStatus.Current);
                _steps[1].Action.IsEnabled = true;
                _steps[3].Action.IsEnabled = true;
                _p2FolderHint.Text = "重启后记得确认顶部状态变成『保护已开启』。";
            }
            else
            {
                _bannerTitle.Text = "系统正在保护中：学生的改动会在重启后还原";
                _bannerText.Text = "要装软件或改系统设置，请从第 1 步开始。装完记得执行第 4 步恢复保护。";
                _steps[0].SetStatus(StepStatus.Current);
                _steps[0].Action.IsEnabled = true;
                _p2FolderHint.Text = "当前未添加新排除项。常用建议：把学生作业目录加入排除列表。";
            }
        }

        /// <summary>第 1 步：关闭 UWF 保护（filter disable），也就是“暂停还原”。</summary>
        private void DoPauseProtection()
        {
            if (!_state.Installed) return;
            if (!Confirm("关闭保护（暂停还原）",
                "第 1 步：关闭 UWF 保护。\r\n\r\n此操作在重启后生效：重启后系统暂时不再还原，所有改动都会直接写入硬盘，" +
                "这时才能把软件真正装进去。\r\n\r\n安装完成后必须执行第 4 步恢复保护，否则这台电脑会一直处于不还原状态。\r\n\r\n确定继续？")) return;

            UwfResult r = Uwf.DisableProtection();
            if (!r.Ok)
            {
                Log.Error("关闭保护失败：" + r.All);
                Wui.Message(this, "失败", "关闭保护失败：\r\n\r\n" + (string.IsNullOrEmpty(r.All) ? r.Command : r.All));
                ReloadState(false);
                return;
            }

            Log.Info("已提交关闭保护（暂停还原），等待重启。");
            if (Wui.Confirm(this, "关闭保护",
                "已排队，重启后生效。\r\n\r\n现在立即重启吗？\r\n（重启后回到本工具，状态会显示『UWF 保护已关闭』，那时再安装软件。）"))
            {
                UwfResult rr = Uwf.RestartNow();
                if (!rr.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + rr.All);
            }
            ReloadState(false);
        }

        /// <summary>第 4 步：重新开启 UWF 保护（filter enable）。</summary>
        private void DoResumeProtection()
        {
            if (!_state.Installed) return;
            if (!Confirm("恢复保护",
                "第 4 步：重新开启 UWF 还原。\r\n\r\n重启后系统恢复还原，学生之后的改动会丢失；本次安装的软件会保留。\r\n\r\n确定继续？")) return;

            UwfResult r = Uwf.EnableProtection();
            if (!r.Ok)
            {
                Log.Error("恢复保护失败：" + r.All);
                Wui.Message(this, "失败", "恢复保护失败：\r\n\r\n" + (string.IsNullOrEmpty(r.All) ? r.Command : r.All));
                ReloadState(false);
                return;
            }

            Log.Info("已提交恢复保护，等待重启。");
            if (Wui.Confirm(this, "恢复保护", "已排队，重启后恢复还原。\r\n\r\n现在立即重启吗？"))
            {
                UwfResult rr = Uwf.RestartNow();
                if (!rr.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + rr.All);
            }
            ReloadState(false);
        }

        private void DoRunInstaller()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择要安装的程序";
            dlg.Filter = "安装程序|*.exe;*.msi;*.bat;*.cmd|所有文件|*.*";
            if (dlg.ShowDialog(this) != true) return;
            _installerPath.Text = dlg.FileName;
            UpdateInstallerPreview();
            RunInstallerFile(dlg.FileName);
        }

        /// <summary>启动选定的安装包：msi 自动走 msiexec，其余直接运行；仍在保护中时先提醒。</summary>
        private void RunInstallerFile(string file)
        {
            file = (file ?? "").Trim();
            if (file.Length == 0)
            {
                Wui.Message(this, "提示", "请先选择安装包（exe / msi）。");
                return;
            }
            if (_state.ProtectedNow)
            {
                if (!Confirm("当前仍在还原状态",
                    "系统现在还在保护中，直接安装的软件重启后会消失。\r\n\r\n仍然要运行吗？（建议先完成第 1、2 步）")) return;
            }

            Log.Info("开始运行安装程序：" + file);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    psi.FileName = "msiexec.exe";
                    psi.Arguments = "/i \"" + file + "\"";
                }
                else
                {
                    psi.FileName = file;
                    psi.WorkingDirectory = System.IO.Path.GetDirectoryName(file);
                }
                psi.UseShellExecute = true;
                using (Process.Start(psi)) { }
                _installStatus.Text = "已启动：" + file;
                Wui.Message(this, "安装进行中",
                    "安装程序已启动，请按平时的方式完成安装。\r\n\r\n" +
                    "安装结束后回到本页，执行第 4 步『恢复保护并重启』。\r\n" +
                    "别忘了：这一步不做，这台电脑会一直不还原。");
            }
            catch (Exception ex)
            {
                Log.Error("运行安装程序失败：" + ex.Message);
                _installStatus.Text = "启动失败：" + ex.Message;
                Wui.Message(this, "错误", "无法启动安装程序：\r\n" + ex.Message);
            }
            ReloadState(false);
        }

        /// <summary>安装包输入框下方的一行命令预览。</summary>
        private void UpdateInstallerPreview()
        {
            if (_cmdPreview == null) return;
            string p = (_installerPath != null ? (_installerPath.Text ?? "") : "").Trim();
            if (p.Length == 0) { _cmdPreview.Text = "将要执行：（先选择 exe / msi 安装包）"; return; }
            if (p.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                _cmdPreview.Text = "将要执行：msiexec.exe /i \"" + p + "\"";
            else
                _cmdPreview.Text = "将要执行：" + p;
        }
    }
}
