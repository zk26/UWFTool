// 通用左键拖拽框选：挂在 ItemsControl（ListView / ListBox）上，
// 按住左键拖出一个半透明矩形，与矩形相交的条目逐个交给回调处理。
// Ctrl / Shift 按下时让位给原生多选；双击也让位（不挡编辑对话框）。
//
// 实现要点（都是踩过坑的）：
// 1. 框选矩形由 Adorner.OnRender 自绘，每次移动必须 InvalidateVisual()——
//    否则装饰层不清屏，旧帧残留在原地（表现为“残影 / 不跟鼠标”）。
// 2. 起框时把鼠标捕获到列表上：ListView / ListBox 的行和滚动条会自己抢捕获，
//    捕获被抢走后 Move/Up 事件路由紊乱，框会画到奇怪的位置。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace UwfTeacher
{
    public static class RubberSelect
    {
        /// <summary>框选矩形装饰器：自绘半透明填充 + 1px 描边，Update 后强制重绘。
        /// 颜色取主题强调色但大幅降透明度，与 Windows 桌面图标框选（淡蓝半透明）一致，不遮挡表格内容。</summary>
        private class BandAdorner : Adorner
        {
            public Rect Band = Rect.Empty;
            private static Brush _fill, _stroke;
            private static Color _src;

            public BandAdorner(UIElement adorned)
                : base(adorned)
            {
                IsClipEnabled = true;   // 画到列表外也裁掉，绝不污染列表之外的界面
            }

            public void Update(Rect band)
            {
                Band = band;
                InvalidateVisual();     // 不失效重绘就会留旧帧 → 残影
            }

            private static void EnsureBrushes()
            {
                Brush accent = (Brush)Application.Current.TryFindResource(Wui.KAccent);
                Color c = Color.FromRgb(0x4C, 0x8D, 0xF0);
                if (accent is SolidColorBrush) c = ((SolidColorBrush)accent).Color;
                if (_fill == null || _src != c)
                {
                    _src = c;
                    _fill = new SolidColorBrush(Color.FromArgb(30, c.R, c.G, c.B));      // 填充 ~12% 透明度
                    _fill.Freeze();
                    _stroke = new SolidColorBrush(Color.FromArgb(130, c.R, c.G, c.B));   // 描边 ~50%
                    _stroke.Freeze();
                }
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (Band.IsEmpty || Band.Width <= 0 || Band.Height <= 0) return;
                EnsureBrushes();
                dc.DrawRectangle(_fill, null, Band);
                dc.DrawRectangle(null, new Pen(_stroke, 1), Band);
            }
        }

        private class State
        {
            public Point Start;
            public bool Down;       // 左键已按下（还没超过起框阈值）
            public bool Active;
            public Rect Band;
            public BandAdorner Adorner;
        }

        /// <summary>
        /// 给列表加框选。
        /// clear：拖框开始时清一次选择（ListView 清 SelectedItems；机房总览不动勾选则传空委托）。
        /// hit：矩形相交的条目逐个回调（item 为 list.Items 里的原始对象）。
        /// </summary>
        public static void Attach(ItemsControl list, Action clear, Action<object> hit)
        {
            State st = new State();
            list.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount > 1) return;                        // 双击：编辑/打开，不框选
                // 表头按下不算框选起点：表头是拖列宽的把手，抢捕获会打断拖动
                DependencyObject node = e.OriginalSource as DependencyObject;
                while (node != null && !(node is GridViewColumnHeader)) node = VisualTreeHelper.GetParent(node);
                if (node != null) return;
                if (Keyboard.Modifiers != ModifierKeys.None) return; // Ctrl / Shift：原生多选
                st.Start = e.GetPosition(list);
                st.Down = true;
                st.Active = false;
            };
            list.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (st.Active && e.LeftButton != MouseButtonState.Pressed)
                {
                    EndBand(st, list);
                    return;
                }
                Point cur = e.GetPosition(list);
                if (!st.Active)
                {
                    if (!st.Down) return;
                    double dx = cur.X - st.Start.X, dy = cur.Y - st.Start.Y;
                    if (dx * dx + dy * dy < 64) return;              // 8px 之内算普通点击
                    // 起框：清一次选择，挂装饰器并捕获鼠标（行内控件抢不走事件路由）
                    st.Active = true;
                    if (clear != null) clear();
                    StartBand(st, list);
                }
                UpdateBand(st, list, cur);
                foreach (object item in HitTest(list, st.Band)) hit(item);
            };
            list.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                st.Down = false;
                if (st.Active)
                {
                    e.Handled = true;   // 吞掉松开事件，别让落在行上的这次“点击”覆盖框选结果
                    EndBand(st, list);
                }
            };
            list.LostMouseCapture += delegate
            {
                // 捕获被别人抢走（弹窗/菜单）说明拖拽被打断，收尾防残影
                if (st.Active) EndBand(st, list);
            };
        }

        private static void StartBand(State st, ItemsControl list)
        {
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(list);
            if (layer == null) return;
            st.Adorner = new BandAdorner(list);
            layer.Add(st.Adorner);
            // 捕获到列表：行内控件抢不走捕获，Move/Up 一定路由到列表（松开时释放）
            list.CaptureMouse();
        }

        private static void UpdateBand(State st, ItemsControl list, Point cur)
        {
            double x = Math.Min(st.Start.X, cur.X);
            double y = Math.Min(st.Start.Y, cur.Y);
            double w = Math.Abs(cur.X - st.Start.X);
            double h = Math.Abs(cur.Y - st.Start.Y);
            // 框不出列表可视范围
            if (x < 0) { w += x; x = 0; }
            if (y < 0) { h += y; y = 0; }
            if (x + w > list.ActualWidth) w = list.ActualWidth - x;
            if (y + h > list.ActualHeight) h = list.ActualHeight - y;
            st.Band = new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
            if (st.Adorner != null) st.Adorner.Update(st.Band);
        }

        private static void EndBand(State st, ItemsControl list)
        {
            if (!st.Active) return;
            st.Active = false;
            list.ReleaseMouseCapture();
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(list);
            if (layer != null && st.Adorner != null) layer.Remove(st.Adorner);
            st.Adorner = null;
            st.Band = Rect.Empty;
        }
        /// <summary>与框相交的条目：容器（UIElement 行）或生成的 ListViewItem 都按实际边界算。</summary>
        private static IEnumerable<object> HitTest(ItemsControl list, Rect band)
        {
            List<object> hits = new List<object>();
            foreach (object item in list.Items)
            {
                FrameworkElement fe = list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                if (fe == null) continue;
                try
                {
                    Point p = fe.TransformToVisual(list).Transform(new Point());
                    if (new Rect(p, fe.RenderSize).IntersectsWith(band)) hits.Add(item);
                }
                catch { }
            }
            return hits;
        }
    }
}
