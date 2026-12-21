using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    // ---------------------------------------------------------------- WPF 控件样式与工厂（纯代码，无 XAML）
    // 注意：本类里 Button 工厂方法与 System.Windows.Controls.Button 同名，
    // 引用控件类型一律用别名 WinButton。
    public static partial class Wui
    {
        private static Setter Set(DependencyProperty p, object v) { return new Setter(p, v); }

        /// <summary>带名字的 Setter（ControlTemplate.Triggers 按模板内控件名设值）。</summary>
        private class TSet : System.Windows.Setter
        {
            public TSet(string targetName, DependencyProperty p, object v)
            {
                TargetName = targetName;
                Property = p;
                Value = v;
            }
        }

        private static Trigger Trig(DependencyProperty p, object v, params Setter[] setters)
        {
            Trigger t = new Trigger();
            t.Property = p;
            t.Value = v;
            foreach (Setter s in setters) t.Setters.Add(s);
            return t;
        }

        private static ControlTemplate ButtonTemplate(int radius)
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            ControlTemplate t = new ControlTemplate(typeof(WinButton));
            t.VisualTree = bd;
            return t;
        }

        private static ControlTemplate TextBoxTemplate()
        {
            return TextBoxTemplate(Radius.Control);
        }

        private static ControlTemplate TextBoxTemplate(int radius)
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(TextBox.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(TextBox.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(TextBox.BorderThicknessProperty));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(1, 0, 1, 0));
            bd.AppendChild(sv);
            ControlTemplate t = new ControlTemplate(typeof(TextBox));
            t.VisualTree = bd;
            return t;
        }

        private static ControlTemplate PwdBoxTemplate()
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(Radius.Control));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(PasswordBox.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(PasswordBox.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(PasswordBox.BorderThicknessProperty));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(1, 0, 1, 0));
            bd.AppendChild(sv);
            ControlTemplate t = new ControlTemplate(typeof(PasswordBox));
            t.VisualTree = bd;
            return t;
        }

        private static ControlTemplate MakeCheckTemplate()
        {
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(StackPanel));
            root.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(Border.WidthProperty, 18.0);
            box.SetValue(Border.HeightProperty, 18.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            box.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KInputBg));
            box.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension(KBorderStrong));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            FrameworkElementFactory chk = new FrameworkElementFactory(typeof(Path));
            chk.Name = "chk";
            chk.SetValue(Path.DataProperty, Geometry.Parse("M3.2,8.4 L6.6,11.6 L12.6,4.8"));
            chk.SetValue(Shape.StrokeProperty, Brushes.White);
            chk.SetValue(Shape.StrokeThicknessProperty, 2.0);
            chk.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            chk.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            chk.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
            chk.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(chk);
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(box);
            root.AppendChild(cp);
            ControlTemplate t = new ControlTemplate(typeof(CheckBox));
            t.VisualTree = root;
            t.Triggers.Add(Trig(ToggleButton.IsCheckedProperty, true,
                new TSet("box", Border.BackgroundProperty, new DynamicResourceExtension(KAccent)),
                new TSet("box", Border.BorderBrushProperty, new DynamicResourceExtension(KAccent)),
                new TSet("chk", FrameworkElement.VisibilityProperty, Visibility.Visible)));
            t.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                new TSet("box", Border.BorderBrushProperty, new DynamicResourceExtension(KAccent))));
            t.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(UIElement.OpacityProperty, 0.45)));
            return t;
        }

        private static ControlTemplate MakeRadioTemplate()
        {
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(StackPanel));
            root.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(Border.WidthProperty, 16.0);
            box.SetValue(Border.HeightProperty, 16.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            box.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KInputBg));
            box.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension(KBorderStrong));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            FrameworkElementFactory dot = new FrameworkElementFactory(typeof(Ellipse));
            dot.Name = "dot";
            dot.SetValue(Shape.FillProperty, new DynamicResourceExtension(KAccent));
            dot.SetValue(FrameworkElement.WidthProperty, 6.0);
            dot.SetValue(FrameworkElement.HeightProperty, 6.0);
            dot.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            dot.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(dot);
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(box);
            root.AppendChild(cp);
            ControlTemplate t = new ControlTemplate(typeof(RadioButton));
            t.VisualTree = root;
            t.Triggers.Add(Trig(ToggleButton.IsCheckedProperty, true,
                new TSet("box", Border.BorderBrushProperty, new DynamicResourceExtension(KAccent)),
                new TSet("dot", FrameworkElement.VisibilityProperty, Visibility.Visible)));
            t.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(UIElement.OpacityProperty, 0.45)));
            return t;
        }

        /// <summary>Track 的 Thumb / RepeatButton 是普通 CLR 属性，FrameworkElementFactory 设不了，
        /// 借子类构造函数补上（模板里 typeof(WTrackV/H) 直接实例化）。
        /// 注意：模板实例化走无参构造，所以横竖各一个具体子类。</summary>
        private abstract class WTrackBase : Track
        {
            protected void Build(bool horizontal)
            {
                FrameworkElementFactory tb = new FrameworkElementFactory(typeof(Border));
                tb.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
                tb.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KBorderStrong));
                if (horizontal)
                {
                    tb.SetValue(FrameworkElement.HeightProperty, 6.0);
                    tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                }
                else
                {
                    tb.SetValue(FrameworkElement.WidthProperty, 6.0);
                    tb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                }
                FrameworkElementFactory tRoot = new FrameworkElementFactory(typeof(Grid));
                tRoot.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
                tRoot.AppendChild(tb);
                ControlTemplate t = new ControlTemplate(typeof(Thumb));
                t.VisualTree = tRoot;
                Thumb th = new Thumb();
                th.Template = t;
                Thumb = th;

                RepeatButton dec = MakePageRepeat(ScrollBar.PageUpCommand);
                RepeatButton inc = MakePageRepeat(ScrollBar.PageDownCommand);
                DecreaseRepeatButton = dec;
                IncreaseRepeatButton = inc;
            }
        }

        private class WTrackV : WTrackBase
        {
            public WTrackV() { Build(false); }
        }

        private class WTrackH : WTrackBase
        {
            public WTrackH() { Build(true); }
        }

        private static RepeatButton MakePageRepeat(ICommand cmd)
        {
            FrameworkElementFactory rect = new FrameworkElementFactory(typeof(Rectangle));
            rect.SetValue(Shape.FillProperty, Brushes.Transparent);
            ControlTemplate t = new ControlTemplate(typeof(RepeatButton));
            t.VisualTree = rect;
            RepeatButton b = new RepeatButton();
            b.Template = t;
            b.Command = cmd;
            b.Focusable = false;
            return b;
        }

        /// <summary>控件级样式集中注册：SetTheme 重建字典时一起重建。</summary>
        public static void BuildStyles(ResourceDictionary r)
        {
            // ---------------- Button：默认（描边）/ 主色 / 危险 / 幽灵 ----------------
            Style btn = new Style(typeof(WinButton));
            btn.Setters.Add(Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KCard)));
            btn.Setters.Add(Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KText)));
            btn.Setters.Add(Set(WinButton.BorderBrushProperty, new DynamicResourceExtension(KBorder)));
            btn.Setters.Add(Set(WinButton.PaddingProperty, new Thickness(14, 7, 14, 7)));
            btn.Setters.Add(Set(WinButton.FontSizeProperty, SizeBody));
            btn.Setters.Add(Set(WinButton.CursorProperty, Cursors.Hand));
            btn.Setters.Add(Set(WinButton.FocusVisualStyleProperty, null));
            btn.Setters.Add(new Setter(WinButton.TemplateProperty, ButtonTemplate(Radius.Control)));
            btn.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KCardSub)),
                Set(WinButton.BorderBrushProperty, new DynamicResourceExtension(KBorderStrong))));
            btn.Triggers.Add(Trig(WinButton.IsPressedProperty, true,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KCardSub)),
                Set(WinButton.BorderBrushProperty, new DynamicResourceExtension(KAccent))));
            btn.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KCardSub)),
                Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KTextMut2))));
            r["BtnDefault"] = btn;

            Style primary = new Style(typeof(WinButton), btn);
            primary.Setters.Add(Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KAccent)));
            primary.Setters.Add(Set(WinButton.ForegroundProperty, Brushes.White));
            primary.Setters.Add(Set(WinButton.BorderBrushProperty, Brushes.Transparent));
            primary.Triggers.Clear();
            primary.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KAccentHover))));
            primary.Triggers.Add(Trig(WinButton.IsPressedProperty, true,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KAccentHover)),
                Set(UIElement.OpacityProperty, 0.85)));
            primary.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(UIElement.OpacityProperty, 0.45)));
            r["BtnPrimary"] = primary;

            Style danger = new Style(typeof(WinButton), btn);
            danger.Setters.Add(Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KRed)));
            danger.Setters.Add(Set(WinButton.ForegroundProperty, Brushes.White));
            danger.Setters.Add(Set(WinButton.BorderBrushProperty, Brushes.Transparent));
            danger.Triggers.Clear();
            // 悬停/按下：背景透明、文字用主题正文色（浅色主题=黑色）——不再靠压暗红底表达
            danger.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                Set(WinButton.BackgroundProperty, Brushes.Transparent),
                Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KText))));
            danger.Triggers.Add(Trig(WinButton.IsPressedProperty, true,
                Set(WinButton.BackgroundProperty, Brushes.Transparent),
                Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KText))));
            danger.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(UIElement.OpacityProperty, 0.45)));
            r["BtnDanger"] = danger;

            Style ghost = new Style(typeof(WinButton), btn);
            ghost.Setters.Add(Set(WinButton.BackgroundProperty, Brushes.Transparent));
            ghost.Setters.Add(Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KTextMut)));
            ghost.Setters.Add(Set(WinButton.BorderBrushProperty, Brushes.Transparent));
            ghost.Triggers.Clear();
            ghost.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                Set(WinButton.BackgroundProperty, new DynamicResourceExtension(KCardSub)),
                Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KText))));
            ghost.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(WinButton.ForegroundProperty, new DynamicResourceExtension(KTextMut2))));
            r["BtnGhost"] = ghost;

            // ---------------- TextBox ----------------
            Style input = new Style(typeof(TextBox));
            input.Setters.Add(Set(TextBox.BackgroundProperty, new DynamicResourceExtension(KInputBg)));
            input.Setters.Add(Set(TextBox.ForegroundProperty, new DynamicResourceExtension(KText)));
            input.Setters.Add(Set(TextBox.BorderBrushProperty, new DynamicResourceExtension(KBorder)));
            input.Setters.Add(Set(TextBox.CaretBrushProperty, new DynamicResourceExtension(KText)));
            input.Setters.Add(Set(TextBox.SelectionBrushProperty, new DynamicResourceExtension(KAccent)));
            input.Setters.Add(Set(TextBox.PaddingProperty, new Thickness(8, 4, 8, 4)));
            input.Setters.Add(Set(TextBox.FontSizeProperty, SizeBody));
            input.Setters.Add(Set(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            input.Setters.Add(new Setter(TextBox.TemplateProperty, TextBoxTemplate()));
            input.Triggers.Add(Trig(UIElement.IsKeyboardFocusWithinProperty, true,
                Set(TextBox.BorderBrushProperty, new DynamicResourceExtension(KAccent))));
            input.Triggers.Add(Trig(UIElement.IsEnabledProperty, false,
                Set(TextBox.BackgroundProperty, new DynamicResourceExtension(KCardSub)),
                Set(TextBox.ForegroundProperty, new DynamicResourceExtension(KTextMut2))));
            r["Input"] = input;

            // ---------------- PasswordBox（密码打码：截图 / 演示不会泄露） ----------------
            Style pwd = new Style(typeof(PasswordBox));
            pwd.Setters.Add(Set(PasswordBox.BackgroundProperty, new DynamicResourceExtension(KInputBg)));
            pwd.Setters.Add(Set(PasswordBox.ForegroundProperty, new DynamicResourceExtension(KText)));
            pwd.Setters.Add(Set(PasswordBox.BorderBrushProperty, new DynamicResourceExtension(KBorder)));
            pwd.Setters.Add(Set(PasswordBox.CaretBrushProperty, new DynamicResourceExtension(KText)));
            pwd.Setters.Add(Set(PasswordBox.SelectionBrushProperty, new DynamicResourceExtension(KAccent)));
            pwd.Setters.Add(Set(PasswordBox.PaddingProperty, new Thickness(8, 4, 8, 4)));
            pwd.Setters.Add(Set(PasswordBox.FontSizeProperty, SizeBody));
            pwd.Setters.Add(Set(PasswordBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            pwd.Setters.Add(new Setter(PasswordBox.TemplateProperty, PwdBoxTemplate()));
            pwd.Triggers.Add(Trig(UIElement.IsKeyboardFocusWithinProperty, true,
                Set(PasswordBox.BorderBrushProperty, new DynamicResourceExtension(KAccent))));
            r["PwdInput"] = pwd;

            // ---------------- CheckBox / RadioButton / ToolTip ----------------
            Style check = new Style(typeof(CheckBox));
            check.Setters.Add(Set(CheckBox.ForegroundProperty, new DynamicResourceExtension(KText)));
            check.Setters.Add(Set(CheckBox.FontSizeProperty, SizeBody));
            check.Setters.Add(Set(CheckBox.CursorProperty, Cursors.Hand));
            check.Setters.Add(Set(CheckBox.FocusVisualStyleProperty, null));
            check.Setters.Add(new Setter(CheckBox.TemplateProperty, MakeCheckTemplate()));
            r["Check"] = check;

            Style radio = new Style(typeof(RadioButton));
            radio.Setters.Add(Set(RadioButton.ForegroundProperty, new DynamicResourceExtension(KText)));
            radio.Setters.Add(Set(RadioButton.FontSizeProperty, SizeBody));
            radio.Setters.Add(Set(RadioButton.CursorProperty, Cursors.Hand));
            radio.Setters.Add(Set(RadioButton.FocusVisualStyleProperty, null));
            radio.Setters.Add(new Setter(RadioButton.TemplateProperty, MakeRadioTemplate()));
            r["Radio"] = radio;

            Style tip = new Style(typeof(ToolTip));
            tip.Setters.Add(Set(ToolTip.BackgroundProperty, new DynamicResourceExtension(KCard)));
            tip.Setters.Add(Set(ToolTip.ForegroundProperty, new DynamicResourceExtension(KText)));
            tip.Setters.Add(Set(ToolTip.BorderBrushProperty, new DynamicResourceExtension(KBorder)));
            tip.Setters.Add(Set(ToolTip.FontSizeProperty, SizeCap));
            tip.Setters.Add(Set(ToolTip.PaddingProperty, new Thickness(10, 6, 10, 6)));
            tip.Setters.Add(new Setter(ToolTip.TemplateProperty, MakeTipTemplate()));
            r["ToolTip"] = tip;

            // ---------------- ScrollBar（细条，横竖两套；隐式注册让 ListBox/TextBox 全部生效） ----------------
            Style sb = new Style(typeof(ScrollBar));
            sb.Setters.Add(new Setter(ScrollBar.TemplateProperty, MakeScrollBarTemplate(false)));
            sb.Triggers.Add(Trig(ScrollBar.OrientationProperty, Orientation.Horizontal,
                Set(ScrollBar.TemplateProperty, MakeScrollBarTemplate(true))));
            r["ScrollBar"] = sb;
            r[typeof(ScrollBar)] = sb;

            // ---------------- ProgressBar ----------------
            Style prog = new Style(typeof(ProgressBar));
            prog.Setters.Add(Set(FrameworkElement.HeightProperty, 6.0));
            prog.Setters.Add(new Setter(ProgressBar.TemplateProperty, MakeProgressTemplate(false)));
            prog.Triggers.Add(Trig(ProgressBar.IsIndeterminateProperty, true,
                Set(ProgressBar.TemplateProperty, MakeProgressTemplate(true))));
            r["Progress"] = prog;

            // ---------------- 列表容器 ----------------
            Style lbi = new Style(typeof(ListBoxItem));
            lbi.Setters.Add(Set(FrameworkElement.FocusVisualStyleProperty, null));
            lbi.Setters.Add(new Setter(ListBoxItem.TemplateProperty, MakeItemTemplate(true)));
            r["LbItem"] = lbi;

            Style row = new Style(typeof(ListViewItem));
            row.Setters.Add(Set(FrameworkElement.FocusVisualStyleProperty, null));
            row.Setters.Add(new Setter(ListViewItem.TemplateProperty, MakeItemTemplate(false)));
            r["GridRow"] = row;

            // ListView（GridView 视图）行：必须用 GridViewRowPresenter 渲染各列。
            // 普通 ContentPresenter 会把整个数据对象 ToString() 成一行类型名（“UwfTeacher.Machine”），列内容全丢。
            Style lvRow = new Style(typeof(ListViewItem));
            lvRow.Setters.Add(Set(FrameworkElement.FocusVisualStyleProperty, null));
            lvRow.Setters.Add(new Setter(ListViewItem.TemplateProperty, MakeLvRowTemplate()));
            r["LvRow"] = lvRow;

            Style head = new Style(typeof(GridViewColumnHeader));
            head.Setters.Add(Set(GridViewColumnHeader.PaddingProperty, new Thickness(12, 7, 12, 7)));
            head.Setters.Add(Set(GridViewColumnHeader.ForegroundProperty, new DynamicResourceExtension(KTextMut)));
            head.Setters.Add(new Setter(GridViewColumnHeader.TemplateProperty, MakeGridHeadTemplate()));
            r["GridHead"] = head;

            // 日志类滚动列表（操作日志页）：外框圆角与卡片同半径
            Style logBox = new Style(typeof(ListBox));
            logBox.Setters.Add(Set(Control.BackgroundProperty, new DynamicResourceExtension(KCardSub)));
            logBox.Setters.Add(Set(Control.BorderBrushProperty, new DynamicResourceExtension(KDivider)));
            logBox.Setters.Add(Set(Control.BorderThicknessProperty, new Thickness(1)));
            logBox.Setters.Add(Set(FrameworkElement.FocusVisualStyleProperty, null));
            // 自定义模板会丢掉默认样式里的 CanContentScroll，补回条目级滚动（日志几千条不卡）
            logBox.Setters.Add(Set(ScrollViewer.CanContentScrollProperty, true));
            logBox.Setters.Add(new Setter(ListBox.TemplateProperty, MakeListBoxTemplate()));
            r["LogBox"] = logBox;
        }

        private static ControlTemplate MakeScrollBarTemplate(bool horizontal)
        {
            ControlTemplate t = new ControlTemplate(typeof(ScrollBar));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
            if (horizontal)
            {
                root.SetValue(FrameworkElement.HeightProperty, 10.0);
                root.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            }
            else
            {
                root.SetValue(FrameworkElement.WidthProperty, 10.0);
                root.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            }

            FrameworkElementFactory track = new FrameworkElementFactory(horizontal ? typeof(WTrackH) : typeof(WTrackV));
            track.Name = "PART_Track";
            track.SetValue(Track.IsDirectionReversedProperty, !horizontal);
            track.SetValue(Track.OrientationProperty, horizontal ? Orientation.Horizontal : Orientation.Vertical);
            root.AppendChild(track);
            t.VisualTree = root;
            return t;
        }

        private static ControlTemplate MakeTipTemplate()
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(ToolTip.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(ToolTip.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(Radius.Control));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(ToolTip.PaddingProperty));
            bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            ControlTemplate t = new ControlTemplate(typeof(ToolTip));
            t.VisualTree = bd;
            return t;
        }

        private static ControlTemplate MakeProgressTemplate(bool indeterminate)
        {
            ControlTemplate t = new ControlTemplate(typeof(ProgressBar));
            FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
            track.Name = "PART_Track";
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            // 轨道用 BorderStrong：弹窗底色也是 CardSub，轨道再用 CardSub 整条进度就隐身了
            track.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KBorderStrong));

            if (!indeterminate)
            {
                FrameworkElementFactory ind = new FrameworkElementFactory(typeof(Border));
                ind.Name = "PART_Indicator";
                ind.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
                ind.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KAccent));
                ind.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                track.AppendChild(ind);
                t.VisualTree = track;
                return t;
            }

            // 不定进度：圆角裁剪内一条 80px 横条左右扫动（BusyForm marquee 的 WPF 版）
            FrameworkElementFactory clip = new FrameworkElementFactory(typeof(Border));
            clip.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            FrameworkElementFactory marquee = new FrameworkElementFactory(typeof(Border));
            marquee.Name = "marquee";
            marquee.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            marquee.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KAccent));
            marquee.SetValue(FrameworkElement.WidthProperty, 80.0);
            marquee.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            marquee.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
            marquee.SetValue(FrameworkElement.RenderTransformProperty, new TranslateTransform());
            clip.AppendChild(marquee);
            track.AppendChild(clip);
            t.VisualTree = track;

            Storyboard sb = new Storyboard();
            DoubleAnimation anim = new DoubleAnimation(-90, 720, new Duration(TimeSpan.FromSeconds(1.5)));
            anim.RepeatBehavior = RepeatBehavior.Forever;
            Storyboard.SetTargetName(anim, "marquee");
            Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
            sb.Children.Add(anim);
            Trigger tv = new Trigger();
            tv.Property = FrameworkElement.IsVisibleProperty;
            tv.Value = true;
            BeginStoryboard begin = new BeginStoryboard();
            begin.Storyboard = sb;
            tv.EnterActions.Add(begin);
            t.Triggers.Add(tv);
            return t;
        }

        private static ControlTemplate MakeItemTemplate(bool rounded)
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";   // 模板触发器 TargetName 依赖这个名字，漏了会报“未找到带有 Name"bd"的子级”
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(rounded ? Radius.Control : 0));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, rounded ? 0 : 1));
            bd.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension(KDivider));
            bd.SetValue(Border.PaddingProperty, new Thickness(12, 8, 12, 8));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            bd.AppendChild(cp);
            ControlTemplate t = new ControlTemplate(typeof(ContentControl));
            t.TargetType = typeof(ContentControl);
            // 触发器 TargetName 只能在根的“子级”里找：根再加一层 Grid 包住 bd
            FrameworkElementFactory wrap = new FrameworkElementFactory(typeof(Grid));
            wrap.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            wrap.AppendChild(bd);
            t.VisualTree = wrap;
            t.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                new TSet("bd", Border.BackgroundProperty, new DynamicResourceExtension(KCardSub))));
            t.Triggers.Add(Trig(Selector.IsSelectedProperty, true,
                new TSet("bd", Border.BackgroundProperty, new DynamicResourceExtension(KAccentSoft)),
                new TSet("bd", Border.BorderBrushProperty, Brushes.Transparent)));
            return t;
        }

        private static ControlTemplate MakeGridHeadTemplate()
        {
            // 根必须是 Grid 而不是 Border：Border（Decorator）通过 FrameworkElementFactory
            // 挂两个子级（ContentPresenter + 分割线）会导致 WPF 布局递归失控，
            // 点“机器清单”页直接栈溢出闪退（0xC00000FD，WindowsBase 内）。
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            // 淡灰表头与白色行区分开，底部 1px 分割线收边
            bd.SetValue(Border.BackgroundProperty, new DynamicResourceExtension(KCardSub));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(GridViewColumnHeader.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            // ContentPresenter 显式绑到 ContentControl.ContentProperty：模板里不写 Content
            // 时自动继承偶发失灵（GridViewColumnHeader 派生链上有自己的模板元素），显式绑定最稳
            cp.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
            bd.AppendChild(cp);
            root.AppendChild(bd);
            FrameworkElementFactory line = new FrameworkElementFactory(typeof(Rectangle));
            line.SetValue(Shape.FillProperty, new DynamicResourceExtension(KDivider));
            line.SetValue(FrameworkElement.HeightProperty, 1.0);
            line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
            root.AppendChild(line);
            // 列分界线上的窄拖拽把手（右缘 6px）：只有悬停在分界线上才出现左右调整光标、才能拖列宽；
            // 表头其余区域就是普通单击 = 排序（外层 ListView 的冒泡 MouseUp 处理）。
            // 注意：Thumb 必须给显式模板——无模板的 Thumb 会用主题默认 chrome 盖住整条表头
            // （文字被遮挡消失、每列边界画出深色刻痕，离屏渲染复现确认）。
            FrameworkElementFactory grip = new FrameworkElementFactory(typeof(Thumb));
            grip.Name = "grip";
            grip.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            grip.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            grip.SetValue(FrameworkElement.WidthProperty, 6.0);
            grip.SetValue(FrameworkElement.CursorProperty, Cursors.SizeWE);
            FrameworkElementFactory gripBd = new FrameworkElementFactory(typeof(Border));
            gripBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Thumb.BackgroundProperty));
            ControlTemplate gripT = new ControlTemplate(typeof(Thumb));
            gripT.VisualTree = gripBd;
            grip.SetValue(Thumb.TemplateProperty, gripT);
            root.AppendChild(grip);
            ControlTemplate t = new ControlTemplate(typeof(GridViewColumnHeader));
            t.VisualTree = root;
            return t;
        }

        /// <summary>日志列表框模板：Border + ScrollViewer + ItemsPresenter，外框圆角与卡片同半径。</summary>
        private static ControlTemplate MakeListBoxTemplate()
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(Radius.Card));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(ListBox.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(ListBox.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(ListBox.BorderThicknessProperty));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.SetValue(FrameworkElement.FocusableProperty, false);
            FrameworkElementFactory ip = new FrameworkElementFactory(typeof(ItemsPresenter));
            sv.AppendChild(ip);
            bd.AppendChild(sv);
            ControlTemplate t = new ControlTemplate(typeof(ListBox));
            t.VisualTree = bd;
            return t;
        }

        /// <summary>ListView 的 GridView 行模板：Border + GridViewRowPresenter，悬停 / 选中变色与普通行一致。</summary>
        private static ControlTemplate MakeLvRowTemplate()
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            bd.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension(KDivider));
            bd.SetValue(Border.PaddingProperty, new Thickness(12, 9, 12, 9));
            FrameworkElementFactory gvp = new FrameworkElementFactory(typeof(GridViewRowPresenter));
            gvp.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
            bd.AppendChild(gvp);
            ControlTemplate t = new ControlTemplate(typeof(ListViewItem));
            t.TargetType = typeof(ListViewItem);
            FrameworkElementFactory wrap = new FrameworkElementFactory(typeof(Grid));
            wrap.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            wrap.AppendChild(bd);
            t.VisualTree = wrap;
            t.Triggers.Add(Trig(UIElement.IsMouseOverProperty, true,
                new TSet("bd", Border.BackgroundProperty, new DynamicResourceExtension(KCardSub))));
            t.Triggers.Add(Trig(Selector.IsSelectedProperty, true,
                new TSet("bd", Border.BackgroundProperty, new DynamicResourceExtension(KAccentSoft)),
                new TSet("bd", Border.BorderBrushProperty, Brushes.Transparent)));
            return t;
        }

        // ---------------------------------------------------------------- 控件工厂
        public static TextBlock Text(string text)
        {
            return Text(text, SizeBody, false, KText);
        }

        public static TextBlock Text(string text, double size, bool bold, string brushKey)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            if (bold) t.FontWeight = FontWeights.SemiBold;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        public static TextBlock Mut(string text) { return Text(text, SizeCap, false, KTextMut); }
        public static TextBlock Title(string text) { return Text(text, SizeTitle, true, KText); }

        public static TextBlock Wrap(TextBlock t) { t.TextWrapping = TextWrapping.Wrap; return t; }

        public static WinButton Button(string text, string styleKey)
        {
            WinButton b = new WinButton();
            b.Content = text;
            b.Style = (Style)Application.Current.Resources[styleKey];
            return b;
        }

        public static WinButton Button(string text) { return Button(text, "BtnDefault"); }
        public static WinButton PrimaryButton(string text) { return Button(text, "BtnPrimary"); }
        public static WinButton DangerButton(string text) { return Button(text, "BtnDanger"); }
        public static WinButton GhostButton(string text) { return Button(text, "BtnGhost"); }

        public static TextBox Input()
        {
            TextBox t = new TextBox();
            t.Style = (Style)Application.Current.Resources["Input"];
            return t;
        }

        public static TextBox Input(string text)
        {
            TextBox t = Input();
            t.Text = text;
            return t;
        }

        public static PasswordBox PwdInput()
        {
            PasswordBox t = new PasswordBox();
            t.Style = (Style)Application.Current.Resources["PwdInput"];
            return t;
        }

        /// <summary>流程阶段行整行软底：颜色跟随状态（执行中蓝 / 完成绿 / 取消琥珀 / 失败红），等待为透明。</summary>
        public static void PhaseRowBg(Border rowCard, string colorKey)
        {
            if (rowCard == null) return;
            string soft = null;
            if (colorKey == KGreen) soft = KGreenSoft;
            else if (colorKey == KAmber) soft = KAmberSoft;
            else if (colorKey == KAccent) soft = KAccentSoft;
            else if (colorKey == KRed) soft = KRedSoft;
            if (soft != null) rowCard.SetResourceReference(Border.BackgroundProperty, soft);
            else rowCard.Background = Brushes.Transparent;
        }

        public static TextBox MonoInput(bool multiline)        {
            TextBox t = Input();
            t.FontFamily = MonoFamily;
            t.AcceptsReturn = multiline;
            t.VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            if (multiline)
            {
                t.VerticalContentAlignment = VerticalAlignment.Top;
                // 日志类大滚动框：外框圆角与卡片同半径（卡里嵌日志框的四角不再割裂）
                t.Template = TextBoxTemplate(Radius.Card);
            }
            return t;
        }

        public static CheckBox Check(string text)
        {
            CheckBox c = new CheckBox();
            c.Content = text;
            c.Style = (Style)Application.Current.Resources["Check"];
            return c;
        }

        public static RadioButton Radio(string text)
        {
            RadioButton rb = new RadioButton();
            rb.Content = text;
            rb.Style = (Style)Application.Current.Resources["Radio"];
            return rb;
        }

        public static StackPanel VStack() { return new StackPanel(); }
        public static StackPanel HStack() { StackPanel p = new StackPanel(); p.Orientation = Orientation.Horizontal; return p; }

        public static FrameworkElement Gap(double h)
        {
            Border b = new Border();
            b.Height = h;
            return b;
        }

        /// <summary>卡片：标题行（可选色点）+ 内容 StackPanel。</summary>
        public static Border Card(string title, out StackPanel body, string accentColorKey)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(Radius.Card);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, KCard);
            card.SetResourceReference(Border.BorderBrushProperty, KBorder);
            card.Padding = new Thickness(Space.Xl, Space.Lg + 4, Space.Xl, Space.Lg + 4);

            StackPanel root = new StackPanel();
            // 空标题（横幅卡）不生成标题行：否则 accent 色点会单独占一行悬在内容上方
            bool hasTitle = !string.IsNullOrEmpty(title);
            if (hasTitle)
            {
                StackPanel head = new StackPanel();
                head.Orientation = Orientation.Horizontal;
                head.Margin = new Thickness(0, 0, 0, Space.Md + 2);
                if (accentColorKey != null)
                {
                    Ellipse dot = new Ellipse();
                    dot.Width = 8;
                    dot.Height = 8;
                    dot.Margin = new Thickness(0, 0, 8, 0);
                    dot.VerticalAlignment = VerticalAlignment.Center;
                    dot.SetResourceReference(Shape.FillProperty, accentColorKey);
                    head.Children.Add(dot);
                }
                TextBlock tb = Text(title, SizeH2, true, KText);
                tb.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(tb);
                root.Children.Add(head);
            }

            body = new StackPanel();
            root.Children.Add(body);
            card.Child = root;
            return card;
        }

        /// <summary>无标题面板卡。</summary>
        public static Border PanelCard(FrameworkElement content)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(Radius.Card);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, KCard);
            card.SetResourceReference(Border.BorderBrushProperty, KBorder);
            card.Child = content;
            return card;
        }

        /// <summary>状态 Pill：软底 + 彩字。Tag 存 TextBlock，PillSet 就地改字改色。</summary>
        public static Border Pill(string text, string fgKey, string bgKey)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(9);
            b.Padding = new Thickness(10, 3, 10, 4);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.SetResourceReference(Border.BackgroundProperty, bgKey);
            TextBlock t = Text(text, SizeCap, true, fgKey);
            b.Child = t;
            b.Tag = t;
            return b;
        }

        public static void PillSet(Border pill, string text, string fgKey, string bgKey)
        {
            TextBlock t = pill.Tag as TextBlock;
            if (t != null) { t.Text = text; t.SetResourceReference(TextBlock.ForegroundProperty, fgKey); }
            pill.SetResourceReference(Border.BackgroundProperty, bgKey);
        }

        /// <summary>旋转加载指示：一个持续旋转的圆环字符。挂在执行中的状态 Pill 里用。</summary>
        public static TextBlock Spinner(double size, string fgKey)
        {
            TextBlock t = Text("◐", size, true, fgKey);
            t.RenderTransformOrigin = new Point(0.5, 0.5);
            RotateTransform rt = new RotateTransform();
            t.RenderTransform = rt;
            System.Windows.Media.Animation.DoubleAnimation spin =
                new System.Windows.Media.Animation.DoubleAnimation(0, 360, new Duration(TimeSpan.FromMilliseconds(900)));
            spin.RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever;
            rt.BeginAnimation(RotateTransform.AngleProperty, spin);
            return t;
        }

        public static ScrollViewer Scroll(FrameworkElement content)
        {
            ScrollViewer sv = new ScrollViewer();
            sv.Content = content;
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            return sv;
        }

        public static Path Icon(string name, string brushKey, double size)
        {
            Path p = new Path();
            p.Data = Icons.Data(name);
            p.StrokeThickness = 1.6;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.Width = size;
            p.Height = size;
            p.SetResourceReference(Shape.StrokeProperty, brushKey);
            return p;
        }

        private static BitmapImage _logoPng;

        private static ImageSource LogoSource()
        {
            if (_logoPng != null) return _logoPng;
            try
            {
                System.Reflection.Assembly asm = typeof(Wui).Assembly;
                using (System.IO.Stream s = asm.GetManifestResourceStream("logo.png"))
                {
                    if (s != null)
                    {
                        BitmapImage img = new BitmapImage();
                        img.BeginInit();
                        img.StreamSource = s;
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.EndInit();
                        img.Freeze();
                        _logoPng = img;
                    }
                }
            }
            catch { }
            return _logoPng;
        }

        /// <summary>
        /// 应用 logo：优先用内嵌 PNG（assets/logo-256.png，编译时 /resource 嵌入）；
        /// 加载失败退回绘制的圆角方块 + 白盾牌。侧栏品牌、关于卡、弹窗标题栏共用。
        /// </summary>
        public static FrameworkElement AppLogo(double size)
        {
            ImageSource src = LogoSource();
            if (src != null)
            {
                Image img = new Image();
                img.Source = src;
                img.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                img.Width = size;
                img.Height = size;
                return img;
            }

            Grid g = new Grid();
            g.Width = size;
            g.Height = size;

            Border box = new Border();
            box.CornerRadius = new CornerRadius(Math.Max(4, size * 0.24));
            box.SetResourceReference(Border.BackgroundProperty, KAccent);
            g.Children.Add(box);

            Grid inner = new Grid();
            inner.Margin = new Thickness(size * 0.18);
            inner.HorizontalAlignment = HorizontalAlignment.Center;
            inner.VerticalAlignment = VerticalAlignment.Center;

            Path shield = new Path();
            shield.Data = Geometry.Parse("M8,1.2 L13.8,3.4 V8 C13.8,11.6 11.2,13.9 8,14.9 C4.8,13.9 2.2,11.6 2.2,8 V3.4 Z");
            shield.Stretch = Stretch.Uniform;
            shield.Fill = Brushes.White;
            shield.HorizontalAlignment = HorizontalAlignment.Center;
            shield.VerticalAlignment = VerticalAlignment.Center;
            inner.Children.Add(shield);

            Path check = new Path();
            check.Data = Geometry.Parse("M5.4,8.1 L7.2,9.9 L10.7,6.1");
            check.Stretch = Stretch.Uniform;
            check.StrokeThickness = 1.7;
            check.StrokeStartLineCap = PenLineCap.Round;
            check.StrokeEndLineCap = PenLineCap.Round;
            check.StrokeLineJoin = PenLineJoin.Round;
            check.SetResourceReference(Shape.StrokeProperty, KAccent);
            check.Width = size * 0.42;
            check.Height = size * 0.42;
            check.HorizontalAlignment = HorizontalAlignment.Center;
            check.VerticalAlignment = VerticalAlignment.Center;
            inner.Children.Add(check);

            g.Children.Add(inner);
            return g;
        }

        /// <summary>空状态占位。</summary>
        public static FrameworkElement EmptyState(string icon, string title, string desc)
        {
            StackPanel p = new StackPanel();
            p.HorizontalAlignment = HorizontalAlignment.Center;
            p.VerticalAlignment = VerticalAlignment.Center;
            p.Margin = new Thickness(0, 40, 0, 40);
            Path ic = Icon(icon, KTextMut2, 36);
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            p.Children.Add(ic);
            TextBlock t1 = Text(title, SizeBody, true, KTextMut);
            t1.HorizontalAlignment = HorizontalAlignment.Center;
            t1.Margin = new Thickness(0, Space.Md, 0, 0);
            p.Children.Add(t1);
            TextBlock t2 = Wrap(Mut(desc));
            t2.MaxWidth = 420;
            t2.HorizontalAlignment = HorizontalAlignment.Center;
            t2.Margin = new Thickness(0, Space.Xs, 0, 0);
            t2.TextAlignment = TextAlignment.Center;
            p.Children.Add(t2);
            return p;
        }

        /// <summary>给窗体套无边框 chrome（拖动/缩放边界），标题栏热区由内容自己处理。</summary>
        public static void ApplyChrome(Window w, int captionHeight)
        {
            System.Windows.Shell.WindowChrome chrome = new System.Windows.Shell.WindowChrome();
            chrome.CaptionHeight = captionHeight;
            chrome.ResizeBorderThickness = new Thickness(4);
            chrome.CornerRadius = new CornerRadius(0);
            chrome.GlassFrameThickness = new Thickness(0);
            chrome.UseAeroCaptionButtons = false;
            System.Windows.Shell.WindowChrome.SetWindowChrome(w, chrome);
        }
    }
}
