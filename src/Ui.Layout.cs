using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Layout.cs —— 布局容器层（规格 §4.7）。
    // 三个轻量容器只重写 OnLayout，不做自绘；布局读子控件自带的 Margin，
    // 尺寸计算走 Ui.T.Scale（DPI 单一出口）。页面中禁止再出现
    // Location = new Point(...) / Size = new Size(...) 硬编码（P5 逐页迁移）。
    //
    // 注意：AutoScaleMode 是 ContainerControl 的属性，Panel 上不可用；
    // 容器的 DPI 适配统一走 Ui.T.Scale（在最终验收报告中说明该偏差与理由）。

    /// <summary>
    /// 顺序堆叠容器：子控件按加入顺序排布（垂直或水平），间距 = Spacing（默认 Ui.T.Space.Md），
    /// 横向铺满内容宽（垂直模式）/ 铺满内容高（水平模式）；子控件显式高（宽）生效，
    /// 通过 SetFill(control, weight) 的子控件按权重分配剩余空间。
    /// </summary>
    public class UiStack : Panel
    {
        private Orientation _orientation = Orientation.Vertical;
        private int _spacing = Ui.T.Space.Md;
        private bool _scaled;
        private readonly Dictionary<Control, float> _fill = new Dictionary<Control, float>();

        public UiStack()
        {
            BackColor = Color.Transparent;
            Margin = new Padding(0);
        }

        public Orientation Orientation
        {
            get { return _orientation; }
            set { _orientation = value; PerformLayout(); }
        }

        /// <summary>子控件间距（像素，自动按 DPI 缩放）。</summary>
        public int Spacing
        {
            get { return _spacing; }
            set { _spacing = value; PerformLayout(); }
        }

        /// <summary>让子控件按权重分配剩余空间（weight &lt;= 0 表示用显式尺寸）。</summary>
        public void SetFill(Control c, float weight)
        {
            if (weight > 0) _fill[c] = weight;
            else _fill.Remove(c);
            PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_scaled)
            {
                // 已经按 DPI 缩放过一次就不再缩（Spacing 语义是 96DPI 像素）
            }
            else
            {
                _scaled = true;
                _spacing = Ui.T.Scale(_spacing);
            }

            int padL = Padding.Left, padT = Padding.Top, padR = Padding.Right, padB = Padding.Bottom;
            int availW = ClientSize.Width - padL - padR;
            int availH = ClientSize.Height - padT - padB;
            if (availW <= 0 || availH <= 0) return;

            List<Control> items = new List<Control>();
            foreach (Control c in Controls)
            {
                if (c != null && c.Visible) items.Add(c);
            }
            if (items.Count == 0) return;

            if (_orientation == Orientation.Vertical)
            {
                int spacingTotal = _spacing * (items.Count - 1);
                int fixedH = spacingTotal;
                float weightSum = 0f;
                foreach (Control c in items)
                {
                    fixedH += c.Margin.Vertical;
                    float w;
                    if (_fill.TryGetValue(c, out w)) weightSum += w;
                    else fixedH += c.Height;
                }
                int flex = availH - fixedH;
                if (flex < 0) flex = 0;

                int top = padT;
                foreach (Control c in items)
                {
                    Padding m = c.Margin;
                    int w = availW - m.Left - m.Right;
                    if (w < 0) w = 0;
                    int h;
                    float weight;
                    if (_fill.TryGetValue(c, out weight) && weight > 0 && flex > 0)
                    {
                        h = weightSum > 0 ? (int)Math.Round(flex * weight / weightSum) : 0;
                    }
                    else
                    {
                        h = c.Height;
                    }
                    if (h < 0) h = 0;
                    c.SetBounds(padL + m.Left, top + m.Top, w, h);
                    top += m.Top + h + m.Bottom + _spacing;
                }
            }
            else
            {
                int spacingTotal = _spacing * (items.Count - 1);
                int fixedW = spacingTotal;
                float weightSum = 0f;
                foreach (Control c in items)
                {
                    fixedW += c.Margin.Horizontal;
                    float w;
                    if (_fill.TryGetValue(c, out w)) weightSum += w;
                    else fixedW += c.Width;
                }
                int flex = availW - fixedW;
                if (flex < 0) flex = 0;

                int left = padL;
                foreach (Control c in items)
                {
                    Padding m = c.Margin;
                    int h = availH - m.Top - m.Bottom;
                    if (h < 0) h = 0;
                    int w;
                    float weight;
                    if (_fill.TryGetValue(c, out weight) && weight > 0 && flex > 0)
                    {
                        w = weightSum > 0 ? (int)Math.Round(flex * weight / weightSum) : 0;
                    }
                    else
                    {
                        w = c.Width;
                    }
                    if (w < 0) w = 0;
                    c.SetBounds(left + m.Left, padT + m.Top, w, h);
                    left += m.Left + w + m.Right + _spacing;
                }
            }
        }
    }

    /// <summary>
    /// 停靠容器：按子控件加入顺序依次处理 Dock=Top/Bottom/Left/Right，
    /// 最后一个 Dock=Fill 的子控件占据剩余空间；Margin 参与占位。
    /// </summary>
    public class UiDock : Panel
    {
        public UiDock()
        {
            BackColor = Color.Transparent;
            Margin = new Padding(0);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Rectangle work = ClientRectangle;
            work.X += Padding.Left; work.Y += Padding.Top;
            work.Width -= Padding.Horizontal; work.Height -= Padding.Vertical;
            if (work.Width <= 0 || work.Height <= 0) return;

            Control fillLast = null;
            List<Control> items = new List<Control>();
            foreach (Control c in Controls)
            {
                if (c == null || !c.Visible) continue;
                items.Add(c);
                if (c.Dock == DockStyle.Fill) fillLast = c;   // 最后一个 Fill 生效
            }

            foreach (Control c in items)
            {
                if (c == fillLast) continue;
                DockStyle d = c.Dock;
                Padding m = c.Margin;
                if (d == DockStyle.Top)
                {
                    int h = c.Height + m.Vertical;
                    if (h > work.Height) h = work.Height;
                    c.SetBounds(work.Left + m.Left, work.Top + m.Top,
                        Math.Max(0, work.Width - m.Horizontal), c.Height);
                    work.Y += h; work.Height -= h;
                }
                else if (d == DockStyle.Bottom)
                {
                    int h = c.Height + m.Vertical;
                    if (h > work.Height) h = work.Height;
                    c.SetBounds(work.Left + m.Left, work.Bottom - h + m.Bottom,
                        Math.Max(0, work.Width - m.Horizontal), c.Height);
                    work.Height -= h;
                }
                else if (d == DockStyle.Left)
                {
                    int w = c.Width + m.Horizontal;
                    if (w > work.Width) w = work.Width;
                    c.SetBounds(work.Left + m.Left, work.Top + m.Top,
                        c.Width, Math.Max(0, work.Height - m.Vertical));
                    work.X += w; work.Width -= w;
                }
                else if (d == DockStyle.Right)
                {
                    int w = c.Width + m.Horizontal;
                    if (w > work.Width) w = work.Width;
                    c.SetBounds(work.Right - w + m.Right, work.Top + m.Top,
                        c.Width, Math.Max(0, work.Height - m.Vertical));
                    work.Width -= w;
                }
                else
                {
                    // 无 Dock 的子控件：保持显式位置不动（调用者自行决定）
                }
            }

            if (fillLast != null && work.Width > 0 && work.Height > 0)
            {
                Padding m = fillLast.Margin;
                fillLast.SetBounds(work.Left + m.Left, work.Top + m.Top,
                    Math.Max(0, work.Width - m.Horizontal), Math.Max(0, work.Height - m.Vertical));
            }
        }
    }

    /// <summary>
    /// 网格容器：列等分；行高可逐行定义为固定值（SetRowHeight，按 DPI 缩放）或等分；
    /// 子控件通过 SetCell(control, row, col, colSpan) 放置，支持横向跨列。
    /// </summary>
    public class UiGrid : Panel
    {
        private int _cols = 1;
        private int _rows = 1;
        private int[] _rowPx;                       // 固定行高（96DPI 像素），0 = 等分
        private bool _rowsScaled;
        private readonly Dictionary<Control, int[]> _cells = new Dictionary<Control, int[]>();

        public UiGrid()
            : this(1, 1)
        {
        }

        public UiGrid(int cols, int rows)
        {
            BackColor = Color.Transparent;
            Margin = new Padding(0);
            _cols = Math.Max(1, cols);
            _rows = Math.Max(1, rows);
            _rowPx = new int[_rows];
        }

        /// <summary>设置行高：px &gt; 0 为固定值（DPI 自动缩放），0 为等分剩余空间。</summary>
        public void SetRowHeight(int row, int px)
        {
            if (row < 0 || row >= _rows) return;
            _rowPx[row] = Math.Max(0, px);
            PerformLayout();
        }

        /// <summary>把子控件放到 (row, col)，colSpan 支持横向跨列。</summary>
        public void SetCell(Control c, int row, int col, int colSpan)
        {
            if (row < 0 || row >= _rows || col < 0 || col >= _cols) return;
            _cells[c] = new int[] { row, col, Math.Max(1, colSpan) };
            if (!Controls.Contains(c)) Controls.Add(c);
            PerformLayout();
        }

        public void SetCell(Control c, int row, int col)
        {
            SetCell(c, row, col, 1);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!_rowsScaled)
            {
                _rowsScaled = true;
                for (int i = 0; i < _rowPx.Length; i++)
                {
                    if (_rowPx[i] > 0) _rowPx[i] = Ui.T.Scale(_rowPx[i]);
                }
            }

            int padL = Padding.Left, padT = Padding.Top, padR = Padding.Right, padB = Padding.Bottom;
            int availW = ClientSize.Width - padL - padR;
            int availH = ClientSize.Height - padT - padB;
            if (availW <= 0 || availH <= 0) return;

            int colW = availW / _cols;

            // 行高分配：固定行占定值，其余等分
            int[] rowH = new int[_rows];
            int fixedTotal = 0;
            int autoRows = 0;
            for (int i = 0; i < _rows; i++)
            {
                if (_rowPx[i] > 0) { rowH[i] = _rowPx[i]; fixedTotal += rowH[i]; }
                else autoRows++;
            }
            int autoH = _rows > 0 ? Math.Max(0, (availH - fixedTotal) / (autoRows > 0 ? autoRows : _rows)) : 0;
            for (int i = 0; i < _rows; i++)
            {
                if (_rowPx[i] <= 0) rowH[i] = autoH;
            }

            foreach (Control c in Controls)
            {
                int[] cell;
                if (c == null || !c.Visible || !_cells.TryGetValue(c, out cell)) continue;
                int row = cell[0], col = cell[1], span = cell[2];
                if (row >= _rows || col >= _cols) continue;
                if (col + span > _cols) span = _cols - col;

                Padding m = c.Margin;
                int x = padL + col * colW + m.Left;
                int w = colW * span - m.Left - m.Right;
                int y = padT;
                for (int i = 0; i < row; i++) y += rowH[i];
                int h = rowH[row] - m.Top - m.Bottom;
                if (w < 0) w = 0;
                if (h < 0) h = 0;
                c.SetBounds(x, y + m.Top, w, h);
            }
        }
    }
}
