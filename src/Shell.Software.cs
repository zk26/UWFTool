using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace UwfTeacher
{
    // 「更多功能 / 安装软件」「更多功能 / 卸载软件」：6 阶段流程面板直接嵌在页面里。
    // 原来这两个入口在机房总览的按钮上（弹窗向导），现在统一搬进更多功能，
    // 机房总览只保留暂停 / 恢复还原、重启 / 关机等直接操作。
    public partial class WShell
    {
        private WInstallWizard _installFlow;
        private WUninstallWizard _uninstallFlow;

        private Grid BuildInstallFleetPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _installFlow = new WInstallWizard(this, _settings, TargetFor, false, false);
            // 进度状态横幅：单独一张卡放最前面（与其他功能页一致）
            AddCard(stack, StatusBanner(_installFlow.StatusRow));
            stack.Children.Add(_installFlow);   // 加整个向导控件（Body 已是它的逻辑子元素，不能重复挂到页面）
            return page;
        }

        private Grid BuildUninstallFleetPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            _uninstallFlow = new WUninstallWizard(this, _settings, TargetFor);
            // 进度状态横幅：单独一张卡放最前面（与其他功能页一致）
            AddCard(stack, StatusBanner(_uninstallFlow.StatusRow));
            stack.Children.Add(_uninstallFlow);
            return page;
        }

        /// <summary>切到批量流程页时刷新候选机器：机房总览勾了机器就带勾选的，否则带全量（默认不预选）。</summary>
        private void RefreshFlowPages()
        {
            List<Machine> checkedM = CheckedMachines();
            bool pre = checkedM.Count > 0;
            List<Machine> list = pre ? new List<Machine>(checkedM) : new List<Machine>(_fleet);
            if (_wpFlow != null) _wpFlow.SetCandidates(list, pre);
            if (_scFlow != null) _scFlow.SetCandidates(list, pre);
            if (_installFlow != null) _installFlow.SetCandidates(list, pre);
            if (_uninstallFlow != null) _uninstallFlow.SetCandidates(list, pre);
            if (_ipFlow != null) _ipFlow.SetCandidates(list, pre);
            if (_drvFlow != null) _drvFlow.SetCandidates(list, pre);
            if (_cmdPage != null) _cmdPage.SetCandidates(list, pre);
            if (_cleanFlow != null) _cleanFlow.SetCandidates(list, pre);
        }
    }
}
