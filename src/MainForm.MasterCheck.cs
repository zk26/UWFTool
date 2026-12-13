using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UwfTeacher
{
    /// <summary>母盘放行检查：本机（母盘）WMI / SMB / 共享通道自检，做母盘前确认放行到位。</summary>
    public partial class MainForm
    {
        private class MasterCheckRow
        {
            public string Name;
            public string Category;
            public UiIconView Icon;
            public Pill Status;
            public Button Fix;
        }

        private readonly List<MasterCheckRow> _mcRows = new List<MasterCheckRow>();
        private TableLayoutPanel _mcList;
        private Card _mcListCard;
        private Label _mcSummary;
        private Label _mcHint;
        private Label _mcDetail;
        private Button _mcRunBtn;
        private Button _mcFixBtn;
        private ToolTip _mcTip;
        private bool _mcRunning;
        private int _mcToken;

        private Panel BuildMasterCheckPage()
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.BackColor = Ui.Bg;

            _mcTip = new ToolTip();
            _mcTip.AutoPopDelay = 12000;
            _mcTip.InitialDelay = 300;
            _mcTip.ReshowDelay = 100;

            FlowLayoutPanel stack = Ui.Stack();
            page.Controls.Add(stack);

            // ---- 动作栏：左侧一行状态摘要，右侧主操作按钮组
            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 64;
            bar.BackColor = Ui.Bg;
            bar.Tag = "wide";
            bar.Margin = new Padding(0, 0, 0, 12);

            _mcSummary = Ui.L("尚未检测", Ui.F10B, Ui.TextColor);
            _mcSummary.Location = new Point(0, 2);
            bar.Controls.Add(_mcSummary);

            _mcHint = Ui.Wrap("", Ui.F85, Ui.Muted);
            _mcHint.Location = new Point(0, 34);
            _mcHint.Size = new Size(400, 18);
            bar.Controls.Add(_mcHint);

            FlowLayoutPanel ops = new FlowLayoutPanel();
            ops.Dock = DockStyle.Right;
            ops.Height = 64;
            ops.FlowDirection = FlowDirection.LeftToRight;
            ops.WrapContents = false;
            ops.BackColor = Ui.Bg;

            _mcRunBtn = Ui.B("一键检测", true);
            _mcRunBtn.Width = 96;
            _mcRunBtn.Height = 36;
            _mcRunBtn.Margin = new Padding(0, 16, 12, 0);
            _mcRunBtn.Click += delegate { RunMasterCheck(); };
            ops.Controls.Add(_mcRunBtn);

            // 单一主操作原则：只有「一键检测」是 Primary，「一键修复」降为次要按钮（Linear / shadcn 都只给一个视觉锚点）
            _mcFixBtn = Ui.B("一键修复");
            _mcFixBtn.Width = 96;
            _mcFixBtn.Height = 36;
            _mcFixBtn.Margin = new Padding(0, 16, 16, 0);
            _mcFixBtn.Click += delegate { FixMasterRelease(); };
            ops.Controls.Add(_mcFixBtn);

            Button gen = Ui.Ghost("生成准备脚本");
            gen.Width = 116;
            gen.Height = 32;
            gen.Margin = new Padding(0, 16, 12, 0);
            gen.Click += delegate { SavePrepScript(); };
            _mcTip.SetToolTip(gen, "生成「启用远程管理.cmd」，学生机以管理员身份运行一次");
            ops.Controls.Add(gen);

            Button toInventory = Ui.Ghost("去机器清单");
            toInventory.Width = 100;
            toInventory.Height = 32;
            toInventory.Margin = new Padding(0, 16, 0, 0);
            toInventory.Click += delegate { SelectPage(1); };
            ops.Controls.Add(toInventory);

            int opsW = 0;
            foreach (Control c in ops.Controls) opsW += c.Width + c.Margin.Horizontal;
            ops.Width = opsW;

            bar.Controls.Add(ops);
            stack.Controls.Add(bar);

            // ---- 检查清单：逐行 项目名 + 状态 Pill + 修复按钮
            _mcListCard = new Card("放行检查清单", 640);
            _mcList = new TableLayoutPanel();
            _mcList.Dock = DockStyle.Top;
            _mcList.Margin = new Padding(0);
            _mcList.BackColor = Ui.CardBg;
            _mcList.ColumnCount = 5;
            _mcList.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
            _mcList.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            _mcList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _mcList.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 152));
            _mcList.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            _mcListCard.Body.Controls.Add(_mcList);

            Label legend = Ui.Wrap("绿 = 已放行 · 橙 ! = 建议项 · 红 × = 必须处理；两类检查全部通过再做母盘。", Ui.F85, Ui.Muted);
            legend.Dock = DockStyle.Bottom;
            legend.Height = 26;
            _mcListCard.Body.Controls.Add(legend);
            stack.Controls.Add(_mcListCard);

            BuildCheckRows();

            // ---- 原始输出：折叠成一张窄卡片，可展开看全文
            Card detailCard = new Card("检测详情", 104);
            _mcDetail = Ui.Wrap("", Ui.F85, Ui.Muted);
            _mcDetail.Location = new Point(0, 2);
            _mcDetail.Size = new Size(600, 38);
            detailCard.Body.Controls.Add(_mcDetail);

            Button detailToggle = Ui.Ghost("展开");
            detailToggle.Width = 64;
            detailToggle.Height = 26;
            detailToggle.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            detailToggle.Location = new Point(detailCard.Body.Width - 72, 8);
            detailToggle.Click += delegate
            {
                bool open = detailCard.Height > 150;
                detailCard.Height = open ? 104 : 260;
                _mcDetail.Size = new Size(_mcDetail.Width, open ? 38 : 194);
                detailToggle.Text = open ? "展开" : "收起";
            };
            detailCard.Body.Controls.Add(detailToggle);
            stack.Controls.Add(detailCard);

            return page;
        }

        // ---------------------------------------------------------------- 行

        private void BuildCheckRows()
        {
            _mcList.SuspendLayout();
            _mcList.Controls.Clear();
            _mcList.RowStyles.Clear();
            _mcList.RowCount = 0;
            _mcRows.Clear();

            int row = 0;
            AddHeaderRow(row++);

            List<AuditItem> items = MasterAudit.BuildItems();
            string lastCategory = null;
            foreach (AuditItem item in items)
            {
                if (!string.Equals(lastCategory, item.Category, StringComparison.Ordinal))
                {
                    lastCategory = item.Category;
                    AddCategoryRow(row++, item.Category);
                }
                AddCheckRow(row++, item);
            }

            _mcList.ResumeLayout();
            int content = 0;
            foreach (RowStyle rs in _mcList.RowStyles) content += (int)rs.Height;
            _mcList.Height = content;
            _mcListCard.Height = 46 + 8 + content + 26 + 18;
        }

        private void AddHeaderRow(int row)
        {
            _mcList.RowCount++;
            _mcList.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            Label h1 = Ui.L("", Ui.F85, Ui.Muted);
            Label h2 = Ui.L("检查项", Ui.F85, Ui.Muted);
            Label h3 = Ui.L("说明", Ui.F85, Ui.Muted);
            Label h4 = Ui.L("状态", Ui.F85, Ui.Muted);
            Label h5 = Ui.L("修复", Ui.F85, Ui.Muted);
            h2.Dock = DockStyle.Fill; h2.TextAlign = ContentAlignment.MiddleLeft;
            h3.Dock = DockStyle.Fill; h3.TextAlign = ContentAlignment.MiddleLeft;
            h4.Dock = DockStyle.Fill; h4.TextAlign = ContentAlignment.MiddleLeft;
            h5.Dock = DockStyle.Fill; h5.TextAlign = ContentAlignment.MiddleLeft;
            _mcList.Controls.Add(h1, 0, row);
            _mcList.Controls.Add(h2, 1, row);
            _mcList.Controls.Add(h3, 2, row);
            _mcList.Controls.Add(h4, 3, row);
            _mcList.Controls.Add(h5, 4, row);
        }

        private void AddCategoryRow(int row, string category)
        {
            _mcList.RowCount++;
            _mcList.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            Label cap = Ui.L(category == MasterAudit.CatMaster ? "母盘保护（做母盘前必须全绿）" : "远程管理（批量管理必需）",
                             Ui.F9B, Ui.Muted);
            cap.Dock = DockStyle.Fill;
            cap.TextAlign = ContentAlignment.BottomLeft;
            _mcList.Controls.Add(cap, 0, row);
            _mcList.SetColumnSpan(cap, 5);
        }

        private void AddCheckRow(int row, AuditItem item)
        {
            _mcList.RowCount++;
            _mcList.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

            UiIconView icon = new UiIconView(UiIcon.Dot, 18);
            icon.Dock = DockStyle.Fill;
            _mcList.Controls.Add(icon, 0, row);

            Label nm = Ui.L(item.Name, Ui.F9B, Ui.TextColor);
            nm.Dock = DockStyle.Fill;
            nm.TextAlign = ContentAlignment.MiddleLeft;
            nm.AutoEllipsis = true;
            _mcList.Controls.Add(nm, 1, row);

            Label ds = Ui.L(item.Desc, Ui.F85, Ui.Muted);
            ds.Dock = DockStyle.Fill;
            ds.TextAlign = ContentAlignment.MiddleLeft;
            ds.AutoEllipsis = true;
            _mcList.Controls.Add(ds, 2, row);

            Pill st = new Pill("待检测");
            st.Margin = new Padding(4, 8, 4, 0);
            _mcList.Controls.Add(st, 3, row);

            Button fix = Ui.Ghost("修复");
            fix.Width = 56;
            fix.Height = 24;
            fix.Margin = new Padding(0, 8, 0, 0);
            fix.Visible = false;
            fix.Click += delegate { FixMasterRelease(); };
            _mcList.Controls.Add(fix, 4, row);

            if (_mcTip != null)
            {
                _mcTip.SetToolTip(nm, item.Name + "：" + item.Desc);
                _mcTip.SetToolTip(ds, item.Desc);
                _mcTip.SetToolTip(st, item.Required ? "必需项" : "建议项");
                _mcTip.SetToolTip(fix, "运行「一键修复」处理所有未通过项");
            }

            MasterCheckRow r = new MasterCheckRow();
            r.Name = item.Name;
            r.Category = item.Category;
            r.Icon = icon;
            r.Status = st;
            r.Fix = fix;
            _mcRows.Add(r);
        }

        /// <summary>状态 Pill 统一赋值：宽度随文字自适应，颜色全部取自主题色板。</summary>
        private static void SetCheckPill(Pill p, string text, Color fg, Color bg, Color dot)
        {
            int w = TextRenderer.MeasureText(text, Ui.F9B).Width + 36;
            if (w < 90) w = 90;
            if (w > 240) w = 240;
            p.Update(text, fg, bg, dot, w);
        }

        private void ResetCheckRows()
        {
            foreach (MasterCheckRow r in _mcRows)
            {
                r.Icon.SetIcon(UiIcon.Dot);
                r.Icon.SetColor(Ui.MutedLight);
                Pill p = r.Status as Pill;
                if (p != null) SetCheckPill(p, "待检测", Ui.Muted, Ui.SoftGray, Ui.MutedLight);
                r.Fix.Visible = false;
            }
        }

        private void UpdateCheckRow(AuditResult result)
        {
            foreach (MasterCheckRow r in _mcRows)
            {
                if (!string.Equals(r.Name, result.Name, StringComparison.Ordinal)) continue;
                Pill p = r.Status as Pill;
                if (result.Ok)
                {
                    r.Icon.SetIcon(UiIcon.Check);
                    r.Icon.SetColor(Ui.Green);
                    if (p != null)
                        SetCheckPill(p, result.Required ? "已放行" : "已就绪", Ui.Green, Ui.SoftGreen, Ui.Green);
                    r.Fix.Visible = false;
                }
                else if (result.Required)
                {
                    r.Icon.SetIcon(UiIcon.Close);
                    r.Icon.SetColor(Ui.Red);
                    if (p != null)
                        SetCheckPill(p, Ui.Short(result.Message, 16), Ui.Red, Ui.SoftRed, Ui.Red);
                    r.Fix.Visible = true;
                }
                else
                {
                    r.Icon.SetIcon(UiIcon.Warning);
                    r.Icon.SetColor(Ui.Amber);
                    if (p != null)
                        SetCheckPill(p, Ui.Short(result.Message, 16), Ui.Amber, Ui.SoftAmber, Ui.Amber);
                    r.Fix.Visible = true;
                }
                if (_mcTip != null) _mcTip.SetToolTip(r.Status, result.Message);
                return;
            }
        }

        // ---------------------------------------------------------------- 运行

        /// <summary>把上一次的检测结果显示出来（切换页面回来时不用重复跑一遍）。</summary>
        private void ShowCachedMasterCheck()
        {
            List<AuditResult> results = MasterAudit.Last;
            if (results.Count == 0)
            {
                RunMasterCheck();
                return;
            }
            foreach (AuditResult r in results) UpdateCheckRow(r);
            ApplyVerdict(MasterAudit.Verdict(results), results);
        }

        private void RunMasterCheck()
        {
            if (_mcSummary == null || _mcSummary.IsDisposed) return;
            if (_mcRunning) return;
            _mcRunning = true;
            int token = ++_mcToken;

            ResetCheckRows();
            _mcSummary.Text = "正在检测…";
            _mcSummary.ForeColor = Ui.Accent;
            _mcHint.Text = "逐项检查服务、共享、防火墙与 UWF 状态，通常 2–5 秒。";
            _mcDetail.Text = "";
            _mcRunBtn.Enabled = false;
            _mcFixBtn.Enabled = false;

            SynchronizationContext ui = SynchronizationContext.Current;
            Task.Factory.StartNew(delegate
            {
                List<AuditResult> results;
                try
                {
                    results = MasterAudit.RunAll(delegate(AuditResult r)
                    {
                        if (ui == null) return;
                        ui.Post(delegate
                        {
                            if (IsDisposed || token != _mcToken) return;
                            UpdateCheckRow(r);
                        }, null);
                    });
                }
                catch (Exception ex)
                {
                    results = null;
                    Log.Error("母盘放行检查异常：" + ex.Message);
                }
                if (ui == null) return;
                ui.Post(delegate
                {
                    if (IsDisposed || token != _mcToken) return;
                    _mcRunning = false;
                    _mcRunBtn.Enabled = true;
                    _mcFixBtn.Enabled = true;
                    if (results == null)
                    {
                        _mcSummary.Text = "检测失败";
                        _mcSummary.ForeColor = Ui.Red;
                        _mcHint.Text = "检测过程中出现异常，详情见「操作日志」。";
                        return;
                    }
                    ApplyVerdict(MasterAudit.Verdict(results), results);
                }, null);
            });
        }

        private void ApplyVerdict(AuditVerdict v, List<AuditResult> results)
        {
            _mcSummary.Text = v.Headline;
            _mcSummary.ForeColor = v.MasterReady ? Ui.Green : (v.RemoteReady ? Ui.Amber : Ui.Red);
            _mcHint.Text = v.MasterReady
                ? "本机的共享 / WMI / 防火墙 / 账号权限都已到位，UWF 也已开启保护，可以直接做母盘。"
                : (v.RemoteReady
                    ? "远程管理已放行；完成「母盘保护」下的项目后，克隆出去的机器才会还原。"
                    : "先处理红色 × 的项目；修完点「一键检测」，全部通过再对拷。");
            _mcDetail.Text = v.Detail;
            _mcDetail.ForeColor = v.RemoteReady && v.MasterReady ? Ui.Muted : Ui.TextColor;
        }

        private void FixMasterRelease()
        {
            if (!Uwf.IsAdmin())
            {
                MessageBox.Show(this, "一键修复需要管理员权限。\r\n请右键本工具 →「以管理员身份运行」，再来点这个按钮。", "放行修复");
                return;
            }
            if (_mcRunning) return;
            _mcRunning = true;
            int token = ++_mcToken;
            _mcFixBtn.Enabled = false;
            _mcRunBtn.Enabled = false;
            _mcSummary.Text = "正在放行…";
            _mcSummary.ForeColor = Ui.Accent;
            _mcHint.Text = "正在开启服务、放行防火墙端口并补齐共享 / 令牌策略。";
            _mcDetail.Text = "";

            SynchronizationContext ui = SynchronizationContext.Current;
            Task.Factory.StartNew(delegate
            {
                string report;
                try { report = MasterAudit.FixAll(); }
                catch (Exception ex) { report = "放行失败：" + ex.Message; }
                if (ui == null) return;
                ui.Post(delegate
                {
                    if (IsDisposed) return;
                    if (token != _mcToken) return;   // 已经重新检测过，旧的修复结果不要再弹，免得盖在新结论上
                    _mcRunning = false;
                    _mcFixBtn.Enabled = true;
                    _mcRunBtn.Enabled = true;
                    Log.Info("母盘放行修复：" + Ui.Short(report, 240));
                    MessageBox.Show(this, report, "一键放行修复", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    RunMasterCheck();
                }, null);
            });
        }
    }
}
