// 通用左键拖拽框选：挂在 ItemsControl（ListView / ListBox）上，
// 按住左键拖出一个半透明矩形，与矩形相交的条目逐个交给回调处理。
// Ctrl / Shift 按下时让位给原生多选；双击也让位（不挡编辑对话框）。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace UwfTeacher
{
    public static class RubberSelect
    {
        private class BandAdorner : Adorner
        {
            private readonly Rectangle _rect;

            public BandAdorner(UIElement adorned, Rectangle rect)
                : base(adorned)
            {
                _rect = rect;
                AddVisualChild(rect);
            }

            protected override int VisualChildrenCount { get { return 1; } }
            protected override Visual GetVisualChild(int index) { return _rect; }

            protected override Size ArrangeOverride(Size finalSize)
            {
                _rect.Arrange(new Rect(new Point(0, 0), finalSize));
                return finalSize;
            }
        }

        private class State
        {
            public Point Start;
            public bool Active;
            public Rectangle Rect;
            public BandAdorner Adorner;
        }

        /// <summary>
        /// 给列表加框选。
        /// clear：拖框开始时清一次选择（ ListView 清 SelectedItems；机房总览不动勾选则传空委托）。
        /// hit：矩形相交的条目逐个回调（item 为 list.Items 里的原始对象）。
        /// </summary>
        public static void Attach(ItemsControl list, Action clear, Action<object> hit)
        {
            State st = new State();
            list.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount > 1) return;                      // 双击：编辑/打开，不框选
                if (Keyboard.Modifiers != ModifierKeys.None) return; // Ctrl / Shift：原生多选
                st.Start = e.GetPosition(list);
                st.Active = false;
            };
            list.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    EndBand(st, list);
                    return;
                }
                Point cur = e.GetPosition(list);
                if (!st.Active)
                {
                    double dx = cur.X - st.Start.X, dy = cur.Y - st.Start.Y;
                    if (dx * dx + dy * dy < 64) return;            // 8px 之内算普通点击
                    st.Active = true;
                    if (clear != null) clear();
                    StartBand(st, list);
                }
                UpdateBand(st, list, cur);
                foreach (object item in HitTest(list, st, cur)) hit(item);
            };
            list.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (st.Active)
                {
                    e.Handled = true;   // 吞掉松开事件，别让落在行上的这次“点击”覆盖框选结果
                    EndBand(st, list);
                }
            };
        }

        private static void StartBand(State st, ItemsControl list)
        {
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(list);
            if (layer == null) return;
            st.Rect = new Rectangle();
            st.Rect.StrokeThickness = 1;
            st.Rect.SetResourceReference(Shape.StrokeProperty, Wui.KAccent);
            st.Rect.SetResourceReference(Shape.FillProperty, Wui.KAccentSoft);
            st.Rect.Opacity = 0.45;
            st.Rect.IsHitTestVisible = false;
            st.Adorner = new BandAdorner(list, st.Rect);
            layer.Add(st.Adorner);
        }

        private static void UpdateBand(State st, ItemsControl list, Point cur)
        {
            if (st.Rect == null) return;
            double x = Math.Min(st.Start.X, cur.X);
            double y = Math.Min(st.Start.Y, cur.Y);
            double w = Math.Abs(cur.X - st.Start.X);
            double h = Math.Abs(cur.Y - st.Start.Y);
            // 框不出列表可视范围
            if (x < 0) { w += x; x = 0; }
            if (y < 0) { h += y; y = 0; }
            if (x + w > list.ActualWidth) w = list.ActualWidth - x;
            if (y + h > list.ActualHeight) h = list.ActualHeight - y;
            st.Rect.Margin = new Thickness(x, y, 0, 0);
            st.Rect.Width = Math.Max(0, w);
            st.Rect.Height = Math.Max(0, h);
        }

        private static void EndBand(State st, ItemsControl list)
        {
            if (!st.Active) return;
            st.Active = false;
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(list);
            if (layer != null && st.Adorner != null) layer.Remove(st.Adorner);
            st.Rect = null;
            st.Adorner = null;
        }

        /// <summary>与当前框相交的条目：容器（UIElement 行）或生成的 ListViewItem 都按实际边界算。</summary>
        private static IEnumerable<object> HitTest(ItemsControl list, State st, Point cur)
        {
            double x = Math.Min(st.Start.X, cur.X);
            double y = Math.Min(st.Start.Y, cur.Y);
            Rect band = new Rect(x, y, Math.Abs(cur.X - st.Start.X), Math.Abs(cur.Y - st.Start.Y));
            List<object> hits = new List<object>();
            foreach (object item in list.Items)
            {
                FrameworkElement fe = list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                if (fe == null) continue;
                try
                {
                    Point p = fe.TransformToVisual(list).Transform(new Point());
                    Rect bounds = new Rect(p, fe.RenderSize);
                    if (bounds.IntersectsWith(band)) hits.Add(item);
                }
                catch { }
            }
            return hits;
        }
    }
}
