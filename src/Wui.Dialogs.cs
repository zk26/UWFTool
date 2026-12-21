using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    public partial class Wui
    {
        // ---------------------------------------------------------------- 富文本正文
        /// <summary>解析 **加粗** 标记，返回可换行的 TextBlock（风险提示正文用）。</summary>
        public static TextBlock RichText(string text, double size, string brushKey)
        {
            TextBlock tb = new TextBlock();
            tb.FontSize = size;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.VerticalAlignment = VerticalAlignment.Top;
            tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            if (string.IsNullOrEmpty(text)) return tb;

            int i = 0;
            while (i < text.Length)
            {
                int start = text.IndexOf("**", i, StringComparison.Ordinal);
                if (start < 0)
                {
                    tb.Inlines.Add(new Run(text.Substring(i)));
                    break;
                }
                if (start > i) tb.Inlines.Add(new Run(text.Substring(i, start - i)));
                int end = text.IndexOf("**", start + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    tb.Inlines.Add(new Run(text.Substring(start)));
                    break;
                }
                Run bold = new Run(text.Substring(start + 2, end - start - 2));
                bold.FontWeight = FontWeights.Bold;
                tb.Inlines.Add(bold);
                i = end + 2;
            }
            return tb;
        }

        // ---------------------------------------------------------------- 风险提示框
        /// <summary>
        /// 风险提示：headline 是结论（危险时用红色），body 支持 **加粗**，
        /// ackText 不为空时要求勾选确认。返回 true 表示用户确认继续。
        /// </summary>
        public static bool Warn(Window owner, string title, string headline, string body,
                                string ackText, string okText, bool danger)
        {
            Window w = new Window();
            w.Title = title;
            Center(w, owner);
            Grid frameBody;
            Frame(w, title, out frameBody, 700, 0, false);
            w.SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Space.Xxl, Space.Md, Space.Xxl, Space.Xxl);

            // 头：警示图标 + 结论
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border iconBox = new Border();
            iconBox.Width = 34;
            iconBox.Height = 34;
            iconBox.CornerRadius = new CornerRadius(9);
            iconBox.VerticalAlignment = VerticalAlignment.Top;
            iconBox.SetResourceReference(Border.BackgroundProperty, danger ? KRedSoft : KAmberSoft);
            Path ic = Icon("warn", danger ? KRed : KAmber, 18);
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            ic.VerticalAlignment = VerticalAlignment.Center;
            iconBox.Child = ic;
            head.Children.Add(iconBox);

            TextBlock hl = Text(headline, SizeH2 + 1, true, danger ? KRed : KText);
            hl.TextWrapping = TextWrapping.Wrap;
            hl.VerticalAlignment = VerticalAlignment.Top;
            hl.LineHeight = 22;
            hl.Margin = new Thickness(Space.Md, 5, 0, 0);
            Grid.SetColumn(hl, 1);
            head.Children.Add(hl);
            p.Children.Add(head);

            // 正文
            TextBlock bodyTb = RichText(body, SizeBody, KText);
            bodyTb.LineHeight = 21;
            ScrollViewer sv = new ScrollViewer();
            sv.Content = bodyTb;
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.MaxHeight = 380;
            sv.Margin = new Thickness(0, Space.Lg, 0, 0);
            p.Children.Add(sv);

            CheckBox ack = null;
            if (!string.IsNullOrEmpty(ackText))
            {
                ack = Check(ackText);
                ack.Margin = new Thickness(0, Space.Lg, Space.Xxl, 0);
                ack.VerticalAlignment = VerticalAlignment.Top;
                p.Children.Add(ack);
            }

            bool ok = false;
            StackPanel btns = HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Space.Xl, 0, 0);
            WinButton cancel = Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 7);
            cancel.Click += delegate { w.Close(); };
            WinButton okBtn = danger ? DangerButton(okText) : PrimaryButton(okText);
            okBtn.Padding = new Thickness(16, 7, 16, 7);
            okBtn.Margin = new Thickness(Space.Sm, 0, 0, 0);
            okBtn.Click += delegate
            {
                if (ack != null && ack.IsChecked != true)
                {
                    Message(w, "还需要确认", "请先勾选下面的确认项，再做这个操作。");
                    return;
                }
                ok = true;
                w.Close();
            };
            btns.Children.Add(cancel);
            btns.Children.Add(okBtn);
            p.Children.Add(btns);

            frameBody.Children.Add(p);
            w.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) w.Close();
            };
            w.ShowDialog();
            return ok;
        }

        public static bool Warn(Window owner, string title, string headline, string body, string okText)
        {
            return Warn(owner, title, headline, body, "", okText, true);
        }

        // ---------------------------------------------------------------- 数字输入
        private static TextBox NumBox(int value)
        {
            TextBox t = Input();
            t.Text = value.ToString();
            t.Margin = new Thickness(0, 0, Space.Sm, 0);
            t.Padding = new Thickness(8, 4, 8, 5);
            t.PreviewTextInput += delegate(object s, TextCompositionEventArgs e)
            {
                int dummy;
                e.Handled = !int.TryParse(e.Text, out dummy);
            };
            return t;
        }

        private static int IntOf(TextBox t, int def)
        {
            int v;
            if (t != null && int.TryParse((t.Text ?? "").Trim(), out v)) return v;
            return def;
        }

        private static TextBlock WrapText(string text, double size, string brushKey)
        {
            TextBlock tb = Text(text, size, false, brushKey);
            tb.TextWrapping = TextWrapping.Wrap;
            tb.VerticalAlignment = VerticalAlignment.Top;
            tb.LineHeight = size + 6;
            return tb;
        }

        private static void AddColumns(Grid g, params double[] widths)
        {
            for (int i = 0; i < widths.Length; i++)
            {
                if (widths[i] < 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                else if (widths[i] == 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                else g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
            }
        }

        // ---------------------------------------------------------------- 启用保护 · 设置保护层
        /// <summary>保护层设置结果（ProtectDialog 的 WPF 版返回值）。</summary>
        public class ProtectResult
        {
            public bool WantApplyOverlay;
            public bool WantEnableProtection;
            public bool WantProtectVolume;
            public int ActiveType;      // 0 = 内存 RAM，1 = 磁盘 DISK
            public int RamSizeMb, RamWarnMb, RamCritMb;
            public int DiskSizeMb, DiskWarnMb, DiskCritMb;
        }

        public static bool ProtectSettings(Window owner, UwfState state, AppSettings settings, out ProtectResult result)
        {
            result = null;
            if (state == null) state = new UwfState();
            AppSettings cfg = settings != null ? settings : new AppSettings();
            bool installed = state.Installed;
            bool protectedNow = installed && state.ProtectedNow;
            bool typeKnown = installed && state.OverlayType >= 0 && state.OverlayType < 2;
            bool volMissing = installed && !state.HasProtectedVolume && !state.HasProtectedVolumeNext;

            string title = protectedNow ? "保护层（缓存）设置" : "启用保护 · 设置保护层";
            Window w = new Window();
            w.Title = title;
            Center(w, owner);
            Grid frameBody;
            Frame(w, title, out frameBody, 700, 0, false);
            w.SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Space.Xxl, Space.Md, Space.Xxl, Space.Xxl);

            string current = !installed
                ? "本机没有检测到 UWF 组件，下面的设置无法应用。"
                : "当前状态：" + (state.ProtectedNow ? "保护已开启" : (state.InServicing ? "维修模式" : "保护已关闭")) +
                  "    生效类型：" + (typeKnown ? (state.OverlayType == 0 ? "内存 RAM" : "磁盘 DISK") : "未知") +
                  "    上限：" + (state.OverlayMaxMb > 0 ? state.OverlayMaxMb + " MB" : "未知") +
                  "    已用：" + (state.OverlayUsedMb >= 0 ? state.OverlayUsedMb + " MB" : "未知");
            p.Children.Add(WrapText(current, SizeCap, KTextMut));

            TextBlock desc = WrapText("“保护层”就是 UWF 的缓存：学生写的内容先放在这里，重启时丢弃。上限太小会写满（变慢、报错），" +
                                      "机房建议磁盘缓存 8192 MB 以上。内存与磁盘各自整套设置，互不影响。", SizeCap, KTextMut2);
            desc.Margin = new Thickness(0, Space.Xs, 0, 0);
            p.Children.Add(desc);

            // 生效类型
            TextBlock lt = Text("生效类型", SizeCap, true, KTextMut);
            lt.Margin = new Thickness(0, Space.Lg, 0, Space.Sm);
            p.Children.Add(lt);

            RadioButton ramRadio = Radio("内存（RAM）");
            ramRadio.IsChecked = typeKnown && state.OverlayType == 0;
            ramRadio.Margin = new Thickness(0, 0, Space.Xl, 0);
            RadioButton diskRadio = Radio("磁盘（DISK）");
            diskRadio.IsChecked = !typeKnown || state.OverlayType != 0;

            StackPanel radios = HStack();
            radios.Children.Add(ramRadio);
            radios.Children.Add(diskRadio);
            TextBlock typeHint = Text("切换后重启生效；内存→磁盘需先关闭保护", SizeTiny, false, KTextMut2);
            typeHint.VerticalAlignment = VerticalAlignment.Center;
            typeHint.Margin = new Thickness(Space.Xl, 0, 0, 0);
            radios.Children.Add(typeHint);
            p.Children.Add(radios);

            // 参数表：名称列 + 三列输入
            Grid table = new Grid();
            table.Margin = new Thickness(0, Space.Md, 0, 0);
            AddColumns(table, 104, -1, -1, -1);
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            string[] colHeads = { "上限（MB）", "警告阈值（MB）", "严重阈值（MB）" };
            for (int i = 0; i < colHeads.Length; i++)
            {
                TextBlock h = Text(colHeads[i], SizeTiny, true, KTextMut);
                h.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
                Grid.SetRow(h, 0);
                Grid.SetColumn(h, i + 1);
                table.Children.Add(h);
            }

            int ramSizeV = Clamp(typeKnown && state.OverlayType == 0 && state.OverlayMaxMb > 0 ? state.OverlayMaxMb : cfg.RamSizeMb, 256, 65536);
            int ramWarnV = Clamp(typeKnown && state.OverlayType == 0 && state.OverlayWarnMb > 0 ? state.OverlayWarnMb : cfg.RamWarnMb, 0, 65536);
            int ramCritV = Clamp(typeKnown && state.OverlayType == 0 && state.OverlayCritMb > 0 ? state.OverlayCritMb : cfg.RamCritMb, 0, 65536);
            int diskSizeV = Clamp(typeKnown && state.OverlayType == 1 && state.OverlayMaxMb > 0 ? state.OverlayMaxMb : cfg.DiskSizeMb, 1024, 65536);
            int diskWarnV = Clamp(typeKnown && state.OverlayType == 1 && state.OverlayWarnMb > 0 ? state.OverlayWarnMb : cfg.DiskWarnMb, 0, 65536);
            int diskCritV = Clamp(typeKnown && state.OverlayType == 1 && state.OverlayCritMb > 0 ? state.OverlayCritMb : cfg.DiskCritMb, 0, 65536);

            TextBlock lr = Text("内存（RAM）", SizeBody, false, KText);
            lr.Margin = new Thickness(0, Space.Xs, Space.Sm, Space.Xs);
            Grid.SetRow(lr, 1);
            table.Children.Add(lr);
            TextBox ramSize = NumBox(ramSizeV);
            TextBox ramWarn = NumBox(ramWarnV);
            TextBox ramCrit = NumBox(ramCritV);
            TextBox[] ramRow = { ramSize, ramWarn, ramCrit };
            for (int i = 0; i < ramRow.Length; i++)
            {
                ramRow[i].SetValue(Grid.RowProperty, 1);
                ramRow[i].SetValue(Grid.ColumnProperty, i + 1);
                table.Children.Add(ramRow[i]);
            }

            TextBlock ld = Text("磁盘（DISK）", SizeBody, false, KText);
            ld.Margin = new Thickness(0, Space.Xs, Space.Sm, Space.Xs);
            Grid.SetRow(ld, 2);
            table.Children.Add(ld);
            TextBox diskSize = NumBox(diskSizeV);
            TextBox diskWarn = NumBox(diskWarnV);
            TextBox diskCrit = NumBox(diskCritV);
            TextBox[] diskRow = { diskSize, diskWarn, diskCrit };
            for (int i = 0; i < diskRow.Length; i++)
            {
                diskRow[i].SetValue(Grid.RowProperty, 2);
                diskRow[i].SetValue(Grid.ColumnProperty, i + 1);
                table.Children.Add(diskRow[i]);
            }
            p.Children.Add(table);

            // 过滤器开着但没有磁盘受保护 = 实际上什么都没还原
            CheckBox enable = Check("");
            if (!protectedNow) enable.Content = "应用后启用保护 + 保护系统盘（重启一次生效）";
            else if (volMissing) enable.Content = "把系统盘加入保护列表（当前没有磁盘受保护！）";
            else enable.Content = "保持保护开启（只改缓存设置）";
            enable.IsChecked = true;
            enable.IsEnabled = installed && (!protectedNow || volMissing);
            enable.Margin = new Thickness(0, Space.Lg, 0, 0);
            p.Children.Add(enable);

            TextBlock note = WrapText(
                "说明：① 修改缓存设置需要重启才生效；② 切换生效类型（内存↔磁盘）需要先「关闭保护」并重启一次，" +
                "重启后回来点应用，用的就是你给这种类型配好的一整套；③ 磁盘缓存需要在硬盘上预留同样大小的空间，" +
                "切到磁盘时至少 1024 MB；④ 只开过滤器不加保护列表 = 什么都不会还原，本对话框会一并把系统盘加进去。",
                SizeTiny, KTextMut2);
            note.Margin = new Thickness(0, Space.Md, 0, 0);
            p.Children.Add(note);

            // 按钮：只保存设置（未开启保护时才有） | 应用 | 取消
            StackPanel btns = HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Space.Xl, 0, 0);

            WinButton only = Button("只保存设置");
            only.Padding = new Thickness(14, 7, 14, 7);
            only.Visibility = installed && !protectedNow ? Visibility.Visible : Visibility.Collapsed;
            WinButton apply = PrimaryButton(protectedNow ? "应用缓存设置" : "应用并启用保护");
            apply.Padding = new Thickness(16, 7, 16, 7);
            apply.Margin = new Thickness(Space.Sm, 0, 0, 0);
            WinButton cancel = Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 7);
            cancel.Margin = new Thickness(Space.Sm, 0, 0, 0);

            bool accepted = false;
            ProtectResult chosen = null;   // C#5 匿名方法不能捕获 out 参数，先存局部，结束后回写
            only.Click += delegate
            {
                ProtectResult r = Validate(installed, w, ramRadio, diskRadio, ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
                if (r == null) return;
                r.WantApplyOverlay = true;
                chosen = r;
                accepted = true;
                w.Close();
            };
            apply.Click += delegate
            {
                ProtectResult r = Validate(installed, w, ramRadio, diskRadio, ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit);
                if (r == null) return;
                r.WantApplyOverlay = true;
                r.WantEnableProtection = !protectedNow && enable.IsChecked == true;
                r.WantProtectVolume = enable.IsEnabled && enable.IsChecked == true;
                chosen = r;
                accepted = true;
                w.Close();
            };
            cancel.Click += delegate { w.Close(); };

            btns.Children.Add(only);
            btns.Children.Add(apply);
            btns.Children.Add(cancel);
            p.Children.Add(btns);

            frameBody.Children.Add(p);
            w.ShowDialog();
            if (accepted) result = chosen;
            return accepted;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static ProtectResult Validate(bool installed, Window w, RadioButton ramRadio, RadioButton diskRadio,
                                              TextBox ramSize, TextBox ramWarn, TextBox ramCrit,
                                              TextBox diskSize, TextBox diskWarn, TextBox diskCrit)
        {
            if (!installed)
            {
                Message(w, "无法应用", "本机没有可用的 UWF 组件。");
                return null;
            }
            if (ramRadio.IsChecked != true && diskRadio.IsChecked != true)
            {
                Message(w, "请选择生效类型", "请先选择生效类型（内存 RAM 或磁盘 DISK）。");
                return null;
            }
            int rSize = IntOf(ramSize, -1), rWarn = IntOf(ramWarn, -1), rCrit = IntOf(ramCrit, -1);
            int dSize = IntOf(diskSize, -1), dWarn = IntOf(diskWarn, -1), dCrit = IntOf(diskCrit, -1);
            if (rSize < 256) { Message(w, "数值不合法", "内存（RAM）缓存上限至少 256 MB。"); return null; }
            if (dSize < 1024) { Message(w, "数值不合法", "磁盘（DISK）缓存上限至少 1024 MB——切到磁盘缓存时，UWF 会按这个大小在系统盘上创建缓存文件。"); return null; }
            if (rWarn < 0 || rCrit < 0) { Message(w, "数值不合法", "请填写内存（RAM）的警告阈值和严重阈值（不需要可填 0）。"); return null; }
            if (dWarn < 0 || dCrit < 0) { Message(w, "数值不合法", "请填写磁盘（DISK）的警告阈值和严重阈值（不需要可填 0）。"); return null; }
            if (rWarn > rSize || rCrit > rSize) { Message(w, "数值不合法", "内存（RAM）的阈值不能大于它的缓存上限（" + rSize + " MB）。"); return null; }
            if (dWarn > dSize || dCrit > dSize) { Message(w, "数值不合法", "磁盘（DISK）的阈值不能大于它的缓存上限（" + dSize + " MB）。"); return null; }
            if (rWarn > 0 && rCrit > 0 && rCrit < rWarn) { Message(w, "数值不合法", "内存（RAM）的严重阈值不能小于警告阈值。"); return null; }
            if (dWarn > 0 && dCrit > 0 && dCrit < dWarn) { Message(w, "数值不合法", "磁盘（DISK）的严重阈值不能小于警告阈值。"); return null; }

            ProtectResult r = new ProtectResult();
            r.ActiveType = ramRadio.IsChecked == true ? 0 : 1;
            r.RamSizeMb = rSize; r.RamWarnMb = rWarn; r.RamCritMb = rCrit;
            r.DiskSizeMb = dSize; r.DiskWarnMb = dWarn; r.DiskCritMb = dCrit;
            return r;
        }

        // ---------------------------------------------------------------- 批量设置保护层
        /// <summary>远程批量设置缓存模式（RAM/DISK）与上限 / 警告 / 严重阈值，带常用预设与当前值参考。</summary>
        public static bool OverlayBatch(Window owner, int machineCount, string refName,
                                        int curMax, int curWarn, int curCrit, int curType,
                                        out int sizeMb, out int warnMb, out int critMb,
                                        out int typeMb, out bool disableProtected)
        {
            sizeMb = 0;
            warnMb = 0;
            critMb = 0;
            typeMb = 0;
            disableProtected = true;

            Window w = new Window();
            w.Title = "批量设置保护层（缓存）";
            Center(w, owner);
            Grid frameBody;
            Frame(w, "批量设置保护层（UWF 缓存）", out frameBody, 660, 0, false);
            w.SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Space.Xxl, Space.Md, Space.Xxl, Space.Xxl);

            string cur;
            if (curMax > 0)
            {
                cur = "当前参考（" + refName + "）：" + (curType == 1 ? "磁盘 DISK" : curType == 0 ? "内存 RAM" : "类型未知") +
                      " · 上限 " + curMax + " MB · 警告 " + (curWarn > 0 ? curWarn + " MB" : "未设") +
                      " · 严重 " + (curCrit > 0 ? curCrit + " MB" : "未设");
            }
            else
            {
                cur = "当前参考：未知（先在总览点「刷新全部状态」就能带出参考值）。下面按 4 GB 预设填好，可自行改。";
            }
            p.Children.Add(WrapText(cur + "\r\n将应用到勾选的 " + machineCount + " 台计算机。", SizeCap, KTextMut));

            // 缓存模式（RAM / DISK）：默认跟参考机当前模式一致
            TextBlock lt = Text("缓存模式", SizeCap, true, KTextMut);
            lt.Margin = new Thickness(0, Space.Lg, 0, Space.Sm);
            p.Children.Add(lt);
            RadioButton ramRadio = Radio("内存（RAM）");
            ramRadio.IsChecked = curType != 1;
            ramRadio.Margin = new Thickness(0, 0, Space.Xl, 0);
            RadioButton diskRadio = Radio("磁盘（DISK）");
            diskRadio.IsChecked = curType == 1;
            StackPanel radios = HStack();
            radios.Children.Add(ramRadio);
            radios.Children.Add(diskRadio);
            TextBlock typeHint = Text("切换模式重启生效；受保护的机器要先关闭保护", SizeTiny, false, KTextMut2);
            typeHint.VerticalAlignment = VerticalAlignment.Center;
            typeHint.Margin = new Thickness(Space.Xl, 0, 0, 0);
            radios.Children.Add(typeHint);
            p.Children.Add(radios);

            // 预设：随缓存模式切换——内存按物理内存配（2–16 GB），磁盘可给大（8–50 GB）
            StackPanel presetRow = HStack();
            presetRow.Margin = new Thickness(0, Space.Lg, 0, 0);
            presetRow.Children.Add(Text("常用预设", SizeCap, true, KTextMut));

            int defaultSize = curMax > 0 ? Clamp(curMax, 256, 262144) : 4096;
            TextBox sizeBox = NumBox(defaultSize);
            TextBox warnBox = NumBox(curWarn > 0 ? curWarn : (int)(defaultSize * 0.75));
            TextBox critBox = NumBox(curCrit > 0 ? curCrit : (int)(defaultSize * 0.90));

            Action rebuildPresets = delegate
            {
                bool disk = diskRadio.IsChecked == true;
                string[] names = disk
                    ? new string[] { "8 GB", "16 GB", "20 GB", "25 GB", "30 GB", "50 GB" }
                    : new string[] { "2 GB", "4 GB", "8 GB", "16 GB" };
                int[] sizes = disk
                    ? new int[] { 8192, 16384, 20480, 25600, 30720, 51200 }
                    : new int[] { 2048, 4096, 8192, 16384 };
                for (int i = presetRow.Children.Count - 1; i >= 1; i--) presetRow.Children.RemoveAt(i);
                for (int i = 0; i < names.Length; i++)
                {
                    WinButton b = Button(names[i]);
                    b.Padding = new Thickness(10, 5, 10, 6);
                    b.Margin = new Thickness(Space.Sm, 0, 0, 0);
                    int sz = sizes[i];
                    b.Click += delegate
                    {
                        sizeBox.Text = sz.ToString();
                        warnBox.Text = ((int)(sz * 0.75)).ToString();
                        critBox.Text = ((int)(sz * 0.90)).ToString();
                    };
                    presetRow.Children.Add(b);
                }
            };
            ramRadio.Checked += delegate { rebuildPresets(); };
            ramRadio.Unchecked += delegate { rebuildPresets(); };
            rebuildPresets();
            p.Children.Add(presetRow);

            // 三项输入
            Grid table = new Grid();
            table.Margin = new Thickness(0, Space.Lg, 0, 0);
            AddColumns(table, -1, -1, -1);
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] heads = { "上限（MB）", "警告阈值（MB）", "严重阈值（MB）" };
            TextBox[] boxes = { sizeBox, warnBox, critBox };
            for (int i = 0; i < heads.Length; i++)
            {
                TextBlock h = Text(heads[i], SizeTiny, true, KTextMut);
                h.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
                Grid.SetColumn(h, i);
                table.Children.Add(h);
                boxes[i].SetValue(Grid.RowProperty, 1);
                boxes[i].SetValue(Grid.ColumnProperty, i);
                table.Children.Add(boxes[i]);
            }
            p.Children.Add(table);

            // 保护中的机器切换模式时怎么办
            CheckBox disableChk = Check("受保护机器：先排队关闭保护，重启一次后重跑本操作完成切换");
            disableChk.IsChecked = true;
            disableChk.Margin = new Thickness(0, Space.Lg, 0, 0);
            p.Children.Add(disableChk);

            TextBlock note = WrapText(
                "上限：写入能占用的最大缓存；缓存写满后写入会失败，严重时重启会黑屏。\r\n" +
                "警告 / 严重阈值：占用达到这两个值时事件日志会提醒，方便提前清理。\r\n" +
                "要求：警告 ≤ 上限，严重 ≤ 上限，严重 ≥ 警告。\r\n" +
                "• 不切换模式时只改参数，重启一次生效；机房建议 4–8 GB，内存紧张就用磁盘 DISK 类型并配 4 GB 以上。\r\n" +
                "• 切换模式（内存 ↔ 磁盘）：UWF 要求当前会话已关闭保护才能切换。勾选上面的选项时，受保护的机器会先排队关闭保护，" +
                "重启一次后回来重跑本对话框完成切换，最后再启动保护——前后共两次重启。\r\n" +
                "• 磁盘缓存至少 1024 MB，切换时 UWF 会按这个大小在系统盘上创建缓存文件，硬盘要留出同样大的空间。\r\n" +
                "• 设置完成后会回读每台机器「下次启动」的配置，确认改动真的排队成功（「未生效」的机器会写明原因）。",
                SizeTiny, KTextMut2);
            note.Margin = new Thickness(0, Space.Md, 0, 0);
            p.Children.Add(note);

            bool ok = false;
            int chosenSize = 0, chosenWarn = 0, chosenCrit = 0, chosenType = 0;   // C#5 匿名方法不能捕获 out 参数
            bool chosenDisable = true;
            StackPanel btns = HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Space.Xl, 0, 0);
            WinButton cancel = Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 7);
            cancel.Click += delegate { w.Close(); };
            WinButton okBtn = PrimaryButton("确定设置");
            okBtn.Padding = new Thickness(16, 7, 16, 7);
            okBtn.Margin = new Thickness(Space.Sm, 0, 0, 0);
            okBtn.Click += delegate
            {
                bool disk = diskRadio.IsChecked == true;
                int minSize = disk ? 1024 : 256;
                int size = IntOf(sizeBox, -1), warn = IntOf(warnBox, -1), crit = IntOf(critBox, -1);
                string err = null;
                if (size < minSize) err = "上限不能小于 " + minSize + " MB" + (disk ? "——磁盘缓存会按这个大小在系统盘上创建缓存文件。" : "。");
                else if (warn < 0 || crit < 0) err = "请填写警告阈值和严重阈值（不需要可填 0）。";
                else if (warn > size) err = "警告阈值不能大于上限。";
                else if (crit > size) err = "严重阈值不能大于上限。";
                else if (crit < warn) err = "严重阈值不能小于警告阈值。";
                if (err != null)
                {
                    Message(w, "数值不合法", err);
                    return;
                }
                chosenSize = size;
                chosenWarn = warn;
                chosenCrit = crit;
                chosenType = disk ? 1 : 0;
                chosenDisable = disableChk.IsChecked == true;
                ok = true;
                w.Close();
            };
            btns.Children.Add(cancel);
            btns.Children.Add(okBtn);
            p.Children.Add(btns);

            frameBody.Children.Add(p);
            w.ShowDialog();
            if (ok)
            {
                sizeMb = chosenSize;
                warnMb = chosenWarn;
                critMb = chosenCrit;
                typeMb = chosenType;
                disableProtected = chosenDisable;
            }
            return ok;
        }
    }

    /// <summary>
    /// 等待遮罩（BusyForm 的 WPF 版）：模态、无关闭键，把父窗口的点击全挡住。
    /// 远程操作被连点会在教师端和学生机上堆并发，统一用这个窗口顶住界面。
    /// </summary>
    internal class WaitWindow : Window
    {
        private readonly TextBlock _text;
        private readonly TextBlock _count;
        private readonly ProgressBar _bar;
        private readonly Dispatcher _ui;
        private readonly WinButton _cancel;
        private readonly Action _onCancel;

        private bool _canceled;
        private bool _allowClose;
        private bool _closeRequested;

        // 后台任务可能在 ShowDialog 之前就开始报进度（那时还没 Loaded），先缓存
        private bool _hasPending;
        private int _pendingDone;
        private int _pendingTotal;
        private string _pendingText;

        public WaitWindow(string title, string text, int total, Action onCancel)
        {
            _ui = Dispatcher.CurrentDispatcher;
            _onCancel = onCancel;
            WindowStyle = WindowStyle.None;
            Title = title;

            Grid body;
            Wui.Frame(this, title, out body, 500, 0, false, true, true);
            SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Md, Wui.Space.Xxl, Wui.Space.Xxl);

            _text = Wui.Wrap(Wui.Text(text, Wui.SizeBody, false, Wui.KText));
            _text.VerticalAlignment = VerticalAlignment.Top;
            _text.LineHeight = 20;
            _text.MinHeight = 40;
            p.Children.Add(_text);

            Grid barRow = new Grid();
            barRow.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _bar = new ProgressBar();
            _bar.Style = (Style)Application.Current.Resources["Progress"];
            _bar.Height = 6;
            _bar.Minimum = 0;
            _bar.Maximum = total > 0 ? total : 100;
            _bar.IsIndeterminate = total <= 0;
            _bar.VerticalAlignment = VerticalAlignment.Center;
            barRow.Children.Add(_bar);

            _count = Wui.Text(total > 0 ? "0 / " + total + " 台" : "", Wui.SizeTiny, false, Wui.KTextMut);
            _count.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            _count.MinWidth = 70;
            Grid.SetColumn(_count, 1);
            barRow.Children.Add(_count);
            p.Children.Add(barRow);

            TextBlock tip = Wui.Text("正在执行，请等待；期间无法操作其他功能。", Wui.SizeTiny, false, Wui.KTextMut2);
            tip.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            p.Children.Add(tip);

            if (onCancel != null)
            {
                StackPanel btns = Wui.HStack();
                btns.HorizontalAlignment = HorizontalAlignment.Right;
                btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
                _cancel = Wui.Button("取消");
                _cancel.Padding = new Thickness(16, 6, 16, 7);
                _cancel.Click += delegate
                {
                    _canceled = true;
                    _cancel.IsEnabled = false;
                    _cancel.Content = "正在取消…";
                    _text.Text = "已请求取消，正在结束学生机上已经发出的操作…";
                    try { _onCancel(); } catch { }
                    // 立刻放行界面：后台任务收尾自己继续，别让老师盯着遮罩等它慢慢退
                    CloseFromOwner();
                };
                btns.Children.Add(_cancel);
                p.Children.Add(btns);
            }

            body.Children.Add(p);

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!_allowClose) e.Cancel = true;   // 任务没结束不允许 Alt+F4 / 关闭
            };
            Loaded += delegate
            {
                HideFrameCloseButton(this);
                if (_hasPending)
                {
                    _hasPending = false;
                    Apply(_pendingDone, _pendingTotal, _pendingText);
                }
                if (_closeRequested) Dispatcher.BeginInvoke(new Action(delegate { _allowClose = true; Close(); }));
            };
        }

        public bool Canceled { get { return _canceled; } }

        /// <summary>更新进度；total 小于等于 0 时只刷新说明文字。线程安全。</summary>
        public void SetProgress(int done, int total, string text)
        {
            // 先缓存再统一封送到 UI 线程：IsLoaded 是依赖属性，
            // 后台线程直接访问会抛“调用线程无法访问此对象”，
            // 整个批量任务就被这个异常打断（安装阶段 45 台全失败就是这个原因）。
            _pendingDone = done;
            _pendingTotal = total;
            if (text != null) _pendingText = text;
            _hasPending = true;
            _ui.BeginInvoke(new Action(delegate
            {
                if (!_hasPending) return;
                _hasPending = false;
                Apply(_pendingDone, _pendingTotal, _pendingText);
            }));
        }

        private void Apply(int done, int total, string text)
        {
            if (text != null) _text.Text = text;
            if (total > 0)
            {
                _bar.IsIndeterminate = false;
                _bar.Maximum = total;
                _bar.Value = Math.Max(0, Math.Min(done, total));
                _count.Text = done + " / " + total + " 台";
            }
        }

        /// <summary>任务结束时由调用方关闭；还没真正显示时记下来，等显示后立即关闭。</summary>
        public void CloseFromOwner()
        {
            _allowClose = true;
            if (!IsLoaded)
            {
                _closeRequested = true;
                return;
            }
            _ui.BeginInvoke(new Action(delegate
            {
                try { Close(); } catch { }
            }));
        }

        /// <summary>把 Frame 自带的关闭键藏掉：遮罩不允许中途关掉。</summary>
        private static void HideFrameCloseButton(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(root, i);
                WinButton b = c as WinButton;
                if (b != null && b.Content is System.Windows.Shapes.Path)
                {
                    b.Visibility = Visibility.Collapsed;
                    continue;
                }
                HideFrameCloseButton(c);
            }
        }
    }
}
