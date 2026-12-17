using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // 「其他 / 关于」：项目介绍、作者介绍、赞赏码。赞赏完全自愿，不影响任何功能。
    public partial class WShell
    {
        private Grid BuildAboutPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 项目介绍
            StackPanel pBody;
            Border pCard = Wui.Card("项目介绍", out pBody, null);
            TextBlock p1 = Wui.Wrap(Wui.Text(
                "UWF 教师控制台（UWFtool）是一款面向学校机房的开源免费管理工具，为装机了 UWF 磁盘还原的教师机提供一站式管理：" +
                "机房总览统一查看保护状态、批量暂停 / 恢复还原、重启关机，母盘放行检查、排除管理、磁盘与缓存清理，" +
                "以及装软件、卸软件、换壁纸、创建快捷图标四项批量操作（自动走关保护 → 重启 → 执行 → 恢复还原的完整流程）。",
                Wui.SizeBody, false, Wui.KText));
            p1.LineHeight = 20;
            pBody.Children.Add(p1);
            TextBlock p2 = Wui.Wrap(Wui.Text(
                "本软件以 GPLv2 协议开源，不收集、不上传任何数据，所有配置只保存在教师机本机。" +
                "最新版本在 GitHub Releases 与作者主页保持同步发布。",
                Wui.SizeBody, false, Wui.KTextMut));
            p2.LineHeight = 20;
            p2.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            pBody.Children.Add(p2);
            StackPanel repoRow = Wui.HStack();
            repoRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton gh = Wui.Button("GitHub 仓库");
            gh.Click += delegate { OpenUrl("https://github.com/zk26/UWFTool"); };
            repoRow.Children.Add(gh);
            WinButton rel = Wui.Button("下载最新版");
            rel.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            rel.Click += delegate { OpenUrl("https://github.com/zk26/UWFTool/releases"); };
            repoRow.Children.Add(rel);
            TextBlock ver = Wui.Text("当前版本 v" + ShortVersion, Wui.SizeCap, false, Wui.KTextMut);
            ver.VerticalAlignment = VerticalAlignment.Center;
            ver.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            repoRow.Children.Add(ver);
            pBody.Children.Add(repoRow);
            AddCard(stack, pCard);

            // ---------------- 作者介绍
            StackPanel aBody;
            Border aCard = Wui.Card("作者", out aBody, null);
            TextBlock a1 = Wui.Wrap(Wui.Text(
                "小可（ZKe²⁶）——一线机房教师，写工具解决自己机房里的实际问题，也把这些工具分享给同行。" +
                "UWFtool 的每一次更新都来自真实机房场景的反馈，欢迎通过 GitHub Issues 提问题和建议。",
                Wui.SizeBody, false, Wui.KText));
            a1.LineHeight = 20;
            aBody.Children.Add(a1);
            StackPanel linkRow = Wui.HStack();
            linkRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            WinButton home = Wui.Button("作者主页：ikee002.top");
            home.Click += delegate { OpenUrl("https://ikee002.top"); };
            linkRow.Children.Add(home);
            WinButton gh2 = Wui.Button("GitHub：@zk26");
            gh2.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            gh2.Click += delegate { OpenUrl("https://github.com/zk26"); };
            linkRow.Children.Add(gh2);
            aBody.Children.Add(linkRow);
            AddCard(stack, aCard);

            // ---------------- 赞赏
            StackPanel dBody;
            Border dCard = Wui.Card("请作者喝奶茶", out dBody, null);
            TextBlock d1 = Wui.Wrap(Wui.Text(
                "如果这个工具帮到了你，欢迎扫码请作者喝一杯奶茶。赞赏完全自愿，软件全部功能不受任何影响——" +
                "不赞赏也一样免费、一样完整。",
                Wui.SizeBody, false, Wui.KTextMut));
            d1.LineHeight = 20;
            dBody.Children.Add(d1);
            Border qrWrap = new Border();
            qrWrap.HorizontalAlignment = HorizontalAlignment.Center;
            qrWrap.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            qrWrap.CornerRadius = new CornerRadius(10);
            qrWrap.BorderThickness = new Thickness(1);
            qrWrap.SetResourceReference(Border.BorderBrushProperty, Wui.KBorder);
            qrWrap.SetResourceReference(Border.BackgroundProperty, Wui.KCardSub);
            Image qr = new Image();
            qr.Width = 240;
            qr.Margin = new Thickness(6);
            qr.Source = DonateSource();
            qrWrap.Child = qr;
            dBody.Children.Add(qrWrap);
            TextBlock d2 = Wui.Text("微信扫码 · ZKe²⁶ 的赞赏码", Wui.SizeCap, false, Wui.KTextMut);
            d2.HorizontalAlignment = HorizontalAlignment.Center;
            d2.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            dBody.Children.Add(d2);
            AddCard(stack, dCard);

            return page;
        }

        private static ImageSource DonateSource()
        {
            try
            {
                System.Reflection.Assembly asm = typeof(WShell).Assembly;
                using (Stream s = asm.GetManifestResourceStream("donate.jpg"))
                {
                    if (s == null) return null;
                    BitmapImage img = new BitmapImage();
                    img.BeginInit();
                    img.StreamSource = s;
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.DecodePixelWidth = 480;   // 显示 240px，解码到 2 倍即可，省内存
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch { return null; }
        }

        private void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception ex) { Wui.Message(this, "打不开链接", url + "\r\n\r\n" + ex.Message); }
        }
    }
}
