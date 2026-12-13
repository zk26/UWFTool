using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Toast.cs —— 通知收编（规格 §4.10，消灭 D6）。
    // 完全自绘的轻量通知：无边框窗体 + Render 管线 + Theme 语义色，
    // 右上角堆叠（最多 3 个），3 秒后 Timer 驱动 alpha 淡出，
    // 不抢焦点（ShowWithoutActivation + WS_EX_NOACTIVATE），不影响 FleetRunner 回调封送。
    // DPI 缩放走 Ui.T.Scale。最终 AntdUI 从编译参数移除，输出目录不再有第二个 DLL。

    /// <summary>通知语义类型（对应 Ui.Theme 语义 Token）。</summary>
    public enum UiNotifyType
    {
        Info,
        Success,
        Warning,
        Danger
    }

    /// <summary>右上角自绘通知气泡。</summary>
    public class UiToast : Form
    {
        private const int MaxVisible = 3;
        private const int LifeMs = 3000;

        private static readonly List<UiToast> _active = new List<UiToast>();

        private readonly UiNotifyType _type;
        private readonly string _text;
        private System.Windows.Forms.Timer _life;
        private System.Windows.Forms.Timer _fade;
        private float _alpha = 1f;
        private Form _owner;

        private UiToast(Form owner, string text, UiNotifyType type)
        {
            _owner = owner;
            _text = text;
            _type = type;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            int w = Ui.T.Scale(280);
            int h = Ui.T.Scale(52);
            Size = new Size(w, h);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE：不抢焦点
                cp.ExStyle |= 0x00000008;  // WS_EX_TOPMOST
                return cp;
            }
        }

        /// <summary>显示通知：右上角内侧、堆叠最多 3 个、超出移除最旧、3 秒淡出。</summary>
        public static void Show(Form owner, string text, UiNotifyType type)
        {
            try
            {
                // 清掉已关闭/已淡出的残留
                for (int i = _active.Count - 1; i >= 0; i--)
                {
                    if (_active[i].IsDisposed || !_active[i].Visible) _active.RemoveAt(i);
                }
                while (_active.Count >= MaxVisible)
                {
                    UiToast oldest = _active[0];
                    _active.RemoveAt(0);
                    oldest.CloseToast();
                }

                UiToast t = new UiToast(owner, text, type);
                _active.Add(t);
                t.Place();
                t.Show();
                if (owner != null)
                {
                    owner.FormClosed += delegate { t.CloseToast(); };
                }

                t._life = new System.Windows.Forms.Timer();
                t._life.Interval = LifeMs;
                t._life.Tick += delegate
                {
                    t._life.Stop();
                    t.StartFade();
                };
                t._life.Start();
            }
            catch
            {
                // 通知失败不影响主流程
            }
        }

        private void Place()
        {
            Form f = _owner != null && !_owner.IsDisposed ? _owner : (Form.ActiveForm);
            if (f == null) return;
            int idx = _active.IndexOf(this);
            if (idx < 0) idx = 0;
            int gap = Ui.T.Scale(Ui.T.Space.Lg);
            int step = Height + Ui.T.Scale(Ui.T.Space.Sm);
            int x = f.Right - Width - gap;
            int y = f.Top + gap + Ui.T.Scale(56) + idx * step;   // 56：让开顶栏标题区
            Bounds = new Rectangle(x, y, Width, Height);
        }

        private void StartFade()
        {
            _fade = new System.Windows.Forms.Timer();
            _fade.Interval = 40;
            _fade.Tick += delegate
            {
                _alpha -= 0.09f;
                if (_alpha <= 0f)
                {
                    _fade.Stop();
                    CloseToast();
                    return;
                }
                try { Opacity = _alpha; } catch { }
            };
            _fade.Start();
        }

        private void CloseToast()
        {
            try
            {
                if (_life != null) { _life.Stop(); _life.Dispose(); _life = null; }
                if (_fade != null) { _fade.Stop(); _fade.Dispose(); _fade = null; }
                _active.Remove(this);
                if (!IsDisposed) Close();
            }
            catch
            {
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRegion();
        }

        private void ApplyRegion()
        {
            Ui.ApplyRegion(this, Ui.T.Radius.Control);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            // 圆角外透出桌面（Region 已裁剪，这里填容器底色即可）
            pevent.Graphics.Clear(Ui.Theme.Container);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            Ui.Render.FillRound(g, new Rectangle(0, 0, Width, Height), Ui.T.Radius.Control, Ui.Theme.Container);
            Ui.Render.BorderRound(g, r, Ui.T.Radius.Control, Ui.Theme.Border);

            Color strong;
            UiIcon icon;
            switch (_type)
            {
                case UiNotifyType.Success: strong = Ui.Theme.Success; icon = UiIcon.Check; break;
                case UiNotifyType.Warning: strong = Ui.Theme.Warning; icon = UiIcon.Warning; break;
                case UiNotifyType.Danger: strong = Ui.Theme.Danger; icon = UiIcon.Close; break;
                default: strong = Ui.Theme.Primary; icon = UiIcon.Dot; break;
            }

            int barW = Ui.T.Scale(3);
            using (GraphicsPath p = Ui.Render.RoundRectPath(Width, Height, Ui.T.Radius.Control))
            {
                Region old = g.Clip;
                g.SetClip(p, CombineMode.Intersect);
                using (SolidBrush barBrush = new SolidBrush(strong))
                {
                    g.FillRectangle(barBrush, 0, 0, barW, Height);
                }
                g.Clip = old;
                if (old != null) old.Dispose();
            }

            int iconSize = Ui.T.Scale(16);
            Ui.Render.Icon(g, icon, new Rectangle(Ui.T.Space.Lg, (Height - iconSize) / 2, iconSize, iconSize), strong);

            Rectangle textRect = new Rectangle(Ui.T.Space.Lg + iconSize + Ui.T.Space.Md, 0,
                Width - Ui.T.Space.Lg * 2 - iconSize - Ui.T.Space.Md, Height);
            Ui.Render.Text(g, _text, Ui.T.Font.Caption, textRect, Ui.Theme.Text, Ui.Render.TextWrap);
        }
    }
}
