using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;
using Path = System.Windows.Shapes.Path;

namespace UwfTeacher
{
    /// <summary>母盘放行检查页（WPF 版）：本机（母盘）WMI / SMB / 共享通道自检。</summary>
    public partial class WShell
    {
        private class MasterCheckRow
        {
            public string Name;
            public string Category;
            public Path Icon;
            public Border Status;
            public WinButton Fix;
        }

        private readonly List<MasterCheckRow> _mcRows = new List<MasterCheckRow>();
        private StackPanel _mcList;
        private TextBlock _mcSummary;
        private TextBlock _mcHint;
        private TextBlock _mcDetail;
        private WinButton _mcRunBtn;
        private WinButton _mcFixBtn;
        private bool _mcRunning;
        private int _mcToken;

        private Grid BuildMasterCheckPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---- 动作栏：左侧状态摘要，右侧按钮组
            Grid bar = new Grid();
            bar.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = Wui.VStack();
            _mcSummary = Wui.Text("尚未检测", Wui.SizeBody + 1, true, Wui.KText);
            left.Children.Add(_mcSummary);
            _mcHint = Wui.Wrap(Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut));
            _mcHint.Margin = new Thickness(0, 3, Wui.Space.Xl, 0);
            left.Children.Add(_mcHint);
            left.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(left, 0);
            bar.Children.Add(left);

            StackPanel ops = Wui.HStack();
            ops.SetValue(Grid.ColumnProperty, 1);
            ops.VerticalAlignment = VerticalAlignment.Center;
            _mcRunBtn = Wui.PrimaryButton("一键检测");
            _mcRunBtn.Padding = new Thickness(14, 7, 14, 8);
            _mcRunBtn.Click += delegate { RunMasterCheck(); };
            ops.Children.Add(_mcRunBtn);
            // 单一主操作原则：只有「一键检测」是 Primary，「一键修复」降为次要按钮
            _mcFixBtn = Wui.Button("一键修复");
            _mcFixBtn.Padding = new Thickness(14, 7, 14, 8);
            _mcFixBtn.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            _mcFixBtn.Click += delegate { FixMasterRelease(); };
            ops.Children.Add(_mcFixBtn);
            WinButton gen = Wui.GhostButton("生成准备脚本");
            gen.Padding = new Thickness(12, 6, 12, 7);
            gen.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            ToolTipService.SetToolTip(gen, "生成「启用远程管理.cmd」，学生机以管理员身份运行一次");
            gen.Click += delegate { SavePrepScript(); };
            ops.Children.Add(gen);
            WinButton toInventory = Wui.GhostButton("去机器清单");
            toInventory.Padding = new Thickness(12, 6, 12, 7);
            toInventory.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            toInventory.Click += delegate { SelectPage(1); };
            ops.Children.Add(toInventory);
            bar.Children.Add(ops);
            stack.Children.Add(bar);

            // ---- 检查清单
            StackPanel lb;
            Border listCard = Wui.Card("放行检查清单", out lb, Wui.KAccent);
            _mcList = new StackPanel();
            lb.Children.Add(_mcList);
            TextBlock legend = Wui.Wrap(Wui.Text(
                "绿 = 已放行 · 橙 ! = 建议项 · 红 × = 必须处理；两类检查全部通过再做母盘。", Wui.SizeTiny, false, Wui.KTextMut));
            legend.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            lb.Children.Add(legend);
            AddCard(stack, listCard);
            BuildCheckRows();

            // ---- 检测详情（可展开）
            StackPanel db;
            Border detailCard = Wui.Card("检测详情", out db, null);
            _mcDetail = Wui.Wrap(Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut));
            _mcDetail.LineHeight = 17;
            db.Children.Add(_mcDetail);
            WinButton detailToggle = Wui.GhostButton("展开");
            detailToggle.Padding = new Thickness(10, 4, 10, 5);
            detailToggle.HorizontalAlignment = HorizontalAlignment.Left;
            detailToggle.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            bool open = false;
            detailToggle.Click += delegate
            {
                open = !open;
                _mcDetail.MaxHeight = open ? 320 : 42;
                detailToggle.Content = open ? "收起" : "展开";
            };
            _mcDetail.MaxHeight = 42;
            db.Children.Add(detailToggle);
            AddCard(stack, detailCard);

            return page;
        }

        // ---------------------------------------------------------------- 行

        private void BuildCheckRows()
        {
            _mcRows.Clear();
            _mcList.Children.Clear();

            // 表头
            Grid head = MakeMcRow(30);
            TextBlock h1 = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            Grid.SetColumn(h1, 0);
            head.Children.Add(h1);
            TextBlock h2 = Wui.Text("检查项", Wui.SizeTiny, true, Wui.KTextMut);
            Grid.SetColumn(h2, 1);
            head.Children.Add(h2);
            TextBlock h3 = Wui.Text("说明", Wui.SizeTiny, true, Wui.KTextMut);
            Grid.SetColumn(h3, 2);
            head.Children.Add(h3);
            TextBlock h4 = Wui.Text("状态", Wui.SizeTiny, true, Wui.KTextMut);
            Grid.SetColumn(h4, 3);
            head.Children.Add(h4);
            TextBlock h5 = Wui.Text("修复", Wui.SizeTiny, true, Wui.KTextMut);
            Grid.SetColumn(h5, 4);
            head.Children.Add(h5);
            _mcList.Children.Add(head);

            List<AuditItem> items = MasterAudit.BuildItems();
            string lastCategory = null;
            foreach (AuditItem item in items)
            {
                if (!string.Equals(lastCategory, item.Category, StringComparison.Ordinal))
                {
                    lastCategory = item.Category;
                    TextBlock cap = Wui.Text(item.Category == MasterAudit.CatMaster
                        ? "母盘保护（做母盘前必须全绿）" : "远程管理（批量管理必需）",
                        Wui.SizeTiny, true, Wui.KTextMut);
                    cap.Margin = new Thickness(0, Wui.Space.Md, 0, Wui.Space.Xs);
                    _mcList.Children.Add(cap);
                }
                _mcList.Children.Add(MakeCheckRow(item));
            }
        }

        private static Grid MakeMcRow(double height)
        {
            Grid g = new Grid();
            g.Height = height;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return g;
        }

        private Grid MakeCheckRow(AuditItem item)
        {
            Grid g = MakeMcRow(38);

            Path icon = Wui.Icon("chevron", Wui.KTextMut2, 14);
            icon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            TextBlock nm = Wui.Text(item.Name, Wui.SizeBody, true, Wui.KText);
            nm.TextTrimming = TextTrimming.CharacterEllipsis;
            nm.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(nm, item.Name + "：" + item.Desc);
            Grid.SetColumn(nm, 1);
            g.Children.Add(nm);

            TextBlock ds = Wui.Text(item.Desc, Wui.SizeTiny, false, Wui.KTextMut);
            ds.TextTrimming = TextTrimming.CharacterEllipsis;
            ds.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(ds, item.Desc);
            Grid.SetColumn(ds, 2);
            g.Children.Add(ds);

            Border st = Wui.Pill("待检测", Wui.KTextMut, Wui.KCardSub);
            st.Margin = new Thickness(0, 0, Wui.Space.Md, 0);
            ToolTipService.SetToolTip(st, item.Required ? "必需项" : "建议项");
            Grid.SetColumn(st, 3);
            g.Children.Add(st);

            WinButton fix = Wui.GhostButton("修复");
            fix.Padding = new Thickness(10, 3, 10, 4);
            fix.FontSize = Wui.SizeTiny;
            fix.Visibility = Visibility.Collapsed;
            fix.ToolTip = "运行「一键修复」处理所有未通过项";
            fix.Click += delegate { FixMasterRelease(); };
            Grid.SetColumn(fix, 4);
            g.Children.Add(fix);

            MasterCheckRow r = new MasterCheckRow();
            r.Name = item.Name;
            r.Category = item.Category;
            r.Icon = icon;
            r.Status = st;
            r.Fix = fix;
            _mcRows.Add(r);
            return g;
        }

        private static void SetCheckPill(Border p, string text, string fgKey, string bgKey)
        {
            Wui.PillSet(p, text, fgKey, bgKey);
        }

        private static void SetMcIcon(Path icon, string name, string colorKey)
        {
            // Path.Data 不能换模板图标时直接换 Geometry
            icon.Data = Icons.Data(name);
            icon.SetResourceReference(Shape.StrokeProperty, colorKey);
        }

        private void ResetCheckRows()
        {
            foreach (MasterCheckRow r in _mcRows)
            {
                SetMcIcon(r.Icon, "chevron", Wui.KTextMut2);
                SetCheckPill(r.Status, "待检测", Wui.KTextMut, Wui.KCardSub);
                r.Fix.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateCheckRow(AuditResult result)
        {
            foreach (MasterCheckRow r in _mcRows)
            {
                if (!string.Equals(r.Name, result.Name, StringComparison.Ordinal)) continue;
                if (result.Ok)
                {
                    SetMcIcon(r.Icon, "check", Wui.KGreen);
                    SetCheckPill(r.Status, result.Required ? "已放行" : "已就绪", Wui.KGreen, Wui.KGreenSoft);
                    r.Fix.Visibility = Visibility.Collapsed;
                }
                else if (result.Required)
                {
                    SetMcIcon(r.Icon, "x", Wui.KRed);
                    SetCheckPill(r.Status, Wui.Short(result.Message, 16), Wui.KRed, Wui.KRedSoft);
                    r.Fix.Visibility = Visibility.Visible;
                }
                else
                {
                    SetMcIcon(r.Icon, "warn", Wui.KAmber);
                    SetCheckPill(r.Status, Wui.Short(result.Message, 16), Wui.KAmber, Wui.KAmberSoft);
                    r.Fix.Visibility = Visibility.Visible;
                }
                ToolTipService.SetToolTip(r.Status, result.Message);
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
            ApplyVerdict(MasterAudit.Verdict(results));
        }

        private void RunMasterCheck()
        {
            if (_mcSummary == null) return;
            if (_mcRunning) return;
            _mcRunning = true;
            int token = ++_mcToken;

            ResetCheckRows();
            _mcSummary.Text = "正在检测…";
            _mcSummary.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAccent);
            _mcHint.Text = "逐项检查服务、共享、防火墙与 UWF 状态，通常 2–5 秒。";
            _mcDetail.Text = "";
            _mcRunBtn.IsEnabled = false;
            _mcFixBtn.IsEnabled = false;

            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                List<AuditResult> results;
                try
                {
                    results = MasterAudit.RunAll(delegate(AuditResult r)
                    {
                        if (ui == null) return;
                        ui.Post(delegate
                        {
                            if (_closed || token != _mcToken) return;
                            UpdateCheckRow(r);
                        }, null);
                    });
                }
                catch (Exception ex)
                {
                    results = null;
                    Log.Error("母盘放行检查异常：" + ex.Message);
                }
                List<AuditResult> final = results;
                if (ui == null) return;
                ui.Post(delegate
                {
                    if (_closed || token != _mcToken) return;
                    _mcRunning = false;
                    _mcRunBtn.IsEnabled = true;
                    _mcFixBtn.IsEnabled = true;
                    if (final == null)
                    {
                        _mcSummary.Text = "检测失败";
                        _mcSummary.SetResourceReference(TextBlock.ForegroundProperty, Wui.KRed);
                        _mcHint.Text = "检测过程中出现异常，详情见「操作日志」。";
                        return;
                    }
                    ApplyVerdict(MasterAudit.Verdict(final));
                }, null);
            });
        }

        private void ApplyVerdict(AuditVerdict v)
        {
            _mcSummary.Text = v.Headline;
            _mcSummary.SetResourceReference(TextBlock.ForegroundProperty,
                v.MasterReady ? Wui.KGreen : (v.RemoteReady ? Wui.KAmber : Wui.KRed));
            _mcHint.Text = v.MasterReady
                ? "本机的共享 / WMI / 防火墙 / 账号权限都已到位，UWF 也已开启保护，可以直接做母盘。"
                : (v.RemoteReady
                    ? "远程管理已放行；完成「母盘保护」下的项目后，克隆出去的机器才会还原。"
                    : "先处理红色 × 的项目；修完点「一键检测」，全部通过再对拷。");
            _mcDetail.Text = v.Detail;
            _mcDetail.SetResourceReference(TextBlock.ForegroundProperty,
                v.RemoteReady && v.MasterReady ? Wui.KTextMut : Wui.KText);
        }

        private void FixMasterRelease()
        {
            if (!Uwf.IsAdmin())
            {
                Wui.Message(this, "放行修复", "一键修复需要管理员权限。\r\n请右键本工具 →「以管理员身份运行」，再来点这个按钮。");
                return;
            }
            if (_mcRunning) return;
            _mcRunning = true;
            int token = ++_mcToken;
            _mcFixBtn.IsEnabled = false;
            _mcRunBtn.IsEnabled = false;
            _mcSummary.Text = "正在放行…";
            _mcSummary.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAccent);
            _mcHint.Text = "正在开启服务、放行防火墙端口并补齐共享 / 令牌策略。";
            _mcDetail.Text = "";

            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                string report;
                try { report = MasterAudit.FixAll(); }
                catch (Exception ex) { report = "放行失败：" + ex.Message; }
                string final = report;
                if (ui == null) return;
                ui.Post(delegate
                {
                    if (_closed || token != _mcToken) return;   // 已经重新检测过，旧的修复结果不要再弹
                    _mcRunning = false;
                    _mcFixBtn.IsEnabled = true;
                    _mcRunBtn.IsEnabled = true;
                    Log.Info("母盘放行修复：" + Wui.Short(final, 240));
                    Wui.Message(this, "一键放行修复", final);
                    RunMasterCheck();
                }, null);
            });
        }

        // ---------------------------------------------------------------- 准备脚本

        private void SavePrepScript()
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.FileName = "启用远程管理.cmd";
            dlg.Filter = "批处理脚本|*.cmd";
            if (dlg.ShowDialog(this) != true) return;
            File.WriteAllText(dlg.FileName, PrepScriptText(), Encoding.Default);
            Log.Info("已生成目标机准备脚本：" + dlg.FileName);
            Wui.Message(this, "完成", "已生成：\r\n" + dlg.FileName + "\r\n\r\n在每台学生机上以管理员身份运行一次，然后重启。");
        }

        private string PrepScriptText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 936 >nul 2>&1");
            sb.AppendLine("setlocal");
            sb.AppendLine("net session >nul 2>&1");
            sb.AppendLine("if errorlevel 1 (");
            sb.AppendLine("  echo 请右键选择“以管理员身份运行”本脚本。");
            sb.AppendLine("  pause");
            sb.AppendLine("  exit /b 1");
            sb.AppendLine(")");
            sb.AppendLine("echo 正在配置远程管理：%COMPUTERNAME%");
            sb.AppendLine("echo.");
            sb.AppendLine("echo [1/5] 开启文件和打印机共享...");
            sb.AppendLine("netsh advfirewall firewall set rule group=\"文件和打印机共享\" new enable=Yes >nul 2>&1");
            sb.AppendLine("netsh advfirewall firewall set rule group=\"File and Printer Sharing\" new enable=Yes >nul 2>&1");
            sb.AppendLine("sc config LanmanServer start= auto >nul 2>&1");
            sb.AppendLine("net start LanmanServer >nul 2>&1");
            sb.AppendLine("echo [2/5] 开启 WMI...");
            sb.AppendLine("netsh advfirewall firewall set rule group=\"Windows Management Instrumentation (WMI)\" new enable=Yes >nul 2>&1");
            sb.AppendLine("netsh advfirewall firewall set rule group=\"Windows Management Instrumentation (WMI-In)\" new enable=Yes >nul 2>&1");
            sb.AppendLine("sc config Winmgmt start= auto >nul 2>&1");
            sb.AppendLine("echo [3/5] 允许远程管理员访问（工作组环境必需）...");
            sb.AppendLine("reg add \"HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\" /v LocalAccountTokenFilterPolicy /t REG_DWORD /d 1 /f >nul");
            sb.AppendLine("echo [4/5] 允许 ping...");
            sb.AppendLine("netsh advfirewall firewall add rule name=\"UWF Console ICMP\" protocol=icmpv4:8,any dir=in action=allow >nul 2>&1");
            sb.AppendLine("echo [5/5] 完成检查");
            sb.AppendLine("echo.");
            sb.AppendLine("echo 本机信息：");
            sb.AppendLine("ipconfig | findstr /i \"IPv4\"");
            sb.AppendLine("echo.");
            sb.AppendLine("echo 配置完成，请重启这台计算机，然后在教师机上点“刷新全部状态”。");
            sb.AppendLine("pause");
            return sb.ToString();
        }
    }
}
