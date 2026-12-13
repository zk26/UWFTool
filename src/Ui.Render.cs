using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Render.cs —— 绘制管线层（规格 §4.6，Ui 静态类的一部分）。
    // 统一所有绘制入口：圆角路径缓存 / 圆角填充 / 1px 半像素描边 / 唯一文字出口。
    // 组件里禁止再自行设置 SmoothingMode / PixelOffsetMode / 拼 TextFormatFlags。
    public static partial class Ui
    {
        public static partial class Render
        {
            private static Dictionary<long, GraphicsPath> _pathCache = new Dictionary<long, GraphicsPath>();
            private const int PathCacheMax = 1024;

            /// <summary>圆角矩形路径，按 (w, h, r) 缓存（规格 §4.6：禁止每次 OnPaint 重建并泄漏）。</summary>
            /// <remarks>返回缓存实例，调用方不得 Dispose。</remarks>
            public static GraphicsPath RoundRectPath(int w, int h, int r)
            {
                if (w < 1) w = 1;
                if (h < 1) h = 1;
                if (r < 0) r = 0;
                if (r * 2 > w) r = w / 2;
                if (r * 2 > h) r = h / 2;
                if (r < 2) r = 0;
                long key = (long)w * 100000000L + (long)h * 10000L + r;
                GraphicsPath p;
                if (_pathCache.TryGetValue(key, out p)) return p;

                p = new GraphicsPath();
                if (r <= 1)
                {
                    p.AddRectangle(new Rectangle(0, 0, w, h));
                }
                else
                {
                    int d = r * 2;
                    p.AddArc(0, 0, d, d, 180, 90);
                    p.AddArc(w - d, 0, d, d, 270, 90);
                    p.AddArc(w - d, h - d, d, d, 0, 90);
                    p.AddArc(0, h - d, d, d, 90, 90);
                    p.CloseFigure();
                }
                if (_pathCache.Count >= PathCacheMax)
                {
                    foreach (GraphicsPath old in _pathCache.Values) old.Dispose();
                    _pathCache.Clear();
                }
                _pathCache[key] = p;
                return p;
            }

            /// <summary>圆角填充（使用缓存路径）。</summary>
            public static void FillRound(Graphics g, Rectangle r, int radius, Color color)
            {
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(color))
                {
                    g.FillPath(b, RoundRectPath(r.Width, r.Height, radius));
                }
                g.SmoothingMode = old;
            }

            /// <summary>1px 圆角描边：矩形缩进半像素避免糊边（规格 §4.6 像素对齐）。</summary>
            public static void BorderRound(Graphics g, Rectangle r, int radius, Color color)
            {
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // 1px 描边画在半像素偏移处：路径内缩 0.5px
                using (GraphicsPath p = Ui.RoundRect(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), radius))
                using (Pen pen = new Pen(color, 1f))
                {
                    pen.Alignment = PenAlignment.Inset;
                    g.DrawPath(pen, p);
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
                g.SmoothingMode = old;
            }

            /// <summary>1px 直线描边（半像素对齐）。</summary>
            public static void BorderLine(Graphics g, Rectangle r, Color color)
            {
                using (Pen pen = new Pen(color, 1f))
                {
                    g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                }
            }

            /// <summary>统一文字旗标：左对齐单行省略（默认正文）。</summary>
            public const TextFormatFlags TextLeft =
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

            /// <summary>居中单行。</summary>
            public const TextFormatFlags TextCenter =
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine;

            /// <summary>左上对齐多行换行。</summary>
            public const TextFormatFlags TextWrap =
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;

            /// <summary>唯一文字出口（规格 §4.6：全文统一 TextRenderer，禁止与 DrawString 混用）。</summary>
            public static void Text(Graphics g, string text, System.Drawing.Font f, Rectangle r, Color c, TextFormatFlags flags)
            {
                if (string.IsNullOrEmpty(text)) return;
                TextRenderer.DrawText(g, text, f, r, c, flags);
            }

            public static void Text(Graphics g, string text, System.Drawing.Font f, Point p, Color c, TextFormatFlags flags)
            {
                if (string.IsNullOrEmpty(text)) return;
                TextRenderer.DrawText(g, text, f, p, c, flags);
            }

            public static Size Measure(string text, System.Drawing.Font f, Size proposed, TextFormatFlags flags)
            {
                if (string.IsNullOrEmpty(text)) return Size.Empty;
                return TextRenderer.MeasureText(text, f, proposed, flags);
            }
        }
    }
}
