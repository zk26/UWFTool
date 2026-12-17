using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // 「更多功能 / 创建快捷图标」入口页：真正的选程序、扫描与执行在快捷方式向导里
    //（与安装向导同一套 6 阶段流程——桌面在 C 盘受 UWF 保护，关还原期间写入才能重启后保留）。
    public partial class WShell
    {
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
                "创建走与安装相同的 6 阶段流程：关闭还原 → 重启 → 等待在线 → 创建快捷方式 → 恢复还原 → 重启生效——" +
                "桌面在还原保护范围内，保护关闭期间写入的快捷方式重启后才会保留。" +
                "「从已安装程序选」需要先扫描：工具读取学生机的卸载注册表，只列出带主程序路径的程序。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip2.LineHeight = 18;
            sBody.Children.Add(tip2);
            AddCard(stack, src);

            // ---------------- 目标机器卡
            StackPanel tBody;
            Border tgt = Wui.Card("目标机器", out tBody, null);
            TextBlock tTip = Wui.Wrap(Wui.Text(
                "对「机房总览」里勾选的机器执行；没有勾选就在向导里重新挑。哪台机器上没装对应程序会在日志里明确报错，不影响其它机器。",
                Wui.SizeBody, false, Wui.KTextMut));
            tTip.LineHeight = 20;
            tTip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            tBody.Children.Add(tTip);
            AddCard(stack, tgt);

            // ---------------- 打开向导
            Grid gorow = new Grid();
            gorow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gorow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            WinButton go = Wui.PrimaryButton("打开创建快捷方式向导");
            go.Padding = new Thickness(20, 7, 20, 8);
            go.Click += delegate { OpenShortcutWizard(); };
            gorow.Children.Add(go);
            TextBlock goHint = Wui.Text("在向导里勾机器、选程序或填路径，点「开始创建」自动执行全程。",
                Wui.SizeTiny, false, Wui.KTextMut);
            goHint.VerticalAlignment = VerticalAlignment.Center;
            goHint.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            Grid.SetColumn(goHint, 1);
            gorow.Children.Add(goHint);
            stack.Children.Add(gorow);
            return page;
        }

        private void OpenShortcutWizard()
        {
            List<Machine> targets = CheckedMachines();
            bool pre = targets.Count > 0;
            if (!pre) targets = new List<Machine>(_fleet);
            if (targets.Count == 0)
            {
                Wui.Message(this, "提示", "机器清单还是空的：请先到「机器清单」页添加学生机。");
                return;
            }
            WInstallWizard wiz = WInstallWizard.ForShortcut(targets, _settings, TargetFor, pre);
            wiz.Owner = this;
            wiz.ShowDialog();
        }
    }
}
