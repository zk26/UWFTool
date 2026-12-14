using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace UwfTeacher
{
    /// <summary>
    /// W4/W5/W6 逐批替换的收尾实现：
    /// 剩余方法在正式对话框（Wui.Dialogs.cs）就位后逐一恢复完整逻辑。
    /// </summary>
    public partial class WShell
    {
        // ------------------------------------------------------------------ 占位页

        private static Grid StubPage(string icon, string title, string desc)
        {
            Grid page = new Grid();
            page.Children.Add(Wui.EmptyState(icon, title, desc));
            return page;
        }

        // ------------------------------------------------------------------ 占位方法

        // ProtectDialog 的 WPF 版：启用保护 + 设置保护层（业务顺序与 WinForms 版一致）
        private void DoEnableProtection()
        {
            if (!_state.Installed)
            {
                Wui.Message(this, "无法启用", "本机没有检测到 UWF 组件，无法启用保护。");
                return;
            }

            Wui.ProtectResult dlg;
            if (!Wui.ProtectSettings(this, _state, _settings, out dlg)) return;

            StringBuilder fails = new StringBuilder();
            int activeType = dlg.ActiveType;                       // 0=RAM 1=DISK
            int aSize = activeType == 0 ? dlg.RamSizeMb : dlg.DiskSizeMb;
            int aWarn = activeType == 0 ? dlg.RamWarnMb : dlg.DiskWarnMb;
            int aCrit = activeType == 0 ? dlg.RamCritMb : dlg.DiskCritMb;
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                if (dlg.WantApplyOverlay)
                {
                    // 切换生效类型必须关闭保护：UWF 要求当前会话关闭才能把覆盖层改成磁盘
                    bool typeChanged = _state.OverlayType < 0 || activeType != _state.OverlayType;
                    bool sizeChanged = !(_state.OverlayMaxMb > 0) || aSize != _state.OverlayMaxMb;
                    bool warnChanged = !(_state.OverlayWarnMb > 0) || aWarn != _state.OverlayWarnMb;
                    bool critChanged = !(_state.OverlayCritMb > 0) || aCrit != _state.OverlayCritMb;
                    if (typeChanged && _state.FilterCurrent)
                    {
                        Wui.Message(this, "需要先关闭保护",
                            "切换覆盖层生效类型（内存 ↔ 磁盘）前，必须先「关闭保护」并重启一次。\r\n\r\n" +
                            "请先到「本机状态 → 关闭保护」，重启后再设置缓存，最后重新启用保护。");
                        return;
                    }
                    if (typeChanged) CheckResult(Uwf.SetOverlayType(activeType == 1), fails);
                    if (sizeChanged) CheckResult(Uwf.SetOverlaySize(aSize), fails);
                    if (warnChanged) CheckResult(Uwf.SetOverlayWarning(aWarn), fails);
                    if (critChanged) CheckResult(Uwf.SetOverlayCritical(aCrit), fails);
                    if (!typeChanged && !sizeChanged && !warnChanged && !critChanged)
                        Log.Info("缓存设置与当前一致，未重复提交。");
                    // 两套参数分别记住：以后切到另一种时用各自配置的值
                    if (_settings.RamSizeMb != dlg.RamSizeMb || _settings.RamWarnMb != dlg.RamWarnMb || _settings.RamCritMb != dlg.RamCritMb ||
                        _settings.DiskSizeMb != dlg.DiskSizeMb || _settings.DiskWarnMb != dlg.DiskWarnMb || _settings.DiskCritMb != dlg.DiskCritMb)
                    {
                        _settings.RamSizeMb = dlg.RamSizeMb; _settings.RamWarnMb = dlg.RamWarnMb; _settings.RamCritMb = dlg.RamCritMb;
                        _settings.DiskSizeMb = dlg.DiskSizeMb; _settings.DiskWarnMb = dlg.DiskWarnMb; _settings.DiskCritMb = dlg.DiskCritMb;
                        SettingsStore.Save(_settings);
                    }
                }
                if (dlg.WantEnableProtection)
                    CheckResult(Uwf.EnableProtection(), fails);
                // 只开过滤器不加保护列表 = 什么都不会还原：同一轮把系统盘排进保护，一次重启全部生效
                if (dlg.WantEnableProtection || dlg.WantProtectVolume)
                {
                    if (!_state.HasProtectedVolume && !_state.HasProtectedVolumeNext)
                    {
                        string sys = SystemVolumeLetter();
                        CheckResult(Uwf.ProtectVolume(sys), fails);
                        Log.Info("系统盘 " + sys + " 不在保护列表，已一并排队保护（重启后生效）。");
                    }
                }
            }
            finally
            {
                Cursor = System.Windows.Input.Cursors.Arrow;
            }

            if (fails.Length > 0)
            {
                Log.Error("启用保护 / 缓存设置失败：" + fails);
                Wui.Message(this, "部分失败", "有设置没有成功：\r\n\r\n" + fails +
                    "\r\n提示：从内存缓存切换到磁盘缓存时，系统要求当前会话 UWF 已关闭——可以先「关闭保护」并重启，再回来设置。" +
                    "\r\n\r\n未成功的设置不会生效。");
                ReloadState(false);
                return;
            }

            Log.Info("已应用缓存设置：生效类型 " + (activeType == 1 ? "磁盘 DISK" : "内存 RAM") +
                     "（上限 " + aSize + " MB · 警告 " + aWarn + " · 严重 " + aCrit + "）；" +
                     "内存配置 " + dlg.RamSizeMb + "/" + dlg.RamWarnMb + "/" + dlg.RamCritMb +
                     " · 磁盘配置 " + dlg.DiskSizeMb + "/" + dlg.DiskWarnMb + "/" + dlg.DiskCritMb + " MB" +
                     (dlg.WantEnableProtection ? "，并排队启用保护" : "") +
                     ((dlg.WantEnableProtection || dlg.WantProtectVolume) ? "，系统盘已排入保护列表" : "") + "。");
            ReloadState(false);
            string done = (dlg.WantEnableProtection || dlg.WantProtectVolume)
                ? "设置已提交。\r\n\r\n重启一次后：过滤器开启，系统盘开始受保护，状态会变成「已开启」。\r\n\r\n现在重启吗？"
                : "设置已提交，需要重启一次才生效。\r\n\r\n现在重启吗？";
            if (Wui.Confirm(this, "完成", done))
            {
                UwfResult r = Uwf.RestartNow();
                if (!r.Ok)
                    Wui.Message(this, "提示", "重启命令没有成功，请手动重启。\r\n\r\n" + r.All);
            }
        }

        // TODO(W5)：WarnDialog 迁移后恢复强提醒
        private void DoEnterServicingMode()
        {
            if (!_state.Installed) return;
            if (_state.ServicingCurrent)
            {
                Wui.Message(this, "已经在维修模式", "这台电脑现在就在维修模式里。\r\n\r\nWindows 更新全部装完后，再点「退出维修模式」。");
                return;
            }
            if (!Wui.Warn(this, "进入维修模式（仅 Windows 更新用）",
                "进入维修模式后本机会重启，并自动检查 Windows 更新",
                "维修模式是微软专门留给 Windows 更新的模式：进去后本机会重启并自动检查更新，期间 **UWF 不还原**。\r\n\r\n" +
                "必须等这台机器（以及机房里所有电脑）的 Windows 更新 **全部安装完成**，才能退出。装软件、改设置 **不要** 用它。\r\n\r\n" +
                "更新装到一半就退出、断电或强制重启，机器会停在“正在配置更新”，**甚至黑屏进不了桌面**。",
                "我已确认这台机器要进入维修模式", "确认进入维修模式", true))
            {
                return;
            }
            UwfResult r = Uwf.EnterServicing();
            if (!r.Ok)
            {
                Log.Error("进入维修模式失败：" + r.All);
                Wui.Message(this, "失败", "进入维修模式失败：\r\n\r\n" + (string.IsNullOrEmpty(r.All) ? r.Command : r.All));
                ReloadState(false);
                return;
            }
            Log.Info("已进入维修模式（仅 Windows 更新用），本机将自动重启。");
            Wui.Message(this, "维修模式",
                "已进入维修模式，本机会自动重启并开始检查更新。\r\n\r\n" +
                "更新没装完之前不要退出维修模式，也不要断电；全部装完后再回来点「退出维修模式」。");
            ReloadState(false);
        }

        private void DoLeaveServicingMode()
        {
            if (!_state.Installed) return;
            if (!Wui.Warn(this, "退出维修模式",
                "退出前必须确认 Windows 更新已经全部装完",
                "退出前必须确认这台机器（以及机房里所有电脑）的 Windows 更新 **已经全部装完**。\r\n" +
                "更新没装完就退出并重启，会停在“正在配置更新”，**甚至黑屏**。\r\n\r\n" +
                "重启过程中不要断电、不要反复重启，耐心等它自己回到桌面。",
                "我已确认所有机器的 Windows 更新已经全部装完", "确认退出维修模式", true))
            {
                return;
            }
            UwfResult r = Uwf.LeaveServicing();
            if (!r.Ok)
            {
                Log.Error("退出维修模式失败：" + r.All);
                Wui.Message(this, "失败", "退出维修模式失败：\r\n\r\n" + (string.IsNullOrEmpty(r.All) ? r.Command : r.All));
                ReloadState(false);
                return;
            }
            Log.Info("已退出维修模式，等待重启恢复保护。");
            Wui.Message(this, "退出维修模式",
                "已退出维修模式，本机会重启并恢复 UWF 保护。\r\n\r\n" +
                "重启过程中不要断电、不要反复重启；如果卡在“正在配置更新”，耐心等它自己完成。");
            ReloadState(false);
        }

        // ------------------------------------------------------------------ 机房模型

        private void LoadFleet()
        {
            _settings = SettingsStore.Load();
            _fleet = FleetStore.Load();
            _byName.Clear();
            foreach (Machine m in _fleet) _byName[m.Name] = m;
            UpdateHeader();
        }

        public void SaveFleet()
        {
            FleetStore.Save(_fleet);
        }

        // ------------------------------------------------------------------ 输入框

        private string WuiPrompt(string title, string label, string text)
        {
            return Wui.Prompt(this, title, label, text);
        }

        // ------------------------------------------------------------------ 等待遮罩（正式版见 Wui.Dialogs.cs 的 WaitWindow）

        private WaitWindow ShowWait(string title, string text)
        {
            WaitWindow w = new WaitWindow(title, text, 0, null);
            Wui.Center(w, IsVisible ? this : null);
            return w;
        }

        private WaitWindow ShowWait(string title, string text, int total, Action onCancel)
        {
            WaitWindow w = new WaitWindow(title, text, total, onCancel);
            Wui.Center(w, IsVisible ? this : null);
            return w;
        }
    }
}
