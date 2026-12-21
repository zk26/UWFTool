using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinButton = System.Windows.Controls.Button;
using Forms = System.Windows.Forms;

namespace UwfTeacher
{
    // 托盘常驻 + 设置弹窗。
    // 点关闭按钮：默认弹一次询问（最小化到托盘 / 直接退出），设置里可以改成不再询问；
    // 最小化到托盘后窗口隐藏、托盘出图标，双击托盘图标或菜单「打开主窗」随时回来，
    // 后台批量任务不中断。
    public partial class WShell
    {
        private Forms.NotifyIcon _tray;
        private bool _realExit;        // true = 这次关闭就是真退出（不再转托盘）
        private bool _trayTipShown;    // 首次转入托盘时气泡提示一次

        // ---------------------------------------------------------------- 关闭 → 托盘

        private void HideToTray()
        {
            EnsureTray();
            Hide();
            if (!_trayTipShown)
            {
                _trayTipShown = true;
                try { _tray.ShowBalloonTip(2000, "UWFtool", "已最小化到系统托盘，双击托盘图标可重新打开。", Forms.ToolTipIcon.Info); }
                catch { }
            }
            Log.Info("已最小化到系统托盘常驻（后台任务继续）。");
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        private void ExitForReal()
        {
            _realExit = true;
            Close();
        }

        /// <summary>外部要求真退出（自动更新装新包、系统会话结束）：跳过「托盘还是退出」询问，静默关窗。</summary>
        public void PrepareExit()
        {
            _realExit = true;
        }

        private void EnsureTray()
        {
            if (_tray != null) return;
            Forms.NotifyIcon ni = new Forms.NotifyIcon();
            try { ni.Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); }
            catch { }   // 取不到就用系统默认图标，托盘功能不受影响
            ni.Text = "UWFtool v" + ShortVersion;
            ni.Visible = true;
            ni.DoubleClick += delegate { ShowFromTray(); };
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开主窗", null, delegate { ShowFromTray(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitForReal(); });
            ni.ContextMenuStrip = menu;
            _tray = ni;
        }

        private void DisposeTray()
        {
            if (_tray == null) return;
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            _tray = null;
        }

        /// <summary>系统会话要结束（注销 / 关机，含安装包用重启管理器关掉本程序）：
        /// 一律按真退出走，绝不弹「托盘还是退出」询问——在系统关窗流程里弹框会抛异常。</summary>
        private void HookSessionEnding()
        {
            Application.Current.SessionEnding += delegate { _realExit = true; };
        }

        // ---------------------------------------------------------------- 设置页

        private bool _settingsSync;   // 回填控件时不触发保存

        /// <summary>设置页：常规项即时生效并自动保存，没有保存按钮。</summary>
        private Grid BuildSettingsPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 常规卡
            StackPanel gBody;
            Border gCard = Wui.Card("常规", out gBody, null);
            SolidCard(gCard);
            AddCard(stack, gCard);

            // 开机自启动
            Grid autoRow = new Grid();
            autoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            CheckBox auto = Wui.Check("开机自启动");
            auto.IsChecked = AutoStartIsOn();
            auto.Checked += delegate { if (_settingsSync) return; SetAutoStart(true); SaveSettings(); };
            auto.Unchecked += delegate { if (_settingsSync) return; SetAutoStart(false); SaveSettings(); };
            autoRow.Children.Add(auto);
            gBody.Children.Add(autoRow);
            TextBlock autoHint = Wui.Text("当前 Windows 账号登录后自动运行", Wui.SizeTiny, false, Wui.KTextMut2);
            autoHint.Margin = new Thickness(Wui.Space.Xxl + 6, 2, 0, 0);
            gBody.Children.Add(autoHint);

            // 关闭按钮行为
            Grid closeRow = new Grid();
            closeRow.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            closeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            closeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock cl = Wui.Text("点关闭按钮", Wui.SizeBody, false, Wui.KText);
            cl.VerticalAlignment = VerticalAlignment.Center;
            cl.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            closeRow.Children.Add(cl);
            Wui.Dropdown closePick = new Wui.Dropdown();
            closePick.Items = new string[] { "每次询问（最小化到托盘 / 直接退出）", "直接最小化到托盘常驻", "直接退出" };
            _settingsSync = true;
            int ca = _settings.CloseAction;
            closePick.SetIndex(ca >= 0 && ca <= 2 ? ca : 0);
            _settingsSync = false;
            closePick.Width = 300;
            closePick.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(closePick, 1);
            closePick.SelectionChanged += delegate
            {
                if (_settingsSync) return;
                _settings.CloseAction = closePick.SelectedIndex;
                SaveSettings();
            };
            closeRow.Children.Add(closePick);
            gBody.Children.Add(closeRow);
            TextBlock closeHint = Wui.Wrap(Wui.Text(
                "最小化到托盘：窗口关闭、托盘出图标，双击随时打开，后台批量任务不中断。",
                Wui.SizeTiny, false, Wui.KTextMut2));
            closeHint.Margin = new Thickness(Wui.Space.Xxl + 6, 4, 0, 0);
            gBody.Children.Add(closeHint);

            // ---------------- 外观卡
            StackPanel aBody;
            Border aCard = Wui.Card("外观", out aBody, null);
            SolidCard(aCard);
            AddCard(stack, aCard);
            Grid themeRow = new Grid();
            themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            themeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock tl = Wui.Text("界面主题", Wui.SizeBody, false, Wui.KText);
            tl.VerticalAlignment = VerticalAlignment.Center;
            tl.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            themeRow.Children.Add(tl);
            Wui.Dropdown themePick = new Wui.Dropdown();
            themePick.Items = new string[] { "亮色", "暗色" };
            themePick.SetIndex(Wui.Dark ? 1 : 0);
            themePick.Width = 160;
            themePick.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(themePick, 1);
            themePick.SelectionChanged += delegate
            {
                bool dark = themePick.SelectedIndex == 1;
                if (dark == Wui.Dark) return;
                Wui.SetTheme(dark);
                _settings.ThemeDark = dark;
                SaveSettings();
            };
            themeRow.Children.Add(themePick);
            aBody.Children.Add(themeRow);

            // ---------------- 颜色自定义（覆盖主题默认值，即时生效；亮暗切换时自动重放）
            AddColorRow(aBody, "强调色", new string[] { "#5B69E6", "#2E7CE8", "#12B5B0", "#21A366", "#E8842E", "#9457E8", "#D84848" },
                delegate { return _settings.AccentHex; },
                delegate(string hex) { _settings.AccentHex = hex; ApplyAppearance(); });
            AddColorAlphaRow(aBody, "侧栏颜色", new string[] { "#FFFFFF", "#EEF0F3", "#EAF3EC", "#1E222A", "#232A3A" },
                delegate { return _settings.SidebarHex; },
                delegate(string hex) { _settings.SidebarHex = hex; ApplyAppearance(); },
                delegate { return _settings.SidebarOpacity; },
                delegate(int v) { _settings.SidebarOpacity = v; ApplyBarAlphaLive(); }, " %");
            AddColorAlphaRow(aBody, "顶栏颜色", new string[] { "#FFFFFF", "#EEF0F3", "#EAF3EC", "#1E222A", "#232A3A" },
                delegate { return _settings.TopBarHex; },
                delegate(string hex) { _settings.TopBarHex = hex; ApplyAppearance(); },
                delegate { return _settings.TopOpacity; },
                delegate(int v) { _settings.TopOpacity = v; ApplyBarAlphaLive(); }, " %");
            AddColorAlphaRow(aBody, "页面底色", new string[] { "#FFFFFF", "#FAF6F0", "#EEF4FA", "#F3F7EF" },
                delegate { return _settings.BgHex; },
                delegate(string hex) { _settings.BgHex = hex; ApplyAppearance(); },
                delegate { return _settings.CardOpacity; },
                delegate(int v) { _settings.CardOpacity = v; Wui.SetCardAlpha(v); }, " %");
            AddColorRow(aBody, "文字颜色", null,
                delegate { return _settings.TextHex; },
                delegate(string hex) { _settings.TextHex = hex; ApplyAppearance(); });
            AddColorRow(aBody, "侧栏文字", null,
                delegate { return _settings.SideTextHex; },
                delegate(string hex) { _settings.SideTextHex = hex; ApplyAppearance(); });
            TextBlock sizeHint = Wui.Wrap(Wui.Text(
                "各不透明度需有背景图才看得出效果；设置页卡片始终保持实底，透明效果到机房总览等功能页查看。",
                Wui.SizeTiny, false, Wui.KTextMut2));
            sizeHint.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            aBody.Children.Add(sizeHint);

            // 背景图行：选择图片 / 清除 / 不透明度
            Grid bgRow = new Grid();
            bgRow.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock bl = Wui.Text("背景图", Wui.SizeBody, false, Wui.KText);
            bl.VerticalAlignment = VerticalAlignment.Center;
            bl.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            bgRow.Children.Add(bl);
            StackPanel bgOps = new StackPanel();
            bgOps.Orientation = Orientation.Horizontal;
            WinButton pickImg = Wui.Button("选择图片…");
            pickImg.Padding = new Thickness(12, 5, 12, 6);
            pickImg.Click += delegate
            {
                System.Windows.Forms.OpenFileDialog dlg = new System.Windows.Forms.OpenFileDialog();
                dlg.Title = "选择背景图";
                dlg.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp";
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                _settings.BgImage = dlg.FileName;
                ApplyBgImage();
                SaveSettings();
            };
            bgOps.Children.Add(pickImg);
            WinButton clearImg = Wui.Button("清除背景图");
            clearImg.Padding = new Thickness(12, 5, 12, 6);
            clearImg.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            clearImg.Click += delegate
            {
                _settings.BgImage = "";
                ApplyBgImage();
                SaveSettings();
            };
            bgOps.Children.Add(clearImg);
            TextBlock opLabel = Wui.Text("不透明度 " + _settings.BgOpacity + "%", Wui.SizeTiny, false, Wui.KTextMut2);
            opLabel.VerticalAlignment = VerticalAlignment.Center;
            opLabel.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            bgOps.Children.Add(opLabel);
            Slider opSlider = new Slider();
            opSlider.Minimum = 5;
            opSlider.Maximum = 40;
            opSlider.Value = Math.Max(5, Math.Min(40, _settings.BgOpacity));
            opSlider.Width = 120;
            opSlider.IsSnapToTickEnabled = true;
            opSlider.TickFrequency = 1;
            opSlider.VerticalAlignment = VerticalAlignment.Center;
            opSlider.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            opSlider.Focusable = false;
            StyleSlider(opSlider);
            opSlider.ValueChanged += delegate
            {
                _settings.BgOpacity = (int)opSlider.Value;
                opLabel.Text = "不透明度 " + _settings.BgOpacity + "%";
                ApplyBgImage();
            };
            opSlider.MouseLeftButtonUp += delegate { SaveSettings(); };   // 拖完松手落盘
            opSlider.LostFocus += delegate { SaveSettings(); };
            bgOps.Children.Add(opSlider);
            Grid.SetColumn(bgOps, 1);
            bgRow.Children.Add(bgOps);
            aBody.Children.Add(bgRow);
            TextBlock bgHint = Wui.Wrap(Wui.Text(
                "背景图铺在内容区卡片后面；侧栏颜色选深色时建议不透明度调低，文字更清楚。",
                Wui.SizeTiny, false, Wui.KTextMut2));
            bgHint.Margin = new Thickness(0, 4, 0, 0);
            aBody.Children.Add(bgHint);

            // 还原：清掉全部自定义颜色/透明度，回到主题默认
            Grid restoreRow = new Grid();
            restoreRow.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            restoreRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            WinButton restore = Wui.Button("还原默认外观");
            restore.Padding = new Thickness(14, 6, 14, 7);
            restore.HorizontalAlignment = HorizontalAlignment.Right;
            restore.Click += delegate
            {
                bool ok = Wui.ConfirmChoice(this, "还原外观", "要清掉全部自定义颜色和透明度，恢复主题默认吗？",
                    "还原", "取消");
                if (!ok) return;
                _settings.AccentHex = "";
                _settings.SidebarHex = "";
                _settings.TopBarHex = "";
                _settings.BgHex = "";
                _settings.TextHex = "";
                _settings.SideTextHex = "";
                _settings.SidebarOpacity = 100;
                _settings.TopOpacity = 100;
                _settings.CardOpacity = 100;
                _settings.BgOpacity = 12;
                ApplyAppearance();
                ApplyBgImage();
                Log.Info("外观已还原为主题默认");
            };
            Grid.SetColumn(restore, 0);
            restoreRow.Children.Add(restore);
            aBody.Children.Add(restoreRow);

            // ---------------- 操作日志卡
            StackPanel lBody;
            Border lCard = Wui.Card("操作日志", out lBody, null);
            SolidCard(lCard);
            AddCard(stack, lCard);
            Grid logRow = new Grid();
            logRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            logRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock ll = Wui.Text("保留天数", Wui.SizeBody, false, Wui.KText);
            ll.VerticalAlignment = VerticalAlignment.Center;
            ll.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            logRow.Children.Add(ll);
            Wui.Dropdown logPick = new Wui.Dropdown();
            logPick.Items = new string[] { "7 天", "30 天", "90 天", "180 天", "永久保留" };
            _settingsSync = true;
            logPick.SetIndex(Math.Max(0, Math.Min(4, Array.IndexOf(LogKeepDays, _settings.LogDays) < 0 ? 1 : Array.IndexOf(LogKeepDays, _settings.LogDays))));
            _settingsSync = false;
            logPick.Width = 160;
            logPick.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(logPick, 1);
            logPick.SelectionChanged += delegate
            {
                if (_settingsSync) return;
                _settings.LogDays = LogKeepDays[Math.Max(0, Math.Min(LogKeepDays.Length - 1, logPick.SelectedIndex))];
                Log.RetentionDays = _settings.LogDays;
                SaveSettings();
            };
            logRow.Children.Add(logPick);
            lBody.Children.Add(logRow);

            // ---------------- 更新卡
            StackPanel uBody;
            Border uCard = Wui.Card("更新", out uBody, null);
            SolidCard(uCard);
            AddCard(stack, uCard);
            CheckBox upd = Wui.Check("启动时检查新版本");
            upd.IsChecked = !_settings.NoUpdateCheck;
            upd.Checked += delegate { if (_settingsSync) return; _settings.NoUpdateCheck = false; SaveSettings(); };
            upd.Unchecked += delegate { if (_settingsSync) return; _settings.NoUpdateCheck = true; SaveSettings(); };
            uBody.Children.Add(upd);
            Grid updBtnRow = new Grid();
            updBtnRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            updBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            updBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            WinButton checkNow = Wui.Button("立即检查更新");
            checkNow.Padding = new Thickness(14, 6, 14, 7);
            checkNow.HorizontalAlignment = HorizontalAlignment.Left;
            checkNow.Click += delegate { Updater.CheckAndPrompt(this, false); };
            updBtnRow.Children.Add(checkNow);
            TextBlock updHint = Wui.Text("当前版本 v" + ShortVersion, Wui.SizeTiny, false, Wui.KTextMut2);
            updHint.VerticalAlignment = VerticalAlignment.Center;
            updHint.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(updHint, 1);
            updBtnRow.Children.Add(updHint);
            uBody.Children.Add(updBtnRow);

            // ---------------- 存储卡
            StackPanel sBody;
            Border sCard = Wui.Card("存储位置", out sBody, null);
            SolidCard(sCard);
            AddCard(stack, sCard);
            AddDirRow(sBody, "数据目录", Paths.DataDir, "机器清单、账号设置、驱动索引都存在这里（换教师机可整个复制带走）");
            AddDirRow(sBody, "日志目录", Log.Dir, "操作日志按天分文件保存");
            sBody.Children.Add(Wui.Wrap(Wui.Text("设置改动即时生效并自动保存。", Wui.SizeTiny, false, Wui.KTextMut2)));
            return page;
        }

        /// <summary>设置页的卡片强制实底：卡片透明度不该把设置页自己也透花。</summary>
        private static void SolidCard(Border card)
        {
            // 与其他页面统一用白卡（KCard）。之前用 KCardSub 灰底是为了防卡片透明度透花，
            // 但整页只有设置发灰反而突兀——现在设置页同样跟随全局卡片底色
            card.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
        }

        /// <summary>侧栏/顶栏不透明度拖动：有背景图才实时套，否则只存值。</summary>
        private void ApplyBarAlphaLive()
        {
            if (!string.IsNullOrEmpty(_settings.BgImage) && System.IO.File.Exists(_settings.BgImage))
            {
                Wui.SetSidebarAlpha(_settings.SidebarOpacity);
                Wui.SetTopAlpha(_settings.TopOpacity);
            }
            SettingsStore.Save(_settings);
        }

        /// <summary>外观变更统一出口：重放颜色覆盖 → 保存 → 记日志。</summary>
        private void ApplyAppearance()
        {
            Wui.Customize(_settings.AccentHex, _settings.SidebarHex, _settings.BgHex, _settings.TextHex, _settings.TopBarHex, _settings.SideTextHex);
            SettingsStore.Save(_settings);
            Log.Info("外观已更新：强调色=" + OrDefault(_settings.AccentHex) +
                     "，侧栏=" + OrDefault(_settings.SidebarHex) +
                     "，顶栏=" + OrDefault(_settings.TopBarHex) +
                     "，侧栏文字=" + OrDefault(_settings.SideTextHex) +
                     "，底色=" + OrDefault(_settings.BgHex) +
                     "，文字=" + OrDefault(_settings.TextHex));
        }

        private static string OrDefault(string hex)
        {
            return string.IsNullOrEmpty(hex) ? "默认" : hex;
        }

        /// <summary>
        /// 颜色配置行：标签 + 圆形色板（首个为「默认」）+ 自定义…按钮。
        /// presets 为 null 时只给默认 + 自定义。
        /// </summary>
        private static void AddColorRow(StackPanel host, string label, string[] presets, Func<string> current, Action<string> pick)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lb = Wui.Text(label, Wui.SizeBody, false, Wui.KText);
            lb.VerticalAlignment = VerticalAlignment.Center;
            lb.Width = 96;
            lb.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            Grid.SetColumn(lb, 0);
            row.Children.Add(lb);
            StackPanel ops = new StackPanel();
            ops.Orientation = Orientation.Horizontal;
            ops.Children.Add(BuildSwatches(label, presets, current, pick));
            Grid.SetColumn(ops, 1);
            row.Children.Add(ops);
            host.Children.Add(row);
        }

        /// <summary>颜色 + 不透明度横排一行：标签 + 色板 + 自定义 + 透明度滑块。</summary>
        private void AddColorAlphaRow(StackPanel host, string label, string[] presets,
            Func<string> current, Action<string> pick,
            Func<int> currentOp, Action<int> applyOp, string opUnit)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock lb = Wui.Text(label, Wui.SizeBody, false, Wui.KText);
            lb.VerticalAlignment = VerticalAlignment.Center;
            lb.Width = 96;
            lb.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            Grid.SetColumn(lb, 0);
            row.Children.Add(lb);

            StackPanel ops = new StackPanel();
            ops.Orientation = Orientation.Horizontal;
            ops.Children.Add(BuildSwatches(label, presets, current, pick));

            // 透明度滑块紧跟色板
            TextBlock opLb = Wui.Text("不透明度", Wui.SizeTiny, false, Wui.KTextMut);
            opLb.VerticalAlignment = VerticalAlignment.Center;
            opLb.Margin = new Thickness(Wui.Space.Xl, 0, Wui.Space.Sm, 0);
            ops.Children.Add(opLb);
            TextBlock val = Wui.Text(currentOp() + opUnit, Wui.SizeTiny, false, Wui.KTextMut2);
            val.VerticalAlignment = VerticalAlignment.Center;
            val.MinWidth = 44;
            Slider s = new Slider();
            s.Minimum = 30;
            s.Maximum = 100;
            s.Value = Math.Max(30, Math.Min(100, currentOp()));
            s.IsSnapToTickEnabled = true;
            s.TickFrequency = 5;
            s.Width = 150;
            s.VerticalAlignment = VerticalAlignment.Center;
            s.Margin = new Thickness(0, 0, Wui.Space.Sm, 0);
            s.Focusable = false;
            StyleSlider(s);
            s.ValueChanged += delegate
            {
                applyOp((int)s.Value);
                val.Text = s.Value + opUnit;
            };
            s.MouseLeftButtonUp += delegate { SettingsStore.Save(_settings); };
            s.LostFocus += delegate { SettingsStore.Save(_settings); };
            ops.Children.Add(s);
            ops.Children.Add(val);

            Grid.SetColumn(ops, 1);
            row.Children.Add(ops);
            host.Children.Add(row);
        }

        /// <summary>色板组 + 自定义…按钮（颜色行与颜色+透明度行共用）。</summary>
        private static StackPanel BuildSwatches(string label, string[] presets, Func<string> current, Action<string> pick)
        {
            StackPanel ops = new StackPanel();
            ops.Orientation = Orientation.Horizontal;
            // 「默认」色板：主题色/空串，永远第一位
            ops.Children.Add(MakeSwatch(Wui.Brush(label == "强调色" ? Wui.KAccent : (label == "侧栏颜色" ? Wui.KSidebar : (label == "顶栏颜色" ? Wui.KTopBar : (label == "页面底色" ? Wui.KBg : Wui.KText)))), "", current(), pick));
            if (presets != null)
            {
                for (int i = 0; i < presets.Length; i++)
                {
                    string hex = presets[i];
                    ops.Children.Add(MakeSwatch(new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), hex, current(), pick));
                }
            }
            WinButton custom = Wui.Button("自定义…");
            custom.Padding = new Thickness(10, 4, 10, 5);
            custom.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            custom.Click += delegate
            {
                System.Windows.Forms.ColorDialog dlg = new System.Windows.Forms.ColorDialog();
                dlg.FullOpen = true;
                string cur = current();
                if (!string.IsNullOrEmpty(cur))
                {
                    try { dlg.Color = System.Drawing.ColorTranslator.FromHtml(cur); }
                    catch { }
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    pick("#" + dlg.Color.R.ToString("X2") + dlg.Color.G.ToString("X2") + dlg.Color.B.ToString("X2"));
            };
            ops.Children.Add(custom);
            return ops;
        }

        /// <summary>统一滑块外观：4px 圆角轨道 + 14px 圆形拇指，跟随主题色。Track 的部件是 CLR 属性，
        /// FrameworkElementFactory 设不了，这里直接解析 XAML 模板。</summary>
        private static void StyleSlider(Slider s)
        {
            string xaml =
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                   xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                   TargetType='Slider'>
  <Grid Background='Transparent'>
    <Border Height='4' CornerRadius='2' VerticalAlignment='Center' Margin='7,0,7,0'
            Background='{DynamicResource BorderStrong}'/>
    <Track x:Name='PART_Track'>
      <Track.DecreaseRepeatButton>
        <RepeatButton IsTabStop='False' Focusable='False' Command='Slider.DecreaseLarge'>
          <RepeatButton.Template>
            <ControlTemplate TargetType='RepeatButton'>
              <Border Background='Transparent'/>
            </ControlTemplate>
          </RepeatButton.Template>
        </RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton IsTabStop='False' Focusable='False' Command='Slider.IncreaseLarge'>
          <RepeatButton.Template>
            <ControlTemplate TargetType='RepeatButton'>
              <Border Background='Transparent'/>
            </ControlTemplate>
          </RepeatButton.Template>
        </RepeatButton>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb Width='14' Height='14' Focusable='False'>
          <Thumb.Template>
            <ControlTemplate TargetType='Thumb'>
              <Border CornerRadius='7' Background='{DynamicResource Accent}'
                      BorderThickness='2' BorderBrush='{DynamicResource CardSub}'/>
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>";
            s.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>圆形色点：纯圆无按钮外壳，选中加描边，默认项画斜杠表示「跟随主题」。</summary>
        private static Button MakeSwatch(Brush bg, string hex, string currentHex, Action<string> pick)
        {
            bool selected = (string.IsNullOrEmpty(hex) && string.IsNullOrEmpty(currentHex)) ||
                            (!string.IsNullOrEmpty(hex) && hex.Equals(currentHex, StringComparison.OrdinalIgnoreCase));
            Button b = new Button();
            b.Width = 26;
            b.Height = 26;
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Cursor = System.Windows.Input.Cursors.Hand;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory dot = new FrameworkElementFactory(typeof(Border));
            dot.Name = "dot";
            dot.SetValue(FrameworkElement.WidthProperty, 20.0);
            dot.SetValue(FrameworkElement.HeightProperty, 20.0);
            dot.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            dot.SetValue(Border.BackgroundProperty, bg);
            dot.SetValue(Border.BorderThicknessProperty, new Thickness(selected ? 2 : 1));
            dot.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension(selected ? Wui.KAccent : Wui.KBorderStrong));
            dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            dot.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            dot.SetValue(FrameworkElement.RenderTransformProperty, new ScaleTransform(1, 1, 10, 10));
            root.AppendChild(dot);
            // 悬停微放大
            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.RenderTransformProperty, new ScaleTransform(1.18, 1.18, 10, 10), "dot"));
            tpl.Triggers.Add(hover);
            // 默认项：画一条对角斜杠（跟随主题默认）
            if (string.IsNullOrEmpty(hex))
            {
                FrameworkElementFactory slash = new FrameworkElementFactory(typeof(System.Windows.Shapes.Line));
                slash.SetValue(System.Windows.Shapes.Line.X1Property, 5.5);
                slash.SetValue(System.Windows.Shapes.Line.Y1Property, 14.5);
                slash.SetValue(System.Windows.Shapes.Line.X2Property, 14.5);
                slash.SetValue(System.Windows.Shapes.Line.Y2Property, 5.5);
                slash.SetValue(System.Windows.Shapes.Line.StrokeProperty, new DynamicResourceExtension(Wui.KTextMut));
                slash.SetValue(System.Windows.Shapes.Line.StrokeThicknessProperty, 1.6);
                slash.SetValue(System.Windows.Shapes.Line.StrokeStartLineCapProperty, PenLineCap.Round);
                slash.SetValue(System.Windows.Shapes.Line.StrokeEndLineCapProperty, PenLineCap.Round);
                root.AppendChild(slash);
            }
            tpl.VisualTree = root;
            b.Template = tpl;
            b.Click += delegate { pick(hex); };
            return b;
        }

        /// <summary>应用/清除自定义背景图：图片铺在内容区后面，外壳底色转透明让它透出来。</summary>
        public void ApplyBgImage()
        {
            Image img = _bgImg;
            if (img == null) return;
            string path = _settings.BgImage;
            if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
            {
                try
                {
                    System.Windows.Media.Imaging.BitmapImage bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(path, UriKind.Absolute);
                    bi.EndInit();
                    bi.Freeze();
                    img.Source = bi;
                    img.Opacity = Math.Max(5, Math.Min(40, _settings.BgOpacity)) / 100.0;
                    img.Visibility = Visibility.Visible;
                    _shellCard.Background = Brushes.Transparent;
                    Wui.SetCardAlpha(_settings.CardOpacity);
                    Wui.SetSidebarAlpha(_settings.SidebarOpacity);
                    Wui.SetTopAlpha(_settings.TopOpacity);
                    return;
                }
                catch (Exception ex)
                {
                    Log.Warn("背景图加载失败：" + ex.Message);
                    _settings.BgImage = "";
                    SettingsStore.Save(_settings);
                }
            }
            img.Source = null;
            img.Visibility = Visibility.Collapsed;
            _shellCard.SetResourceReference(Border.BackgroundProperty, Wui.KBg);
            Wui.SetCardAlpha(100);   // 无背景图时卡片恢复不透明
            Wui.SetSidebarAlpha(100);
            Wui.SetTopAlpha(100);
        }

        /// <summary>存储位置卡里的一行：目录名 + 路径 + 打开按钮。</summary>
        private static void AddDirRow(StackPanel host, string label, string dir, string hint)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock lb = Wui.Text(label, Wui.SizeBody, false, Wui.KText);
            lb.VerticalAlignment = VerticalAlignment.Center;
            lb.Margin = new Thickness(0, 0, Wui.Space.Xl, 0);
            row.Children.Add(lb);
            StackPanel mid = new StackPanel();
            TextBlock path = Wui.Text(dir, Wui.SizeBody, false, Wui.KTextMut);
            path.TextTrimming = TextTrimming.CharacterEllipsis;
            mid.Children.Add(path);
            TextBlock h = Wui.Text(hint, Wui.SizeTiny, false, Wui.KTextMut2);
            h.Margin = new Thickness(0, 1, 0, 0);
            mid.Children.Add(h);
            Grid.SetColumn(mid, 1);
            row.Children.Add(mid);
            WinButton open = Wui.Button("打开");
            open.Padding = new Thickness(12, 5, 12, 6);
            open.Click += delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); }
                catch (Exception ex) { Log.Warn("打开目录失败：" + ex.Message); }
            };
            Grid.SetColumn(open, 2);
            row.Children.Add(open);
            host.Children.Add(row);
        }

        private void SaveSettings()
        {
            if (!SettingsStore.Save(_settings))
            {
                Log.Error("设置没能写入磁盘：" + Paths.SettingsFile);
                Wui.Message(this, "保存失败", "设置没能写入磁盘（详见操作日志），请重试。");
                return;
            }
            Log.Info("设置已保存：开机自启动=" + (AutoStartIsOn() ? "开" : "关") + "，关闭按钮行为=" + _settings.CloseAction);
        }

        // ---------------------------------------------------------------- 开机自启动（HKCU Run 键）

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "UWFtool";

        private static bool AutoStartIsOn()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath))
                {
                    return k != null && (k.GetValue(RunValueName) as string ?? "").Length > 0;
                }
            }
            catch { return false; }
        }

        private static void SetAutoStart(bool on)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (on) k.SetValue(RunValueName, "\"" + Environment.GetCommandLineArgs()[0] + "\"");
                    else if (k.GetValue(RunValueName) != null) k.DeleteValue(RunValueName);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("开机自启动设置失败：" + ex.Message);
            }
        }
    }
}
