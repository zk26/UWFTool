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

            // ---------------- 功能说明卡
            StackPanel sBody;
            Border src = Wui.Card("把程序快捷到学生机桌面", out sBody, null);
            TextBlock tip = Wui.Wrap(Wui.Text(
                "学生机上已经装好的程序（或已经存在的文件 / 目录），可以一键在公共桌面创建快捷方式。" +
                "例如学生机装了 Python，扫描后从列表里选它，就能把 IDLE / 主程序快捷到桌面，不用自己去翻安装目录。" +
                "也可以直接填学生机上的完整路径（exe 或文件夹），可带启动参数。",
                Wui.SizeBody, false, Wui.KText));
            tip.LineHeight = 20;
            tip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            sBody.Children.Add(tip);

            TextBlock tip2 = Wui.Wrap(Wui.Text(
                "快捷方式写到公共桌面（C:\\Users\\Public\\Desktop），所有账号都能看到。" +
                "创建走 6 阶段流程：关闭还原 → 重启 → 等待在线 → 创建快捷方式 → 恢复还原 → 重启生效——" +
                "桌面在还原保护范围内，保护关闭期间写入的快捷方式重启后才会保留。" +
                "如果保护本来就是关的（刚做过其它批量操作），前几步会自动跳过，直接创建。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip2.LineHeight = 18;
            sBody.Children.Add(tip2);
            AddCard(stack, src);

            // ---------------- 执行流程（扫描、选程序、勾机器、进度都在流程面板里）
            _scFlow = new WInstallWizard(this, _settings, TargetFor, false, true);
            stack.Children.Add(_scFlow);   // 加整个向导控件（Body 已是它的逻辑子元素，不能重复挂到页面）
            return page;
        }
    }
}
