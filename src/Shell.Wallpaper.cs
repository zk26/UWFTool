using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // 「更多功能 / 换壁纸」：把教师机上的一张图片批量分发到学生机，
    // 并在学生机已登录的桌面会话里立即生效（计划任务 + Interactive 令牌，见 Remote.SetWallpaper）。
    public partial class WShell
    {
        private TextBox _wpPath;
        private Wui.Dropdown _wpStyle;
        private Image _wpPreview;
        private TextBlock _wpPreviewErr;

        private Grid BuildWallpaperPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 壁纸来源卡
            StackPanel sBody;
            Border src = Wui.Card("壁纸来源", out sBody, null);
            TextBlock tip = Wui.Wrap(Wui.Text(
                "选一张教师机上的图片，批量分发到学生机并立即生效。适应方式决定图片怎样铺满屏幕。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip.LineHeight = 17;
            tip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            sBody.Children.Add(tip);

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _wpPath = Wui.Input();
            _wpPath.Text = _settings.WallpaperPath ?? "";
            Grid.SetColumn(_wpPath, 0);
            row.Children.Add(_wpPath);
            WinButton browse = Wui.Button("浏览…");
            browse.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            Grid.SetColumn(browse, 1);
            browse.Click += delegate { PickWallpaperImage(); };
            row.Children.Add(browse);
            sBody.Children.Add(row);

            // 预览：等比缩到高 150px，加载失败给一行提示
            Grid pvRow = new Grid();
            pvRow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            pvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border pvWrap = new Border();
            pvWrap.CornerRadius = new CornerRadius(6);
            pvWrap.Padding = new Thickness(1);
            pvWrap.SetResourceReference(Border.BackgroundProperty, Wui.KBorder);
            pvWrap.VerticalAlignment = VerticalAlignment.Top;
            _wpPreview = new Image();
            _wpPreview.MaxHeight = 150;
            _wpPreview.MaxWidth = 300;
            _wpPreview.Stretch = Stretch.Uniform;
            _wpPreview.Margin = new Thickness(4);
            pvWrap.Child = _wpPreview;
            Grid.SetColumn(pvWrap, 0);
            pvRow.Children.Add(pvWrap);
            _wpPreviewErr = Wui.Wrap(Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut));
            _wpPreviewErr.VerticalAlignment = VerticalAlignment.Center;
            _wpPreviewErr.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            _wpPreviewErr.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_wpPreviewErr, 1);
            pvRow.Children.Add(_wpPreviewErr);
            sBody.Children.Add(pvRow);

            // 适应方式
            Grid srow = new Grid();
            srow.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            srow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock sl = Wui.Text("适应方式", Wui.SizeBody, false, Wui.KText);
            sl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sl, 0);
            srow.Children.Add(sl);
            _wpStyle = new Wui.Dropdown();
            _wpStyle.Items = new string[]
            {
                "填充（铺满屏幕，比例不变，可能裁掉边缘）",
                "适应（完整显示，比例不变，可能留黑边）",
                "拉伸（铺满屏幕，比例可能变形）",
                "居中（按原图大小，四周可能露底）",
                "平铺（小图重复铺满屏幕）"
            };
            _wpStyle.SetIndex(0);
            _wpStyle.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _wpStyle.Width = 420;
            _wpStyle.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(_wpStyle, 1);
            srow.Children.Add(_wpStyle);
            sBody.Children.Add(srow);
            AddCard(stack, src);

            // ---------------- 目标机器卡
            StackPanel tBody;
            Border tgt = Wui.Card("目标机器", out tBody, null);
            TextBlock tTip = Wui.Wrap(Wui.Text(
            "对「机房总览」里勾选的机器执行；没有勾选就发给清单里的全部机器。" +
            "每台机器会通过共享把图片复制过去，再在已登录用户的桌面会话里生效，" +
            "机器上要能登录学生机账号且该账号已登录桌面。" +
            "UWF 保护中的机器重启还原后壁纸会消失；想保留就先「暂停还原」再设置。",
            Wui.SizeBody, false, Wui.KTextMut));
            tTip.LineHeight = 20;
            tTip.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            tBody.Children.Add(tTip);
            AddCard(stack, tgt);

            // ---------------- 执行
            Grid gorow = new Grid();
            gorow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gorow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            WinButton go = Wui.PrimaryButton("分发壁纸");
            go.Padding = new Thickness(20, 7, 20, 8);
            go.Click += delegate { ApplyWallpaper(); };
            Grid.SetColumn(go, 0);
            gorow.Children.Add(go);
            TextBlock goHint = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut);
            goHint.VerticalAlignment = VerticalAlignment.Center;
            goHint.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            goHint.Text = "";
            Grid.SetColumn(goHint, 1);
            gorow.Children.Add(goHint);
            stack.Children.Add(gorow);

            if (_wpPath.Text.Trim().Length > 0) LoadWallpaperPreview(_wpPath.Text.Trim());
            return page;
        }

        private void PickWallpaperImage()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择壁纸图片";
            dlg.Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif|所有文件|*.*";
            string cur = _wpPath.Text.Trim();
            if (cur.Length > 0 && File.Exists(cur))
            {
                try { dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
            }
            bool? ok = dlg.ShowDialog(this);
            if (ok != true) return;
            _wpPath.Text = dlg.FileName;
            LoadWallpaperPreview(dlg.FileName);
        }

        private void LoadWallpaperPreview(string path)
        {
            _wpPreviewErr.Visibility = Visibility.Collapsed;
            _wpPreview.Source = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _wpPreviewErr.Text = "文件不存在，请重新选择。";
                _wpPreviewErr.Visibility = Visibility.Visible;
                return;
            }
            try
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;   // 加载完就释放文件句柄，不影响后面分发
                bmp.UriSource = new Uri(path);
                bmp.DecodePixelWidth = 320;                    // 预览用，不用整张解进内存
                bmp.EndInit();
                bmp.Freeze();
                _wpPreview.Source = bmp;
            }
            catch
            {
                _wpPreviewErr.Text = "这个文件不是 Windows 能显示的图片，换一张试试。";
                _wpPreviewErr.Visibility = Visibility.Visible;
            }
        }

        private static string WallpaperStyleKey(int index)
        {
            switch (index)
            {
                case 1: return "fit";
                case 2: return "stretch";
                case 3: return "center";
                case 4: return "tile";
                default: return "fill";
            }
        }

        private void ApplyWallpaper()
        {
            string img = _wpPath.Text.Trim();
            if (img.Length == 0 || !File.Exists(img))
            {
                Wui.Message(this, "提示", "请先选择一张教师机上存在的图片文件。");
                return;
            }
            string ext = (Path.GetExtension(img) ?? "").ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".bmp" && ext != ".gif")
            {
                Wui.Message(this, "提示", "只支持 jpg / png / bmp / gif 图片文件。");
                return;
            }
            string style = WallpaperStyleKey(_wpStyle.SelectedIndex);

            List<Machine> targets = CheckedMachines();
            if (targets.Count == 0) targets = new List<Machine>(_fleet);
            if (targets.Count == 0)
            {
                Wui.Message(this, "提示", "机器清单还是空的：请先到「机器清单」页添加学生机。");
                return;
            }

            if (!Wui.Confirm(this, "分发壁纸",
                "把《" + Path.GetFileName(img) + "》设为 " + targets.Count + " 台机器的桌面壁纸？\r\n\r\n" +
                "执行中每台机器会复制图片并在已登录的桌面会话里立即生效。")) return;

            _settings.WallpaperPath = img;
            SettingsStore.Save(_settings);

            RunBatchAction(targets, "换壁纸", delegate(Machine m)
            {
                UwfResult rr = Remote.SetWallpaper(TargetFor(m), img, style, 150000, delegate { return _closed; });
                if (rr.ExitCode == 0 && rr.StdErr.Length == 0)
                {
                    m.StatusText = "已换壁纸";
                    m.LastError = "";
                }
                else
                {
                    m.StatusText = "失败";
                    m.LastError = rr.StdErr;
                }
            });
        }
    }
}
