using System;
using System.Windows;
using System.Windows.Controls;

namespace UwfTeacher
{
    // 「更多功能 / 创建快捷图标」：6 阶段流程面板直接嵌在页面里（与安装/卸载同一套 WInstallWizard 流程）。
    // 选程序（含开始菜单里的子工具如 IDLE）、填路径、扫描、执行都在本页完成。
    public partial class WShell
    {
        private WInstallWizard _scFlow;

        private Grid BuildShortcutPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            _scFlow = new WInstallWizard(this, _settings, TargetFor, false, true);
            AddCard(stack, StatusBanner(_scFlow.StatusRow));

            // ---------------- 执行流程（扫描、选程序、勾机器、进度都在流程面板里）
            stack.Children.Add(_scFlow);   // 加整个向导控件（Body 已是它的逻辑子元素，不能重复挂到页面）
            return page;
        }
    }
}
