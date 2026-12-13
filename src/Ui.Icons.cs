using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Icons.cs —— 图标层（规格 §4.9，方案 A：GDI+ GraphicsPath 自绘 16px 网格线性图标）。
    // 零资源、零外链文件；线宽 1.5px 按 DPI 缩放，端点/拐角圆角。
    // 图标颜色一律取 Theme.Text / Theme.TextSecondary / 语义色，不用彩色图标。
    public static partial class Ui
    {
        public static partial class Render
        {
            /// <summary>唯一图标绘制出口（规格 §4.6 Render.Icon）。icon 画在 r 内接正方形中。</summary>
            public static void Icon(Graphics g, UiIcon icon, Rectangle r, Color color)
            {
                if (icon == UiIcon.None || r.Width <= 2 || r.Height <= 2) return;
                SmoothingMode oldSm = g.SmoothingMode;
                PixelOffsetMode oldPx = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                float box = Math.Min(r.Width, r.Height);
                float ox = r.X + (r.Width - box) / 2f;
                float oy = r.Y + (r.Height - box) / 2f;
                float s = box / 16f;
                float penW = Math.Max(1f, Ui.T.ScaleF(1.5f)) / s;

                using (Pen p = new Pen(color, penW))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    DrawIconGeometry(g, p, icon, ox, oy, s);
                }
                g.PixelOffsetMode = oldPx;
                g.SmoothingMode = oldSm;
            }

            private static void DrawIconGeometry(Graphics g, Pen p, UiIcon icon, float ox, float oy, float s)
            {
                // 16px 网格坐标，绘制前线性映射到目标矩形
                Func<float, float> X = delegate(float x) { return ox + x * s; };
                Func<float, float> Y = delegate(float y) { return oy + y * s; };

                switch (icon)
                {
                    case UiIcon.Home:
                        g.DrawLines(p, pts(X, Y, 1.5f, 8f, 8f, 1.5f, 14.5f, 8f));
                        g.DrawLines(p, pts(X, Y, 3f, 6.7f, 3f, 14f, 13f, 14f, 13f, 6.7f));
                        g.DrawLines(p, pts(X, Y, 6.5f, 14f, 6.5f, 10f, 9.5f, 10f, 9.5f, 14f));
                        break;

                    case UiIcon.Shield:
                        g.DrawLines(p, pts(X, Y, 8f, 1.5f, 14f, 3.6f, 14f, 8f));
                        g.DrawLines(p, pts(X, Y, 8f, 1.5f, 2f, 3.6f, 2f, 8f));
                        // 盾形下半段（弧线近似的折线）
                        g.DrawLines(p, pts(X, Y, 14f, 8f, 14f, 10.5f, 8f, 14.6f, 2f, 10.5f, 2f, 8f));
                        g.DrawLines(p, pts(X, Y, 5.5f, 7.8f, 7.4f, 9.8f, 10.8f, 5.6f));
                        break;

                    case UiIcon.Monitor:
                        g.DrawRectangle(p, X(1.8f), Y(2.6f), 12.4f * s, 8.2f * s);
                        g.DrawLines(p, pts(X, Y, 8f, 10.8f, 8f, 13.4f));
                        g.DrawLines(p, pts(X, Y, 4.8f, 13.4f, 11.2f, 13.4f));
                        break;

                    case UiIcon.Fleet:
                        g.DrawRectangle(p, X(2f), Y(2.2f), 12f * s, 3.6f * s);
                        g.DrawRectangle(p, X(2f), Y(9.8f), 12f * s, 3.6f * s);
                        g.DrawLines(p, pts(X, Y, 2f, 7.8f, 14f, 7.8f));
                        g.FillEllipse(p.Brush, X(11.4f), Y(3.3f), 1.6f * s, 1.6f * s);
                        g.FillEllipse(p.Brush, X(11.4f), Y(10.9f), 1.6f * s, 1.6f * s);
                        break;

                    case UiIcon.Settings:
                        g.DrawEllipse(p, X(5.4f), Y(5.4f), 5.2f * s, 5.2f * s);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4.0;
                            g.DrawLine(p,
                                X(8f + (float)Math.Cos(a) * 5.1f), Y(8f + (float)Math.Sin(a) * 5.1f),
                                X(8f + (float)Math.Cos(a) * 7.1f), Y(8f + (float)Math.Sin(a) * 7.1f));
                        }
                        break;

                    case UiIcon.Log:
                        g.DrawLines(p, pts(X, Y, 4f, 1.6f, 12f, 1.6f, 12f, 14.4f, 4f, 14.4f, 4f, 1.6f));
                        g.DrawLines(p, pts(X, Y, 6f, 5.4f, 10f, 5.4f));
                        g.DrawLines(p, pts(X, Y, 6f, 8f, 10f, 8f));
                        g.DrawLines(p, pts(X, Y, 6f, 10.6f, 9f, 10.6f));
                        break;

                    case UiIcon.Refresh:
                        g.DrawArc(p, X(2.8f), Y(2.8f), 10.4f * s, 10.4f * s, 30f, 280f);
                        g.DrawLines(p, pts(X, Y, 13.2f, 2.6f, 13.2f, 6.6f, 9.4f, 6.6f));
                        break;

                    case UiIcon.Check:
                        g.DrawLines(p, pts(X, Y, 2.6f, 8.6f, 6.4f, 12.4f, 13.4f, 3.8f));
                        break;

                    case UiIcon.Warning:
                        g.DrawLines(p, pts(X, Y, 8f, 1.8f, 14.6f, 13.6f, 1.4f, 13.6f, 8f, 1.8f));
                        g.DrawLines(p, pts(X, Y, 8f, 6f, 8f, 9.6f));
                        g.FillEllipse(p.Brush, X(7.4f), Y(11f), 1.5f * s, 1.5f * s);
                        break;

                    case UiIcon.Close:
                        g.DrawLines(p, pts(X, Y, 3.2f, 3.2f, 12.8f, 12.8f));
                        g.DrawLines(p, pts(X, Y, 12.8f, 3.2f, 3.2f, 12.8f));
                        break;

                    case UiIcon.Chevron:
                        g.DrawLines(p, pts(X, Y, 6f, 3f, 11f, 8f, 6f, 13f));
                        break;

                    case UiIcon.ChevronLeft:
                        g.DrawLines(p, pts(X, Y, 10f, 3f, 5f, 8f, 10f, 13f));
                        break;

                    case UiIcon.ChevronDown:
                        g.DrawLines(p, pts(X, Y, 3f, 6f, 8f, 11f, 13f, 6f));
                        break;

                    case UiIcon.Dot:
                        g.FillEllipse(p.Brush, X(5.5f), Y(5.5f), 5f * s, 5f * s);
                        break;

                    case UiIcon.Clock:
                        g.DrawEllipse(p, X(2.4f), Y(2.4f), 11.2f * s, 11.2f * s);
                        g.DrawLines(p, pts(X, Y, 8f, 4.6f, 8f, 8.4f, 11f, 10f));
                        break;

                    case UiIcon.Search:
                        g.DrawEllipse(p, X(2.6f), Y(2.6f), 8f * s, 8f * s);
                        g.DrawLines(p, pts(X, Y, 10f, 10f, 13.6f, 13.6f));
                        break;

                    case UiIcon.Folder:
                        g.DrawLines(p, pts(X, Y, 1.8f, 4f, 1.8f, 13f, 14.2f, 13f, 14.2f, 5.6f, 7.4f, 5.6f, 5.6f, 4f, 1.8f, 4f));
                        break;

                    case UiIcon.Database:
                        g.DrawEllipse(p, X(3f), Y(2.4f), 10f * s, 3.4f * s);
                        g.DrawLines(p, pts(X, Y, 3f, 2.4f, 3f, 13.6f, 13f, 13.6f, 13f, 2.4f));
                        g.DrawArc(p, X(3f), Y(6.2f), 10f * s, 3.4f * s, 0f, 180f);
                        g.DrawArc(p, X(3f), Y(10f), 10f * s, 3.4f * s, 0f, 180f);
                        break;

                    case UiIcon.Wrench:
                        g.DrawLines(p, pts(X, Y, 9.4f, 9.4f, 3.2f, 15.6f));
                        g.DrawArc(p, X(6.6f), Y(1.8f), 7.6f * s, 7.6f * s, 150f, 200f);
                        g.DrawLines(p, pts(X, Y, 10.2f, 4.4f, 12.4f, 6.6f, 9.4f, 9.4f));
                        break;

                    case UiIcon.Plus:
                        g.DrawLines(p, pts(X, Y, 8f, 2.6f, 8f, 13.4f));
                        g.DrawLines(p, pts(X, Y, 2.6f, 8f, 13.4f, 8f));
                        break;

                    case UiIcon.Minus:
                        g.DrawLines(p, pts(X, Y, 2.6f, 8f, 13.4f, 8f));
                        break;
                }
            }

            private static PointF[] pts(Func<float, float> X, Func<float, float> Y, params float[] v)
            {
                PointF[] result = new PointF[v.Length / 2];
                for (int i = 0; i < result.Length; i++)
                {
                    result[i] = new PointF(X(v[i * 2]), Y(v[i * 2 + 1]));
                }
                return result;
            }
        }
    }

    /// <summary>16px 网格线性图标枚举（规格 §4.9）。</summary>
    public enum UiIcon
    {
        None,
        Home,
        Shield,
        Monitor,
        Fleet,
        Settings,
        Log,
        Refresh,
        Check,
        Warning,
        Close,
        Chevron,
        ChevronLeft,
        ChevronDown,
        Dot,
        Clock,
        Search,
        Folder,
        Database,
        Wrench,
        Plus,
        Minus
    }

    /// <summary>图标视图控件：非交互，居中绘制 UiIcon，颜色随主题变化。</summary>
    public class UiIconView : UiComponentBase
    {
        private UiIcon _icon = UiIcon.None;
        private Color _color;

        public UiIconView()
            : this(UiIcon.None, 18)
        {
        }

        public UiIconView(UiIcon icon, int size)
        {
            _icon = icon;
            _color = Ui.Theme.TextSecondary;
            TabStop = false;
            Size = new Size(size, size);
        }

        protected override bool Interactive
        {
            get { return false; }
        }

        public void SetIcon(UiIcon icon)
        {
            if (_icon == icon) return;
            _icon = icon;
            Invalidate();
        }

        public void SetColor(Color c)
        {
            if (_color == c) return;
            _color = c;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.CardBg);
        }

        protected override void RenderContent(UiPaintArgs e)
        {
            if (_icon == UiIcon.None) return;
            int inset = Math.Max(1, Math.Min(Width, Height) / 8);
            Rectangle box = new Rectangle(inset, inset, Width - inset * 2, Height - inset * 2);
            Ui.Render.Icon(e.G, _icon, box, _color);
        }
    }
}
