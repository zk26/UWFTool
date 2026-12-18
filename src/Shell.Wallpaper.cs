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
    // 并在学生机已登录的桌面会话里立即生效。6 阶段流程面板直接嵌在页面里
    //（与安装/卸载同一套 WInstallWizard 流程），壁纸只在页面里选一次。
    public partial class WShell
    {
        private TextBox _wpPath;
        private Wui.Dropdown _wpStyle;
        private Image _wpPreview;
        private TextBlock _wpPreviewErr;
        private WInstallWizard _wpFlow;

        private Grid BuildWallpaperPage()
        {
            Grid page = new Grid();
            StackPanel stack = PageStack();
            page.Children.Add(Wui.Scroll(stack));

            // ---------------- 执行状态卡（本页没有标题位，单独加一张醒目的进度卡在最前面）
            _wpFlow = new WInstallWizard(this, _settings, TargetFor, true, false);
            _wpFlow.WallpaperPathProvider = delegate { return _wpPath.Text; };
            _wpFlow.WallpaperStyleProvider = delegate { return _wpStyle.SelectedIndex; };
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

            // ---------------- 执行流程（6 阶段，与安装/卸载共用；壁纸用上面卡片里的选择）
            // 流程执行期间：壁纸来源卡一起变灰，避免执行中改路径/适应方式
            _wpFlow.RunningChanged = delegate(bool running) { src.IsEnabled = !running; };
            stack.Children.Add(_wpFlow);   // 加整个向导控件（Body 已是它的逻辑子元素，不能重复挂到页面）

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
            _settings.WallpaperPath = dlg.FileName;
            SettingsStore.Save(_settings);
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
    }
}
