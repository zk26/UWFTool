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

            StackPanel sBody;
            Border src = Wui.Card("把软件批量装进学生机（重启后不丢）", out sBody, null);
            TextBlock tip = Wui.Wrap(Wui.Text(
                "选好安装包（或便携版目录）、勾好机器，点「开始安装」自动执行 6 个阶段：关闭还原 → 重启 → 等待在线 → 分发安装 → 恢复还原 → 重启生效。" +
                "软件在保护关闭期间装进磁盘，重启还原后仍然保留。安装包参数自动识别（Inno / NSIS / MSI 静默安装）。",
                Wui.SizeBody, false, Wui.KText));
            tip.LineHeight = 20;
            tip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            sBody.Children.Add(tip);

            TextBlock tip2 = Wui.Wrap(Wui.Text(
                "如果保护本来就是关的（刚做过其它批量操作），前几步会自动跳过，直接安装；" +
                "最后一步会问你是「现在重启」还是「一会重启」——选一会重启可以接着做其它操作，做完到机房总览统一重启。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip2.LineHeight = 18;
            sBody.Children.Add(tip2);
            AddCard(stack, src);

            _installFlow = new WInstallWizard(this, _settings, TargetFor, false, false);
            stack.Children.Add(_installFlow);   // 加整个向导控件（Body 已是它的逻辑子元素，不能重复挂到页面）
            return page;
        }

        private Grid BuildUninstallFleetPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            StackPanel sBody;
            Border src = Wui.Card("批量卸载学生机上的软件", out sBody, null);
            TextBlock tip = Wui.Wrap(Wui.Text(
                "先扫描勾选机器上已安装的程序（读卸载注册表），勾选要卸载的，点「开始卸载」自动执行 6 个阶段：关闭还原 → 重启 → 等待在线 → 远程卸载 → 恢复还原 → 重启生效。" +
                "也支持直接删除学生机上的便携版目录。",
                Wui.SizeBody, false, Wui.KText));
            tip.LineHeight = 20;
            tip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            sBody.Children.Add(tip);

            TextBlock tip2 = Wui.Wrap(Wui.Text(
                "如果保护本来就是关的（刚做过其它批量操作），前几步会自动跳过，直接卸载；" +
                "最后一步会问你是「现在重启」还是「一会重启」——选一会重启可以接着做其它操作，做完到机房总览统一重启。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip2.LineHeight = 18;
            sBody.Children.Add(tip2);
            AddCard(stack, src);

            _uninstallFlow = new WUninstallWizard(this, _settings, TargetFor);
            stack.Children.Add(_uninstallFlow);
            return page;
        }

        /// <summary>切到这四个流程页时刷新候选机器：机房总览勾了机器就带勾选的，否则带全量（默认不预选）。</summary>
        private void RefreshFlowPages()
        {
            List<Machine> checkedM = CheckedMachines();
            bool pre = checkedM.Count > 0;
            List<Machine> list = pre ? new List<Machine>(checkedM) : new List<Machine>(_fleet);
            if (_wpFlow != null) _wpFlow.SetCandidates(list, pre);
            if (_scFlow != null) _scFlow.SetCandidates(list, pre);
            if (_installFlow != null) _installFlow.SetCandidates(list, pre);
            if (_uninstallFlow != null) _uninstallFlow.SetCandidates(list, pre);
        }
    }
}
