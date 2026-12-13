using System;
using System.Drawing;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Base.cs —— 交互状态机层（规格 §4.8）。
    // UiComponentBase 统一订阅鼠标/焦点/可用性事件 → 计算 _state → Invalidate()；
    // OnPaint 只做：取 Ui.Render + Ui.StateOf(...) → 调用 RenderContent(UiPaintArgs e)。
    // 子类组件内禁止出现 if(isDark)：颜色一律来自 e.Colors / Ui.Theme.*。
    // 键盘可访问：TabStop = true 的交互子类必须用 e.Colors.FocusRing 画可见焦点环。

    /// <summary>传给 RenderContent 的绘制参数：状态与四态配色一次算好。</summary>
    public class UiPaintArgs
    {
        public Graphics G;
        public Rectangle Bounds;
        public Ui.UiState State;
        public Ui.StateColors Colors;
        public bool Dark;
    }

    /// <summary>
    /// 四态自绘组件基类（Normal / Hover / Pressed / Focused / Disabled）。
    /// 状态优先级：Disabled &gt; Pressed &gt; Focused &gt; Hover &gt; Normal。
    /// </summary>
    public abstract class UiComponentBase : Control
    {
        private bool _hover;
        private bool _pressed;
        private bool _focused;
        private Ui.UiState _state = Ui.UiState.Normal;

        protected UiComponentBase()
        {
            // 规格 §4.6：所有自绘组件统一这组 ControlStyles
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        /// <summary>当前交互状态（子类只读）。</summary>
        protected Ui.UiState State { get { return _state; } }

        /// <summary>子类声明自己的角色以决定四态配色（默认 Neutral）。</summary>
        protected virtual Ui.UiRole ResolveRole()
        {
            return Ui.UiRole.Neutral;
        }

        /// <summary>纯展示组件（如 Pill）可返回 false 关闭鼠标响应。</summary>
        protected virtual bool Interactive
        {
            get { return true; }
        }

        private void UpdateState()
        {
            Ui.UiState s;
            if (!Enabled) s = Ui.UiState.Disabled;
            else if (_pressed && Interactive) s = Ui.UiState.Pressed;
            else if (_focused && ShowFocusCues) s = Ui.UiState.Focused;
            else if (_hover && Interactive) s = Ui.UiState.Hover;
            else s = Ui.UiState.Normal;
            if (s != _state)
            {
                _state = s;
                Invalidate();
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            _pressed = false;
            UpdateState();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            UpdateState();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            UpdateState();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                UpdateState();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            UpdateState();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            _focused = true;
            UpdateState();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            _focused = false;
            UpdateState();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiPaintArgs a = new UiPaintArgs();
            a.G = e.Graphics;
            a.Bounds = new Rectangle(0, 0, Width, Height);
            a.State = _state;
            a.Colors = Ui.StateOf(_state, ResolveRole());
            a.Dark = Ui.Dark;
            RenderContent(a);
        }

        /// <summary>子类唯一需要实现的绘制入口。</summary>
        protected abstract void RenderContent(UiPaintArgs e);
    }

    /// <summary>
    /// 空状态占位（规格 §4.3 Xxxl/Huge 留白语义 + §4.9 图标）：图标 + 主文字 + 副文字垂直居中，
    /// 替代"一行灰字"式空提示。非交互，颜色随主题。
    /// </summary>
    public class UiEmptyState : UiComponentBase
    {
        private UiIcon _icon;
        private string _main = "";
        private string _sub = "";

        public UiEmptyState(UiIcon icon, string main, string sub)
        {
            _icon = icon;
            _main = main == null ? "" : main;
            _sub = sub == null ? "" : sub;
            TabStop = false;
            BackColor = Ui.CardBg;
        }

        protected override bool Interactive
        {
            get { return false; }
        }

        /// <summary>兼容旧"整串文本"调用：第一段非空行为主文字，其余合并为副文字。</summary>
        public void SetText(string combined)
        {
            if (combined == null) combined = "";
            string[] parts = combined.Replace("\r\n", "\n").Split('\n');
            _main = "";
            _sub = "";
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Trim().Length == 0) continue;
                if (_main.Length == 0) _main = parts[i].Trim();
                else _sub = (_sub.Length == 0 ? "" : _sub + "  ") + parts[i].Trim();
            }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            pevent.Graphics.Clear(Ui.CardBg);
        }

        protected override void RenderContent(UiPaintArgs e)
        {
            Graphics g = e.G;
            int iconSize = Ui.T.Scale(44);
            int iconY = Height / 2 - iconSize - Ui.T.Space.Md - 8;
            if (iconY < Ui.T.Space.Lg) iconY = Ui.T.Space.Lg;
            if (_icon != UiIcon.None)
            {
                Ui.Render.Icon(g, _icon, new Rectangle((Width - iconSize) / 2, iconY, iconSize, iconSize),
                               Ui.Theme.TextTertiary);
            }
            int y = iconY + iconSize + Ui.T.Space.Md;
            Ui.Render.Text(g, _main, Ui.T.Font.Caption, new Rectangle(0, y, Width, 18), Ui.Theme.TextSecondary,
                           Ui.Render.TextCenter);
            if (_sub.Length > 0)
            {
                Ui.Render.Text(g, _sub, Ui.T.Font.Tiny, new Rectangle(Ui.T.Space.Lg, y + 22,
                               Width - Ui.T.Space.Lg * 2, 20), Ui.Theme.TextTertiary, Ui.Render.TextCenter);
            }
        }
    }
}

