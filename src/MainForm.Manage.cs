using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace UwfTeacher
{
    public partial class MainForm
    {
        private ListBox _fileList;
        private ListBox _regList;
        private TextBox _regInput;
        private CheckedListBox _volList;
        private NumericUpDown _ovlRamSize;
        private NumericUpDown _ovlRamWarn;
        private NumericUpDown _ovlRamCrit;
        private NumericUpDown _ovlDiskSize;
        private NumericUpDown _ovlDiskWarn;
        private NumericUpDown _ovlDiskCrit;
        private Label _ovlUsage;
        private Label _volHint;
        private UiEmptyState _volEmpty;
        private Label _exSummary;
        private Pill _volPill;
        private FlowLayoutPanel _volRows;

        // ------------------------------------------------------------------ page 3

        private Panel BuildExclusionPage()
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.BackColor = Ui.Bg;

            FlowLayoutPanel stack = Ui.Stack();
            page.Controls.Add(stack);

            // ---------------- 动作栏 ----------------
            Card bar = new Card("", 76, Ui.Accent);
            _exSummary = Ui.L("", Ui.F12B, Ui.TextColor);
            _exSummary.Location = new Point(0, 0);
            bar.Body.Controls.Add(_exSummary);
            Label barHint = Ui.Wrap("排除项的添加 / 移除都要重启一次才生效。", Ui.F85, Ui.Muted);
            barHint.Location = new Point(0, 26);
            barHint.Size = new Size(700, 16);
            bar.Body.Controls.Add(barHint);

            Button addFolder = Ui.B("添加文件夹…", true);
            addFolder.Width = 140;
            addFolder.Height = 36;
            addFolder.Location = new Point(bar.Body.ClientSize.Width - 144, 3);
            addFolder.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addFolder.Click += delegate
            {
                FolderBrowserDialog dlg = new FolderBrowserDialog();
                dlg.Description = "选择要永久保存的文件夹";
                if (dlg.ShowDialog(this) == DialogResult.OK) AddFileExclusionInteractive(dlg.SelectedPath);
            };
            bar.Body.Controls.Add(addFolder);

            Button refreshEx = Ui.B("刷新");
            refreshEx.Width = 84;
            refreshEx.Height = 36;
            refreshEx.Location = new Point(bar.Body.ClientSize.Width - 144 - 8 - 84, 3);
            refreshEx.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            refreshEx.Click += delegate { ReloadState(true); };
            bar.Body.Controls.Add(refreshEx);
            stack.Controls.Add(bar);

            // ---------------- 文件 / 文件夹排除 ----------------
            Card fileCard = new Card("文件 / 文件夹排除", 372);
            int bw = fileCard.Body.ClientSize.Width;

            Button fileDel = Ui.Danger("删除所选");
            fileDel.Width = 96;
            fileDel.Height = 30;
            fileDel.Location = new Point(bw - 96, 0);
            fileDel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            fileDel.Click += delegate
            {
                if (_fileList.SelectedItem == null) return;
                string path = Convert.ToString(_fileList.SelectedItem);
                if (!Confirm("删除排除", "从排除列表移除：\r\n" + path + "\r\n\r\n移除后该位置会重新受还原保护（重启后生效）。")) return;
                RunAction(delegate { return Uwf.RemoveFileExclusion(path); }, "已移除，重启后生效。");
            };
            fileCard.Body.Controls.Add(fileDel);

            Button fileClear = Ui.Danger("清空");
            fileClear.Width = 76;
            fileClear.Height = 30;
            fileClear.Location = new Point(bw - 96 - 8 - 76, 0);
            fileClear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            fileClear.Click += delegate { ClearFileExclusions(); };
            fileCard.Body.Controls.Add(fileClear);

            Label fileHint = Ui.Wrap("支持通配符 *，例如 C:\\AA\\*.DAT；不要排除 Windows、Program Files 整个目录。", Ui.F85, Ui.Muted);
            fileHint.Location = new Point(0, 8);
            fileHint.Size = new Size(bw - 190, 16);
            fileCard.Body.Controls.Add(fileHint);

            _fileList = new ListBox();
            _fileList.Location = new Point(0, 36);
            _fileList.Size = new Size(bw, 230);
            _fileList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _fileList.Font = Ui.F9;
            _fileList.IntegralHeight = false;
            _fileList.HorizontalScrollbar = true;
            _fileList.BorderStyle = BorderStyle.FixedSingle;
            _fileList.DrawMode = DrawMode.OwnerDrawFixed;
            _fileList.ItemHeight = 30;
            _fileList.DrawItem += delegate(object s, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= _fileList.Items.Count) return;
                Graphics g = e.Graphics;
                bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using (SolidBrush b = new SolidBrush(sel ? Ui.GridSel : Ui.CardBg)) g.FillRectangle(b, e.Bounds);
                string text = Convert.ToString(_fileList.Items[e.Index]);
                TextRenderer.DrawText(g, text, Ui.F9,
                    new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height),
                    Ui.TextColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            fileCard.Body.Controls.Add(_fileList);

            TextBox fileInput = new TextBox();
            Ui.StyleInput(fileInput);
            fileInput.Location = new Point(0, 272);
            fileInput.Width = bw - 118 - 8 - 96 - 8;
            fileInput.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            fileInput.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.KeyCode == Keys.Enter)
                {
                    ev.SuppressKeyPress = true;
                    AddFileExclusionInteractive(fileInput.Text);
                }
            };
            fileCard.Body.Controls.Add(fileInput);

            Button addDir = Ui.B("浏览文件夹…");
            addDir.Width = 118;
            addDir.Height = 32;
            addDir.Location = new Point(fileInput.Width + 8, 271);
            addDir.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addDir.Click += delegate
            {
                FolderBrowserDialog dlg = new FolderBrowserDialog();
                dlg.Description = "选择要永久保存的文件夹";
                if (dlg.ShowDialog(this) == DialogResult.OK) AddFileExclusionInteractive(dlg.SelectedPath);
            };
            fileCard.Body.Controls.Add(addDir);

            Button addFile = Ui.B("浏览文件…");
            addFile.Width = 96;
            addFile.Height = 32;
            addFile.Location = new Point(bw - 96, 271);
            addFile.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addFile.Click += delegate
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "选择要永久保存的文件";
                if (dlg.ShowDialog(this) == DialogResult.OK) AddFileExclusionInteractive(dlg.FileName);
            };
            fileCard.Body.Controls.Add(addFile);
            stack.Controls.Add(fileCard);

            // ---------------- 注册表排除 ----------------
            Card regCard = new Card("注册表排除", 322);
            int rw = regCard.Body.ClientSize.Width;

            Button regDel = Ui.Danger("删除所选");
            regDel.Width = 96;
            regDel.Height = 30;
            regDel.Location = new Point(rw - 96, 0);
            regDel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            regDel.Click += delegate
            {
                if (_regList.SelectedItem == null) return;
                string key = Convert.ToString(_regList.SelectedItem);
                if (!Confirm("删除注册表排除", "移除：" + key)) return;
                RunAction(delegate { return Uwf.RemoveRegExclusion(key); }, "已移除，重启后生效。");
            };
            regCard.Body.Controls.Add(regDel);

            Button regClear = Ui.Danger("清空");
            regClear.Width = 76;
            regClear.Height = 30;
            regClear.Location = new Point(rw - 96 - 8 - 76, 0);
            regClear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            regClear.Click += delegate { ClearRegExclusions(); };
            regCard.Body.Controls.Add(regClear);

            Label regHint = Ui.Wrap("键名以 HKLM\\ 或 HKCU\\ 开头，例如 HKLM\\SOFTWARE\\MyApp。", Ui.F85, Ui.Muted);
            regHint.Location = new Point(0, 8);
            regHint.Size = new Size(rw - 190, 16);
            regCard.Body.Controls.Add(regHint);

            _regList = new ListBox();
            _regList.Location = new Point(0, 36);
            _regList.Size = new Size(rw, 180);
            _regList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _regList.Font = Ui.F9;
            _regList.IntegralHeight = false;
            _regList.HorizontalScrollbar = true;
            _regList.BorderStyle = BorderStyle.FixedSingle;
            _regList.DrawMode = DrawMode.OwnerDrawFixed;
            _regList.ItemHeight = 30;
            _regList.DrawItem += delegate(object s, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= _regList.Items.Count) return;
                Graphics g = e.Graphics;
                bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using (SolidBrush b = new SolidBrush(sel ? Ui.GridSel : Ui.CardBg)) g.FillRectangle(b, e.Bounds);
                string text = Convert.ToString(_regList.Items[e.Index]);
                TextRenderer.DrawText(g, text, Ui.F9,
                    new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height),
                    Ui.TextColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            regCard.Body.Controls.Add(_regList);

            _regInput = new TextBox();
            Ui.StyleInput(_regInput);
            _regInput.Text = @"HKLM\SOFTWARE\";
            _regInput.Location = new Point(0, 222);
            _regInput.Width = rw - 96 - 8;
            _regInput.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _regInput.KeyDown += delegate(object s, KeyEventArgs ev)
            {
                if (ev.KeyCode == Keys.Enter)
                {
                    ev.SuppressKeyPress = true;
                    AddRegExclusionInteractive(_regInput.Text);
                }
            };
            regCard.Body.Controls.Add(_regInput);

            Button regAdd = Ui.B("添加", true);
            regAdd.Width = 96;
            regAdd.Height = 32;
            regAdd.Location = new Point(rw - 96, 221);
            regAdd.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            regAdd.Click += delegate { AddRegExclusionInteractive(_regInput.Text); };
            regCard.Body.Controls.Add(regAdd);
            stack.Controls.Add(regCard);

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
                MessageBox.Show(this, "注册表路径请以 HKLM\\ 或 HKCU\\ 开头，例如 HKLM\\SOFTWARE\\MyApp");
                return;
            }
            if (!Confirm("添加注册表排除", "键：" + key + "\r\n\r\n该键下的写入将不再被还原（重启后生效）。")) return;
            RunAction(delegate { return Uwf.AddRegExclusion(key); }, "已添加，重启后生效。");
        }

        /// <summary>一键移除全部文件排除：每条单独执行，失败的逐条记录。</summary>
        private void ClearFileExclusions()
        {
            if (_fileList.Items.Count == 0) { MessageBox.Show(this, "文件排除列表已经是空的。"); return; }
            if (!Confirm("清空文件排除",
                "将移除全部 " + _fileList.Items.Count + " 条文件排除，这些位置会重新受还原保护（重启后生效）。\r\n\r\n确定继续？")) return;
            List<string> items = new List<string>();
            foreach (object it in _fileList.Items) items.Add(Convert.ToString(it));
            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                foreach (string s in items)
                {
                    UwfResult r = Uwf.RemoveFileExclusion(s);
                    if (!r.Ok) fails.AppendLine("• " + s + " → " + Ui.Short(r.All, 160));
                }
            });
            Log.Info("已清空文件排除列表（" + items.Count + " 条）。");
            ReloadState(false);
            if (fails.Length > 0)
            {
                Log.Error("清空文件排除部分失败：" + fails);
                MessageBox.Show(this, "部分排除项没有移除成功：\r\n\r\n" + fails, "部分失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>一键移除全部注册表排除：每条单独执行，失败的逐条记录。</summary>
        private void ClearRegExclusions()
        {
            if (_regList.Items.Count == 0) { MessageBox.Show(this, "注册表排除列表已经是空的。"); return; }
            if (!Confirm("清空注册表排除",
                "将移除全部 " + _regList.Items.Count + " 条注册表排除，这些键会重新受还原保护（重启后生效）。\r\n\r\n确定继续？")) return;
            List<string> items = new List<string>();
            foreach (object it in _regList.Items) items.Add(Convert.ToString(it));
            StringBuilder fails = new StringBuilder();
            RunMasked(delegate
            {
                foreach (string s in items)
                {
                    UwfResult r = Uwf.RemoveRegExclusion(s);
                    if (!r.Ok) fails.AppendLine("• " + s + " → " + Ui.Short(r.All, 160));
                }
            });
            Log.Info("已清空注册表排除列表（" + items.Count + " 条）。");
            ReloadState(false);
            if (fails.Length > 0)
            {
                Log.Error("清空注册表排除部分失败：" + fails);
                MessageBox.Show(this, "部分排除项没有移除成功：\r\n\r\n" + fails, "部分失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void UpdateExclusionPage()
        {
            if (_fileList == null) return;
            _fileList.BeginUpdate();
            _fileList.Items.Clear();
            foreach (string s in _state.FileExclusions) _fileList.Items.Add(s);
            _fileList.EndUpdate();

            _regList.BeginUpdate();
            _regList.Items.Clear();
            foreach (string s in _state.RegExclusions) _regList.Items.Add(s);
            _regList.EndUpdate();

            if (_exSummary != null)
                _exSummary.Text = "文件排除 " + _state.FileExclusions.Count + " 项 · 注册表排除 " + _state.RegExclusions.Count + " 项";
        }

        // ------------------------------------------------------------------ page 4

        private Panel BuildVolumePage()
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.BackColor = Ui.Bg;

            FlowLayoutPanel stack = Ui.Stack();
            page.Controls.Add(stack);

            // ---------------- 动作栏：左 = 卷数量 + 缓存占用摘要，右 = 主操作 ----------------
            Card bar = new Card("", 76, Ui.Accent);
            _ovlUsage = Ui.L("", Ui.F9, Ui.Muted);
            _ovlUsage.Location = new Point(0, 12);
            bar.Body.Controls.Add(_ovlUsage);

            Button apply = Ui.B("应用磁盘保护设置", true);
            apply.Width = 170;
            apply.Height = 36;
            apply.Location = new Point(bar.Body.ClientSize.Width - 174, 3);
            apply.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            apply.Click += delegate { ApplyVolumeChanges(); };
            bar.Body.Controls.Add(apply);

            Button rescan = Ui.B("重新扫描");
            rescan.Width = 96;
            rescan.Height = 32;
            rescan.Location = new Point(bar.Body.ClientSize.Width - 174 - 8 - 96, 5);
            rescan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            rescan.Click += delegate { ReloadState(true); };
            bar.Body.Controls.Add(rescan);
            stack.Controls.Add(bar);

            // ---------------- 磁盘卷：每行 = 盘符 + 保护状态 Pill + 操作按钮 ----------------
            Card volCard = new Card("磁盘卷保护", 240);
            _volPill = new Pill("");
            _volPill.Location = new Point(0, 2);
            volCard.Body.Controls.Add(_volPill);

            _volRows = new FlowLayoutPanel();
            _volRows.FlowDirection = FlowDirection.TopDown;
            _volRows.WrapContents = false;
            _volRows.Location = new Point(0, 34);
            _volRows.Size = new Size(volCard.Body.ClientSize.Width, 196);
            _volRows.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _volRows.AutoScroll = true;
            _volRows.BackColor = Ui.CardBg;
            _volRows.Resize += delegate { SyncVolumeRowWidths(); };
            volCard.Body.Controls.Add(_volRows);

            _volHint = Ui.Wrap("", Ui.F85, Ui.Muted);
            _volHint.Location = new Point(0, volCard.Body.ClientSize.Height - 22);
            _volHint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            volCard.Body.Controls.Add(_volHint);

            // 无卷信息时的空状态（skill R4 推广）：图标 + 主副文字居中，替代一行灰字
            _volEmpty = new UiEmptyState(UiIcon.Database, "没有读取到磁盘卷信息",
                                         "可能是权限不足，或本机尚未启用 UWF");
            _volEmpty.Size = volCard.Body.ClientSize;
            _volEmpty.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _volEmpty.Visible = false;
            volCard.Body.Controls.Add(_volEmpty);
            _volEmpty.BringToFront();

            // _volList 仍是唯一数据源（保护勾选状态），保持原有读写逻辑不变；界面改用自绘行展示
            _volList = new CheckedListBox();
            _volList.Visible = false;
            _volList.Size = new Size(10, 10);
            _volList.Font = Ui.F9;
            _volList.CheckOnClick = true;
            _volList.ItemCheck += delegate
            {
                if (!IsHandleCreated || IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { UpdateVolumeHint(); }); }
                catch (InvalidOperationException) { }
            };
            _volList.IntegralHeight = false;
            volCard.Body.Controls.Add(_volList);
            stack.Controls.Add(volCard);

            // ---------------- 缓存设置：每种类型三项一行，一个主按钮提交 ----------------
            Card ovlCard = new Card("缓存设置", 196);

            Label ramName = Ui.L("内存（RAM）", Ui.F9B, Ui.TextColor);
            ramName.Location = new Point(0, 10);
            ovlCard.Body.Controls.Add(ramName);
            Label ramCap = Ui.L("上限", Ui.F85, Ui.Muted);
            ramCap.Location = new Point(100, 12);
            ovlCard.Body.Controls.Add(ramCap);
            _ovlRamSize = MakeNum(256, 65536, 512);
            _ovlRamSize.Value = 4096;
            _ovlRamSize.Width = 130;
            _ovlRamSize.Location = new Point(138, 6);
            ovlCard.Body.Controls.Add(_ovlRamSize);
            Label ramWarn = Ui.L("警告", Ui.F85, Ui.Muted);
            ramWarn.Location = new Point(276, 12);
            ovlCard.Body.Controls.Add(ramWarn);
            _ovlRamWarn = MakeNum(0, 65536, 256);
            _ovlRamWarn.Value = 3072;
            _ovlRamWarn.Width = 130;
            _ovlRamWarn.Location = new Point(314, 6);
            ovlCard.Body.Controls.Add(_ovlRamWarn);
            Label ramCrit = Ui.L("危险", Ui.F85, Ui.Muted);
            ramCrit.Location = new Point(452, 12);
            ovlCard.Body.Controls.Add(ramCrit);
            _ovlRamCrit = MakeNum(0, 65536, 256);
            _ovlRamCrit.Value = 3840;
            _ovlRamCrit.Width = 130;
            _ovlRamCrit.Location = new Point(490, 6);
            ovlCard.Body.Controls.Add(_ovlRamCrit);

            Label diskName = Ui.L("磁盘（DISK）", Ui.F9B, Ui.TextColor);
            diskName.Location = new Point(0, 56);
            ovlCard.Body.Controls.Add(diskName);
            Label diskCap = Ui.L("上限", Ui.F85, Ui.Muted);
            diskCap.Location = new Point(100, 58);
            ovlCard.Body.Controls.Add(diskCap);
            _ovlDiskSize = MakeNum(1024, 65536, 512);
            _ovlDiskSize.Value = 8192;
            _ovlDiskSize.Width = 130;
            _ovlDiskSize.Location = new Point(138, 52);
            ovlCard.Body.Controls.Add(_ovlDiskSize);
            Label diskWarn = Ui.L("警告", Ui.F85, Ui.Muted);
            diskWarn.Location = new Point(276, 58);
            ovlCard.Body.Controls.Add(diskWarn);
            _ovlDiskWarn = MakeNum(0, 65536, 256);
            _ovlDiskWarn.Value = 6144;
            _ovlDiskWarn.Width = 130;
            _ovlDiskWarn.Location = new Point(314, 52);
            ovlCard.Body.Controls.Add(_ovlDiskWarn);
            Label diskCrit = Ui.L("危险", Ui.F85, Ui.Muted);
            diskCrit.Location = new Point(452, 58);
            ovlCard.Body.Controls.Add(diskCrit);
            _ovlDiskCrit = MakeNum(0, 65536, 256);
            _ovlDiskCrit.Value = 7680;
            _ovlDiskCrit.Width = 130;
            _ovlDiskCrit.Location = new Point(490, 52);
            ovlCard.Body.Controls.Add(_ovlDiskCrit);

            Button ovlApply = Ui.B("应用缓存设置", true);
            ovlApply.Width = 150;
            ovlApply.Height = 36;
            ovlApply.Location = new Point(0, 98);
            ovlApply.Click += delegate { ApplyOverlay(); };
            ovlCard.Body.Controls.Add(ovlApply);

            Button ovlSwitch = Ui.B("切换生效类型…");
            ovlSwitch.Width = 140;
            ovlSwitch.Height = 32;
            ovlSwitch.Location = new Point(158, 100);
            ovlSwitch.Click += delegate { SwitchOverlayType(); };
            ovlCard.Body.Controls.Add(ovlSwitch);

            Label sizeHint = Ui.L("提交当前生效类型；另一套参数一起记住，重启后生效。", Ui.F85, Ui.Muted);
            sizeHint.Location = new Point(310, 108);
            ovlCard.Body.Controls.Add(sizeHint);
            stack.Controls.Add(ovlCard);

            // ---------------- 持久缓存 ----------------
            Card adv = new Card("持久缓存", 124);
            Label at = Ui.Wrap("开启后学生写入跨重启保留；公共机房换班前请先清空。", Ui.F85, Ui.Muted);
            at.Location = new Point(0, 0);
            at.Size = new Size(900, 16);
            adv.Body.Controls.Add(at);

            Button pOn = Ui.B("开启持久缓存");
            pOn.Width = 130;
            pOn.Height = 32;
            pOn.Location = new Point(0, 24);
            pOn.Click += delegate
            {
                if (!Confirm("开启持久缓存", "开启后学生写入的内容在重启后仍会保留，直到手动清空。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.SetPersistent(true); }, "已开启持久缓存（重启后生效）。");
            };
            Button pOff = Ui.B("关闭持久缓存");
            pOff.Width = 130;
            pOff.Height = 32;
            pOff.Location = new Point(138, 24);
            pOff.Click += delegate
            {
                if (!Confirm("关闭持久缓存", "关闭后，之后的改动会在重启时丢弃（已有缓存内容可能保留到下次清空）。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.SetPersistent(false); }, "已关闭持久缓存。");
            };
            Button pClear = Ui.Danger("清空持久缓存（换班复位）");
            pClear.Width = 210;
            pClear.Height = 32;
            pClear.Location = new Point(276, 24);
            pClear.Click += delegate
            {
                if (!Confirm("清空持久缓存", "将清空缓存中保留的学生数据，重启后系统恢复到母盘状态。\r\n\r\n确定继续？")) return;
                RunAction(delegate { return Uwf.ResetPersistent(); }, "已安排清空，重启后生效。");
            };
            adv.Body.Controls.Add(pOn);
            adv.Body.Controls.Add(pOff);
            adv.Body.Controls.Add(pClear);
            stack.Controls.Add(adv);

            return page;
        }

        private NumericUpDown MakeNum(int min, int max, int step)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Increment = step;
            n.Font = Ui.F9;
            n.Width = 140;
            n.ThousandsSeparator = false;
            return n;
        }

        private void UpdateVolumePage()
        {
            if (_volList == null) return;
            _volList.BeginUpdate();
            _volList.Items.Clear();
            foreach (VolumeState v in _state.Volumes)
            {
                string pending = v.ProtectedCurrent == v.ProtectedNext
                    ? ""
                    : (v.ProtectedNext ? "   ⚠ 已排队：重启一次后开始保护" : "   ⚠ 已排队：重启一次后取消保护");
                string text = (v.Letter.Length > 0 ? v.Letter : "(无盘符)") +
                              (v.Label.Length > 0 ? "  " + v.Label : "") +
                              (v.CapacityGb > 0 ? "   " + Math.Round(v.CapacityGb) + " GB" : "") +
                              (v.ProtectedCurrent ? "   当前：已保护" : "   当前：未保护") + pending;
                _volList.Items.Add(text, v.ProtectedNext);
            }
            _volList.EndUpdate();

            // 行视图：盘符 + 保护状态 Pill + 操作按钮（数据仍以 _volList 为准）
            if (_volRows != null)
            {
                while (_volRows.Controls.Count > 0)
                {
                    Control c = _volRows.Controls[0];
                    _volRows.Controls.Remove(c);
                    c.Dispose();
                }
                for (int i = 0; i < _state.Volumes.Count; i++)
                {
                    _volRows.Controls.Add(MakeVolumeRow(i));
                }
                SyncVolumeRowWidths();
            }

            UpdateVolumeHint();

            _ovlUsage.Text = "磁盘卷 " + _state.Volumes.Count + " 个 · 缓存 " +
                             (_state.OverlayType == 0 ? "内存 RAM" : (_state.OverlayType == 1 ? "磁盘 DISK" : "未知")) +
                             " · 已用 " + (_state.OverlayUsedMb >= 0 ? _state.OverlayUsedMb + "" : "未知") +
                             " / 剩余 " + (_state.OverlayFreeMb >= 0 ? _state.OverlayFreeMb + "" : "未知") +
                             " / 上限 " + (_state.OverlayMaxMb >= 0 ? _state.OverlayMaxMb + "" : "未知") + " MB";

            // 生效类型的三个框显示机器当前值；另一种类型显示本地记住的配置（两套分别设置、分别记住）
            int active = _state.OverlayType;
            _ovlRamSize.Value = ClampNum(active == 0 && _state.OverlayMaxMb > 0 ? _state.OverlayMaxMb : _settings.RamSizeMb, _ovlRamSize);
            _ovlRamWarn.Value = ClampNum(active == 0 && _state.OverlayWarnMb > 0 ? _state.OverlayWarnMb : _settings.RamWarnMb, _ovlRamWarn);
            _ovlRamCrit.Value = ClampNum(active == 0 && _state.OverlayCritMb > 0 ? _state.OverlayCritMb : _settings.RamCritMb, _ovlRamCrit);
            _ovlDiskSize.Value = ClampNum(active == 1 && _state.OverlayMaxMb > 0 ? _state.OverlayMaxMb : _settings.DiskSizeMb, _ovlDiskSize);
            _ovlDiskWarn.Value = ClampNum(active == 1 && _state.OverlayWarnMb > 0 ? _state.OverlayWarnMb : _settings.DiskWarnMb, _ovlDiskWarn);
            _ovlDiskCrit.Value = ClampNum(active == 1 && _state.OverlayCritMb > 0 ? _state.OverlayCritMb : _settings.DiskCritMb, _ovlDiskCrit);
        }

        /// <summary>把卷行宽度同步成行容器宽度（加行后和容器变化时都要调用）。</summary>
        private void SyncVolumeRowWidths()
        {
            if (_volRows == null) return;
            int w = _volRows.ClientSize.Width - 2;
            if (_volRows.VerticalScroll.Visible) w -= SystemInformation.VerticalScrollBarWidth;
            if (w < 320) w = 320;
            foreach (Control c in _volRows.Controls) c.Width = w;
        }

        /// <summary>生成一行卷：盘符 + 卷标 / 容量 + 保护状态 Pill + 「保护 / 取消保护」按钮。</summary>
        private Panel MakeVolumeRow(int index)
        {
            VolumeState v = _state.Volumes[index];
            RoundedPanel row = new RoundedPanel();
            row.Fill = Ui.SoftGray;
            row.BorderColor = Ui.Border;
            row.Height = 42;
            row.Margin = new Padding(0, 0, 0, 8);

            Label letter = Ui.L(v.Letter.Length > 0 ? v.Letter : "(无盘符)", Ui.F10B, Ui.TextColor);
            letter.Location = new Point(14, 11);
            row.Controls.Add(letter);

            string info = v.Label.Length > 0 ? v.Label : v.VolumeName;
            if (info.Length == 0) info = "本地磁盘";
            if (v.CapacityGb > 0) info = info + " · " + Math.Round(v.CapacityGb) + " GB";
            Label infoL = Ui.L(info, Ui.F9, Ui.Muted);
            infoL.Location = new Point(84, 13);
            row.Controls.Add(infoL);

            Pill pill = new Pill("");
            Button toggle = Ui.B("");
            toggle.Width = 96;
            toggle.Height = 30;
            row.Controls.Add(pill);
            row.Controls.Add(toggle);
            ApplyRowVisual(pill, toggle, index);

            toggle.Click += delegate
            {
                if (index < _volList.Items.Count)
                {
                    bool want = !_volList.GetItemChecked(index);
                    _volList.SetItemChecked(index, want);
                    ApplyRowVisual(pill, toggle, index);
                }
            };
            row.Resize += delegate
            {
                toggle.Location = new Point(row.ClientSize.Width - 96 - 14, 6);
                pill.Location = new Point(toggle.Left - pill.Width - 10, 8);
            };
            return row;
        }

        /// <summary>按 _volList 的勾选状态（重启后的目标）刷新一行的 Pill 和按钮文案。</summary>
        private void ApplyRowVisual(Pill pill, Button toggle, int index)
        {
            if (index < 0 || index >= _state.Volumes.Count || index >= _volList.Items.Count) return;
            VolumeState v = _state.Volumes[index];
            bool next = _volList.GetItemChecked(index);
            string text;
            Color fg, bg, dot;
            if (next != v.ProtectedCurrent)
            {
                text = next ? "重启后保护" : "重启后取消";
                fg = Ui.Amber; bg = Ui.SoftAmber; dot = Ui.Amber;
            }
            else if (v.ProtectedCurrent)
            {
                text = "已保护";
                fg = Ui.Green; bg = Ui.SoftGreen; dot = Ui.Green;
            }
            else
            {
                text = "未保护";
                fg = Ui.Muted; bg = Ui.SoftGray; dot = Ui.MutedLight;
            }
            pill.Update(text, fg, bg, dot, TextRenderer.MeasureText(text, Ui.F9B).Width + 34);
            toggle.Text = next ? "取消保护" : "保护";
            pill.Location = new Point(toggle.Left - pill.Width - 10, 8);
        }

        private bool HasPendingVolumeChanges()
        {
            if (_volList == null) return false;
            for (int i = 0; i < _volList.Items.Count && i < _state.Volumes.Count; i++)
            {
                if (_volList.GetItemChecked(i) != _state.Volumes[i].ProtectedNext) return true;
            }
            return false;
        }

        private void UpdateVolumeHint()
        {
            if (_volHint == null || _state == null) return;
            if (HasPendingVolumeChanges())
            {
                _volHint.Text = "有未应用的更改：点右上「应用磁盘保护设置」提交，重启一次后生效。";
                _volHint.ForeColor = Ui.Amber;
                if (_volPill != null)
                    _volPill.Update("有未应用的更改", Ui.Amber, Ui.SoftAmber, Ui.Amber,
                                    TextRenderer.MeasureText("有未应用的更改", Ui.F9B).Width + 34);
            }
            else
            {
                // 空态切换（skill R4）：无卷信息 → 空状态组件占位；有卷 → 行列表 + 底部操作提示
                bool noVolume = _state.Volumes.Count == 0;
                if (_volEmpty != null) _volEmpty.Visible = noVolume;
                if (_volRows != null) _volRows.Visible = !noVolume;
                if (_volHint != null) _volHint.Visible = !noVolume;
                if (noVolume)
                {
                    if (_volPill != null)
                        _volPill.Update("未启用", Ui.Muted, Ui.SoftGray, Ui.MutedLight,
                                        TextRenderer.MeasureText("未启用", Ui.F9B).Width + 34);
                    return;
                }
                _volHint.Text = "点行内「保护 / 取消保护」= 重启后是否受保护；系统盘（C:）必须保护，数据盘可留给学生作业。";
                _volHint.ForeColor = Ui.Muted;
                if (_volPill != null)
                {
                    int prot = 0;
                    foreach (VolumeState v in _state.Volumes) { if (v.ProtectedCurrent) prot++; }
                    string t = "已保护 " + prot + " / 共 " + _state.Volumes.Count;
                    Color fg = (prot > 0 && prot == _state.Volumes.Count) ? Ui.Green : (prot == 0 ? Ui.Muted : Ui.Accent);
                    Color bg = (prot > 0 && prot == _state.Volumes.Count) ? Ui.SoftGreen : (prot == 0 ? Ui.SoftGray : Ui.SoftBlue);
                    _volPill.Update(t, fg, bg, fg, TextRenderer.MeasureText(t, Ui.F9B).Width + 34);
                }
            }
        }
        private void ApplyVolumeChanges()
        {
            List<string> protect = new List<string>();
            List<string> unprotect = new List<string>();
            for (int i = 0; i < _volList.Items.Count && i < _state.Volumes.Count; i++)
            {
                bool want = _volList.GetItemChecked(i);
                VolumeState v = _state.Volumes[i];
                if (want == v.ProtectedNext) continue;
                if (want) protect.Add(v.Letter); else unprotect.Add(v.Letter);
            }

            if (protect.Count == 0 && unprotect.Count == 0)
            {
                MessageBox.Show(this, "磁盘保护设置没有变化。", "无需应用");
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
                foreach (string s in protect) CheckVolumeResult("保护 " + s, Uwf.ProtectVolume(s), fails);
                foreach (string s in unprotect) CheckVolumeResult("取消保护 " + s, Uwf.UnprotectVolume(s), fails);
            });
            Log.Info("已应用磁盘保护设置：" + (protect.Count > 0 ? "保护 " + string.Join(",", protect.ToArray()) + "；" : "") +
                     (unprotect.Count > 0 ? "取消 " + string.Join(",", unprotect.ToArray()) : ""));
            ReloadState(false);
            UpdateVolumeHint();

            if (fails.Length > 0)
            {
                MessageBox.Show(this, "磁盘保护设置没有完全成功：\r\n\r\n" + fails +
                    "\r\n可以打开命令提示符（管理员）手工执行，看看系统返回什么：\r\n" +
                    "uwfmgr.exe volume protect C:\r\n\r\n再把报错发给我。", "提交失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (protect.Count > 0 || unprotect.Count > 0)
            {
                if (MessageBox.Show(this, "已提交，重启后生效。\r\n\r\n请用『重启』，不要用关机再开机——Windows 快速启动会跳过配置应用。\r\n\r\n现在重启吗？", "完成",
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    UwfResult r = Uwf.RestartNow();
                    if (!r.Ok)
                        MessageBox.Show(this, "重启命令没有成功，请手动重启。\r\n\r\n" + r.All, "提示",
                                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void CheckVolumeResult(string title, UwfResult r, StringBuilder fails)
        {
            if (r.Ok) return;
            fails.AppendLine("• " + title + " → " + (string.IsNullOrEmpty(r.All) ? "失败（无输出）" : r.All) +
                             "（退出码 " + r.ExitCode + " / 0x" + r.ExitCode.ToString("X8") + "）");
        }
        private void RunActionSilent(UwfResult r)
        {
            if (!r.Ok) Log.Error("失败：" + r.Command + " → " + Ui.Short(r.All, 240));
        }

        /// <summary>
        /// 把一段“要跑 uwfmgr 命令”的代码放到后台线程，UI 上给遮罩。
        /// 每条命令 1–3 秒，几条连着跑界面会冻住：弹窗排在后面出不来、按钮没反应，就是“弹窗卡卡的”。
        /// 传进去的代码不要碰控件（读控件请在调用前、刷控件请在调用后）。
        /// </summary>
        private void RunMasked(Action body)
        {
            if (body == null) return;
            BusyForm busy = new BusyForm("正在执行", "正在提交命令到系统，请等待…", 0, null);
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
            busy.ShowDialog(this);
            try { busy.Dispose(); } catch { }
            if (err[0] != null)
            {
                Log.Error("执行命令时异常：" + err[0].Message);
                MessageBox.Show(this, "执行命令时出错：\r\n\r\n" + err[0].Message, "出错",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            ramSize = (int)_ovlRamSize.Value; ramWarn = (int)_ovlRamWarn.Value; ramCrit = (int)_ovlRamCrit.Value;
            diskSize = (int)_ovlDiskSize.Value; diskWarn = (int)_ovlDiskWarn.Value; diskCrit = (int)_ovlDiskCrit.Value;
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

        private static decimal ClampNum(int value, NumericUpDown n)
        {
            return Math.Min(n.Maximum, Math.Max(n.Minimum, (decimal)value));
        }

        /// <summary>应用：提交“当前生效类型”的那一套参数，另一套一起记住。</summary>
        private void ApplyOverlay()
        {
            int activeType = _state.OverlayType;
            if (activeType != 0 && activeType != 1)
            {
                MessageBox.Show(this, "读不到当前生效的缓存类型（状态刷新可能失败了）。\r\n请先点上方「刷新状态」，再修改缓存设置。",
                                "当前状态未知");
                return;
            }
            int ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit;
            ReadOverlayInputs(out ramSize, out ramWarn, out ramCrit, out diskSize, out diskWarn, out diskCrit);

            // 两套都校验：就算另一种类型现在没生效，也要保证切过去时是合法值
            string err = ValidateOverlaySet(ramSize, ramWarn, ramCrit, 256, "内存（RAM）");
            if (err != null) { MessageBox.Show(this, err, "数值不正确"); return; }
            err = ValidateOverlaySet(diskSize, diskWarn, diskCrit, 1024, "磁盘（DISK）");
            if (err != null) { MessageBox.Show(this, err, "数值不正确"); return; }

            int aSize = activeType == 0 ? ramSize : diskSize;
            int aWarn = activeType == 0 ? ramWarn : diskWarn;
            int aCrit = activeType == 0 ? ramCrit : diskCrit;
            bool sizeChanged = !(_state.OverlayMaxMb > 0) || aSize != _state.OverlayMaxMb;
            bool warnChanged = !(_state.OverlayWarnMb > 0) || aWarn != _state.OverlayWarnMb;
            bool critChanged = !(_state.OverlayCritMb > 0) || aCrit != _state.OverlayCritMb;

            if (!sizeChanged && !warnChanged && !critChanged)
            {
                MessageBox.Show(this, "当前生效类型的缓存设置没有变化，不需要提交。", "无需应用", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                MessageBox.Show(this, "有设置没有成功：\r\n\r\n" + fails +
                    "\r\n可以把这条命令复制到管理员命令提示符里执行，看完整报错：\r\n" +
                    "uwfmgr.exe overlay set-size " + aSize, "部分失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this, "已提交，重启一次后生效。\r\n\r\n生效类型：" + (activeType == 1 ? "磁盘（DISK）" : "内存（RAM）") +
                "，上限 " + aSize + " MB。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>切换生效类型（内存 RAM ↔ 磁盘 DISK）：切过去的同时套用该类型配置好的一整套参数。</summary>
        private void SwitchOverlayType()
        {
            int activeType = _state.OverlayType;
            if (activeType != 0 && activeType != 1)
            {
                MessageBox.Show(this, "读不到当前生效的缓存类型（状态刷新可能失败了）。\r\n请先点上方「刷新状态」再切换。",
                                "当前状态未知");
                return;
            }
            int ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit;
            ReadOverlayInputs(out ramSize, out ramWarn, out ramCrit, out diskSize, out diskWarn, out diskCrit);

            using (OverlaySwitchDialog dlg = new OverlaySwitchDialog(activeType, ramSize, ramWarn, ramCrit, diskSize, diskWarn, diskCrit))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                int target = dlg.TargetType;
                if (target != 0 && target != 1) return;
                if (target == activeType)
                {
                    MessageBox.Show(this, "这就是当前生效的类型，不用切换。", "无需切换", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string tName = target == 0 ? "内存（RAM）" : "磁盘（DISK）";
                int tSize = target == 0 ? ramSize : diskSize;
                int tWarn = target == 0 ? ramWarn : diskWarn;
                int tCrit = target == 0 ? ramCrit : diskCrit;
                string err = ValidateOverlaySet(tSize, tWarn, tCrit, target == 0 ? 256 : 1024, tName);
                if (err != null) { MessageBox.Show(this, err, "数值不正确"); return; }

                // UWF 要求当前会话关闭才能切换覆盖层类型
                if (_state.FilterCurrent)
                {
                    if (MessageBox.Show(this,
                        "切换生效类型前，UWF 要求当前会话先『关闭保护』。\r\n\r\n现在帮你关闭保护并重启吗？\r\n" +
                        "重启后回到本页，再点一次「切换生效类型…」完成切换。",
                        "需要先关闭保护", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    RunMasked(delegate { RunActionSilent(Uwf.DisableProtection()); });
                    Log.Info("为切换覆盖层生效类型，已排队关闭保护，等待重启。");
                    ReloadState(false);
                    UwfResult rr = Uwf.RestartNow();
                    if (!rr.Ok)
                        MessageBox.Show(this, "重启命令没有成功，请手动重启。\r\n\r\n" + rr.All, "提示",
                                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (!Confirm("切换生效类型",
                    "将生效类型切换为：" + tName + "\r\n" +
                    "上限：" + tSize + " MB\r\n警告阈值：" + tWarn + " MB\r\n严重阈值：" + tCrit + " MB\r\n\r\n" +
                    "重启后生效。切换完成后记得回『本机状态』重新『启用保护』。确定继续？")) return;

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
                    MessageBox.Show(this, "有设置没有成功：\r\n\r\n" + fails +
                        "\r\n提示：从内存缓存切换到磁盘缓存时，系统要求当前会话 UWF 已关闭——可以先“关闭保护”并重启，再回来切换。",
                        "部分失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (MessageBox.Show(this, "已提交切换，重启一次后生效。\r\n\r\n现在重启吗？", "完成",
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    UwfResult r = Uwf.RestartNow();
                    if (!r.Ok)
                        MessageBox.Show(this, "重启命令没有成功，请手动重启。\r\n\r\n" + r.All, "提示",
                                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
