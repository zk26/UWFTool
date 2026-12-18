using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace UwfTeacher
{
    // ---------------------------------------------------------------- 窗体框架 / 弹窗 / Toast / 下拉选择
    public static partial class Wui
    {
        /// <summary>
        /// 给窗体套壳：无边框 + 投影 + 圆角卡 + 自绘标题栏（拖动 / 关闭键）。
        /// body 为窗体内容区（窗体自己往里填）。height<=0 时高度自适应内容。
        /// shadow=false 用于大窗（主窗/向导）：非透明无边框，去掉软件阴影——
        /// 分层窗口 + BlurRadius 26 的 DropShadowEffect 会让整窗每帧 CPU 合成，大窗很卡。
        /// </summary>
        public static void Frame(Window w, string title, out Grid body, double width, double height,
                                 bool resizable, bool shadow = true, bool whiteBg = false)
        {
            w.WindowStyle = WindowStyle.None;
            w.Width = width;
            if (height > 0) w.Height = height;
            else w.SizeToContent = SizeToContent.WidthAndHeight;
            // 小屏 / 高缩放：窗比工作区还大时会被系统裁切（常见右/下边缘出屏），显示前收紧
            w.SourceInitialized += delegate
            {
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                if (w.Width > waW) w.Width = Math.Max(480, waW - 8);
                if (w.Height > waH) w.Height = Math.Max(360, waH - 8);
            };
            if (resizable)
            {
                w.ResizeMode = ResizeMode.CanResize;
                w.MinWidth = Math.Max(640, width - 160);
                if (height > 0) w.MinHeight = Math.Max(480, height - 160);
            }
            else
            {
                w.ResizeMode = ResizeMode.NoResize;
            }

            // 外层：留出投影边距；内层：圆角卡片
            Grid root = new Grid();
            Border card = new Border();
            card.CornerRadius = new CornerRadius(Radius.Card + 2);
            card.BorderThickness = new Thickness(1);
            // 弹窗永远实底：卡片透明度开了背景图后 KCard 会变半透明，弹窗会被透花（关闭确认、扫描弹窗等）
            // whiteBg：部分弹窗要求纯白底（关闭确认、等待进度）；暗色主题仍走 KCardSub，白底会晃眼
            if (whiteBg && !Dark) card.Background = Brushes.White;
            else card.SetResourceReference(Border.BackgroundProperty, KCardSub);
            card.SetResourceReference(Border.BorderBrushProperty, KBorder);

            if (shadow)
            {
                w.AllowsTransparency = true;
                w.Background = Brushes.Transparent;
                Border sh = new Border();
                sh.Margin = new Thickness(14);
                sh.CornerRadius = new CornerRadius(Radius.Card + 2);
                sh.Background = Brushes.Transparent;
                DropShadowEffect effect = new DropShadowEffect();
                effect.BlurRadius = 26;
                effect.ShadowDepth = 0;
                effect.Opacity = Dark ? 0.55 : 0.22;
                effect.Color = Colors.Black;
                sh.Effect = effect;
                w.Tag = effect;   // 换主题时窗体自己调透明度
                root.Children.Add(sh);
                card.Margin = new Thickness(14);
            }
            else
            {
                w.AllowsTransparency = false;
            }
            root.Children.Add(card);

            Grid inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            card.Child = inner;

            // 标题栏：可拖动区 + 标题 + 关闭键
            Grid bar = new Grid();
            bar.SetValue(Grid.RowProperty, 0);
            bar.Background = Brushes.Transparent;
            bar.MouseLeftButtonDown += delegate
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    try { w.DragMove(); } catch { }
                }
            };
            StackPanel brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            brand.Margin = new Thickness(Wui.Space.Xl, 0, 0, 0);
            brand.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement logo = AppLogo(20);
            brand.Children.Add(logo);
            TextBlock tt = Text(title, SizeBody, true, KText);
            tt.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            brand.Children.Add(tt);
            bar.Children.Add(brand);

            Button close = GhostButton("");
            close.Padding = new Thickness(0);   // 基础样式默认 Padding(14,7) 会把 36px 按钮里的图标裁成半个
            close.Width = 36;
            close.Height = 30;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Center;
            close.Margin = new Thickness(0, 0, 8, 0);
            Path closeIcon = Icon("x", KTextMut, 14);
            close.Content = closeIcon;
            close.Click += delegate { w.Close(); };
            bar.Children.Add(close);
            inner.Children.Add(bar);

            body = new Grid();
            body.SetValue(Grid.RowProperty, 1);
            body.Margin = new Thickness(0, 0, 0, 0);
            inner.Children.Add(body);

            w.Content = root;
            // CaptionHeight=0：拖动走标题栏 MouseLeftButtonDown → DragMove，
            // 避免整条 46px 变成非客户区吃掉内容的鼠标事件
            ApplyChrome(w, 0);
        }

        /// <summary>
        /// 弹窗居中：CenterOwner 在「SizeToContent + AllowsTransparency」下会在内容
        /// 测量前定位，落点会跑偏（常见左上角）；且主窗最大化时 Window.Left/Top
        /// 返回的是还原态坐标，不能直接用。做法：调用时先按预估尺寸放到中心附近
        /// （避免从 (0,0) 闪现），Loaded 后按实测尺寸精调，SizeChanged 时跟随内容
        /// 高度变化保持居中；主窗最大化时按工作区居中。
        /// </summary>
        public static void Center(Window w, Window owner)
        {
            if (owner != null && owner != w) w.Owner = owner;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            // 先按预估尺寸放位（窗口闪现瞬间就在中心附近，而不是左上角）
            double estW = !double.IsNaN(w.Width) && w.Width > 0 ? w.Width : 460;
            double estH = !double.IsNaN(w.Height) && w.Height > 0 ? w.Height : 300;
            PlaceCentered(w, estW, estH);
            w.Loaded += delegate
            {
                PlaceCentered(w, w.ActualWidth, w.ActualHeight);
            };
            w.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                PlaceCentered(w, e.NewSize.Width, e.NewSize.Height);
            };
        }

        /// <summary>把窗口按给定尺寸放到 owner（或工作区）中心。</summary>
        private static void PlaceCentered(Window w, double ww, double hh)
        {
            double ox, oy, ow, oh;
            Window o = w.Owner;
            if (o != null && o.WindowState == WindowState.Normal && o.ActualWidth > 0)
            {
                ox = o.Left;
                oy = o.Top;
                ow = o.ActualWidth;
                oh = o.ActualHeight;
            }
            else
            {
                // owner 不存在 / 最小化 / 最大化：按屏幕工作区居中
                ox = SystemParameters.WorkArea.Left;
                oy = SystemParameters.WorkArea.Top;
                ow = SystemParameters.WorkArea.Width;
                oh = SystemParameters.WorkArea.Height;
            }
            double x = ox + (ow - ww) / 2;
            double y = oy + (oh - hh) / 2;
            if (x < ox) x = ox;
            if (y < oy) y = oy;
            w.Left = Math.Round(x);
            w.Top = Math.Round(y);
        }

        // ---------------------------------------------------------------- 模态消息框（样式化 MessageBox 替代）
        private static bool Ask(Window owner, string title, string text, string okText,
                                bool danger, string cancelText)
        {
            return Ask(owner, title, text, okText, danger, cancelText, false);
        }

        private static bool Ask(Window owner, string title, string text, string okText,
                                bool danger, string cancelText, bool whiteBg)
        {
            Window w = new Window();
            w.Title = title;
            Center(w, owner);
            Grid body;
            Frame(w, title, out body, 460, 0, false, true, whiteBg);
            w.SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Sm, Wui.Space.Xxl, Wui.Space.Xxl);
            TextBlock msg = Wrap(Text(text, SizeBody, false, KText));
            msg.LineHeight = 20;
            p.Children.Add(msg);
            body.Children.Add(p);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            bool ok = false;
            Button cancel = Button(cancelText.Length > 0 ? cancelText : "取消");
            cancel.Padding = new Thickness(16, 7, 16, 7);
            cancel.Click += delegate { w.Close(); };
            Button okBtn = danger ? DangerButton(okText) : PrimaryButton(okText);
            okBtn.Padding = new Thickness(16, 7, 16, 7);
            okBtn.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            okBtn.Click += delegate { ok = true; w.Close(); };
            btns.Children.Add(cancel);
            btns.Children.Add(okBtn);
            p.Children.Add(btns);

            w.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) w.Close();
                if (e.Key == Key.Enter) { ok = true; w.Close(); }
            };
            w.ShowDialog();
            return ok;
        }

        public static bool Confirm(Window owner, string title, string text)
        {
            return Ask(owner, title, text, "确定", false, "取消");
        }

        /// <summary>两个正面选项的二选一弹窗（如「现在重启 / 一会重启」）。关窗 / Esc 算取消（第二个选项）。</summary>
        /// <summary>双选弹窗（左确认右取消的白底样式）：关闭程序 / 退出确认等。</summary>
        public static bool ConfirmChoice(Window owner, string title, string text, string okText, string cancelText)
        {
            return Ask(owner, title, text, okText, false, cancelText, true);
        }

        public static bool ConfirmDanger(Window owner, string title, string text, string okText)
        {
            return Ask(owner, title, text, okText, true, "取消");
        }

        public static void Message(Window owner, string title, string text)
        {
            Ask(owner, title, text, "知道了", false, "");
        }

        // ---------------------------------------------------------------- 单行输入对话框
        /// <summary>返回输入内容；取消返回 null。</summary>
        public static string Prompt(Window owner, string title, string label, string text)
        {
            Window w = new Window();
            Center(w, owner);
            Grid body;
            Frame(w, title, out body, 500, 0, false);
            w.SizeToContent = SizeToContent.Height;

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(Space.Xxl, Space.Sm, Space.Xxl, Space.Xxl);
            TextBlock lab = Wrap(Text(label, SizeBody, false, KText));
            lab.LineHeight = 20;
            p.Children.Add(lab);
            TextBox input = Input(text);
            input.Margin = new Thickness(0, Space.Md, 0, 0);
            p.Children.Add(input);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Space.Lg, 0, 0);
            bool ok = false;
            Button cancel = Button("取消");
            cancel.Padding = new Thickness(16, 7, 16, 7);
            cancel.Click += delegate { w.Close(); };
            Button okBtn = PrimaryButton("确定");
            okBtn.Padding = new Thickness(16, 7, 16, 7);
            okBtn.Margin = new Thickness(Space.Sm, 0, 0, 0);
            okBtn.Click += delegate { ok = true; w.Close(); };
            btns.Children.Add(cancel);
            btns.Children.Add(okBtn);
            p.Children.Add(btns);
            body.Children.Add(p);

            input.Focus();
            input.SelectAll();
            w.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) w.Close();
                if (e.Key == Key.Enter) { ok = true; w.Close(); }
            };
            w.ShowDialog();
            return ok ? input.Text : null;
        }

        // ---------------------------------------------------------------- Toast（底部浮出提示）
        /// <summary>在宿主 Grid 上浮一条提示，2.6 秒后淡出。线程要求：UI 线程。</summary>
        public static void Toast(Grid host, string text, bool error)
        {
            if (host == null) return;
            Border pill = new Border();
            pill.CornerRadius = new CornerRadius(Radius.Control + 2);
            pill.Padding = new Thickness(16, 9, 16, 10);
            pill.HorizontalAlignment = HorizontalAlignment.Center;
            pill.VerticalAlignment = VerticalAlignment.Bottom;
            pill.Margin = new Thickness(0, 0, 0, 28);
            pill.SetResourceReference(Border.BackgroundProperty, error ? KRedSoft : KCard);
            pill.BorderThickness = new Thickness(1);
            pill.SetResourceReference(Border.BorderBrushProperty, error ? KRed : KBorderStrong);
            pill.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = Dark ? 0.5 : 0.18, Color = Colors.Black };
            TextBlock t = Text(text, SizeCap, true, error ? KRed : KText);
            pill.Child = t;
            host.Children.Add(pill);

            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2.6);
            timer.Tick += delegate
            {
                timer.Stop();
                DoubleAnimation fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(240)));
                fade.Completed += delegate { host.Children.Remove(pill); };
                pill.BeginAnimation(UIElement.OpacityProperty, fade);
            };
            timer.Start();
        }

        // ---------------------------------------------------------------- 下拉选择（自绘，替代 WinForms ComboBox）
        public class Dropdown : ContentControl
        {
            private readonly Border _face;
            private readonly TextBlock _label;
            private readonly Popup _popup;
            private Border _popCard;       // 下拉弹层卡片（打开时按选择框宽度撑开）
            private readonly ListBox _list;
            private string[] _items = new string[0];

            public event Action SelectionChanged;
            public Func<int, string> RenderItem;   // 可选：项显示文本的加工（默认原样）

            public Dropdown()
            {
                Grid root = new Grid();

                _face = new Border();
                _face.CornerRadius = new CornerRadius(Radius.Control);
                _face.BorderThickness = new Thickness(1);
                _face.Cursor = Cursors.Hand;
                _face.SetResourceReference(Border.BackgroundProperty, KInputBg);
                _face.SetResourceReference(Border.BorderBrushProperty, KBorder);
                _face.Padding = new Thickness(10, 5, 8, 5);
                root.Children.Add(_face);

                Grid faceGrid = new Grid();
                faceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                faceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _label = Text("", SizeBody, false, KText);
                _label.TextTrimming = TextTrimming.CharacterEllipsis;   // 宽度按最长项固定，超长省略
                Grid.SetColumn(_label, 0);
                faceGrid.Children.Add(_label);
                Path chev = Icon("chevron", KTextMut, 12);
                chev.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(chev, 1);
                faceGrid.Children.Add(chev);
                _face.Child = faceGrid;

                _popup = new Popup();
                _popup.Placement = PlacementMode.Bottom;
                // Popup 没加到可视树时 PlacementTarget 为空，会弹到屏幕左上角；
                // 显式锚到下拉框本体，弹层才会出现在它正下方
                _popup.PlacementTarget = _face;
                _popup.StaysOpen = false;
                _popup.AllowsTransparency = true;
                _popCard = new Border();
                _popCard.Margin = new Thickness(0, 4, 0, 0);
                _popCard.CornerRadius = new CornerRadius(Radius.Control + 2);
                _popCard.BorderThickness = new Thickness(1);
                _popCard.SetResourceReference(Border.BackgroundProperty, KCard);
                _popCard.SetResourceReference(Border.BorderBrushProperty, KBorder);
                _popCard.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 1, Opacity = Dark ? 0.5 : 0.16, Color = Colors.Black };
                // 弹层内四周留白：条目的圆角悬浮块不顶到卡片边上，看着不挤
                _popCard.Padding = new Thickness(4);
                _list = new ListBox();
                _list.Style = null;
                _list.ItemContainerStyle = (Style)Application.Current.Resources["LbItem"];
                _list.SetResourceReference(ListBox.BackgroundProperty, KCard);
                _list.SetResourceReference(ListBox.ForegroundProperty, KText);
                _list.BorderThickness = new Thickness(0);
                _list.MaxHeight = 300;
                _list.PreviewMouseLeftButtonUp += delegate
                {
                    if (_list.SelectedIndex >= 0)
                    {
                        SelectedIndex = _list.SelectedIndex;
                        RefreshLabel();   // 选中后立刻刷新框上文字，否则一直显示旧项
                        ClosePopup();
                        Action h = SelectionChanged;
                        if (h != null) h();
                    }
                };
                _popCard.Child = _list;
                _popup.Child = _popCard;

                _face.MouseLeftButtonUp += delegate
                {
                    if (_popup.IsOpen) ClosePopup();
                    else
                    {
                        _list.SelectedIndex = SelectedIndex;
                        // 弹层宽度跟住选择框（不窄于它），长列表最多 300px 高出滚动条
                        _popCard.MinWidth = Math.Max(0, _face.ActualWidth);
                        _popup.IsOpen = true;
                    }
                };

                Content = root;
            }

            private void ClosePopup()
            {
                _popup.IsOpen = false;
                _face.SetResourceReference(Border.BorderBrushProperty, KBorder);
            }

            public string[] Items
            {
                get { return _items; }
                set
                {
                    _items = value ?? new string[0];
                    _list.Items.Clear();
                    for (int i = 0; i < _items.Length; i++)
                    {
                        string show = _items[i];
                        if (RenderItem != null) show = RenderItem(i);
                        _list.Items.Add(Wrap(Text(show, SizeBody, false, KText)));
                    }
                    if (SelectedIndex >= _items.Length) SelectedIndex = _items.Length - 1;
                    UpdateFaceMinWidth();
                    RefreshLabel();
                }
            }

            public int SelectedIndex { get; private set; }

            public void SetIndex(int i)
            {
                SelectedIndex = i;
                RefreshLabel();
            }

            public string SelectedText
            {
                get { return (SelectedIndex >= 0 && SelectedIndex < _items.Length) ? _items[SelectedIndex] : ""; }
            }

            private void RefreshLabel()
            {
                _label.Text = SelectedText;
            }

            /// <summary>
            /// 框宽按最长条目固定（离屏 TextBlock 量宽 + padding + 箭头）：
            /// 不然切换选项时框跟着文字伸缩，布局会跳动。
            /// </summary>
            private void UpdateFaceMinWidth()
            {
                double max = 0;
                for (int i = 0; i < _items.Length; i++)
                {
                    string show = RenderItem != null ? RenderItem(i) : _items[i];
                    TextBlock probe = new TextBlock
                    {
                        Text = show,
                        FontSize = SizeBody,
                        FontFamily = FontFamily
                    };
                    probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (probe.DesiredSize.Width > max) max = probe.DesiredSize.Width;
                }
                if (_items.Length > 0)
                    _face.MinWidth = Math.Ceiling(max) + 40;   // padding 18 + 箭头 18 + 边框与余量
            }
        }
    }
}
