using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace UwfTeacher
{
    // Ui.Tokens.cs —— 设计系统 Token 层（规格 §4.1~§4.5）。
    // 本文件是 partial Ui 的一部分：色值字段存储与主题切换/Remap 机制仍在 Ui.cs，
    // 这里提供 Ui.T（间距/圆角/字体/尺寸/DPI 缩放）、Ui.Theme（亮暗色板表 + 查询）、
    // Ui.StateOf（四态配色查询，规格 §4.2 四态规则）。
    public static partial class Ui
    {
        /// <summary>交互组件的角色（决定四态配色走哪一套）。</summary>
        public enum UiRole
        {
            Primary,
            Neutral,
            Success,
            Warning,
            Danger,
            Ghost
        }

        /// <summary>四态配色查询结果（规格 §4.8：组件内禁止 if(isDark)，一律查这里）。</summary>
        public struct StateColors
        {
            public Color Back;
            public Color Border;
            public Color Fore;
            public Color FocusRing;
        }

        /// <summary>四态枚举（规格 §4.8）。被 Ui.Base.cs 的 UiComponentBase 使用。</summary>
        public enum UiState
        {
            Normal,
            Hover,
            Pressed,
            Focused,
            Disabled
        }

        /// <summary>排版节奏 Token：间距 / 圆角 / 字体 / 控件尺寸 / DPI 缩放。</summary>
        public static class T
        {
            /// <summary>4px 基准网格间距（规格 §4.3）。同级间距必须相等，禁止非网格值。</summary>
            public static class Space
            {
                public const int Xs = 4;      // 图标与文字间隙、Pill 内边距
                public const int Sm = 8;      // 控件内紧凑间距
                public const int Md = 12;     // 标题与内容间距、列表项间距
                public const int Lg = 16;     // Card 内边距（默认）、Card 之间间距
                public const int Xl = 20;     // 紧凑区块间距
                public const int Xxl = 24;    // 页面外边距、区块之间间距
                public const int Xxxl = 32;   // 大区块分隔、空状态留白
                public const int Huge = 48;   // 空状态大留白
            }

            /// <summary>圆角（规格 §4.4）：客户区 Card 半径 10，比 CSkin 窗体圆角小一档。</summary>
            public static class Radius
            {
                public const int Control = 6;   // Button / NavButton / 输入框
                public const int Card = 10;     // Card / StatCard / 面板
                public const int Focus = Control + 2;  // 焦点环
                public static int Pill(int height) { return height / 2; }
            }

            /// <summary>常用控件尺寸（4px 网格对齐）。</summary>
            public static class Size
            {
                public const int ButtonHeight = 36;
                public const int InputHeight = 32;
                public const int NavHeight = 40;
                public const int PillHeight = 26;
                public const int GridHeadHeight = 38;
                public const int GridRowHeight = 34;
                public const int StepRowHeight = 76;
            }

            /// <summary>字体阶梯（规格 §4.5）。全部实例按 (字号, 样式, 家族) 缓存，OnPaint 只取不 new。</summary>
            /// <remarks>阶梯字号按 96DPI 像素值定义（Display 28px ...），换算为 pt = px * 3/4。</remarks>
            public static class Font
            {
                private static Dictionary<long, System.Drawing.Font> _cache = new Dictionary<long, System.Drawing.Font>();
                private static string _family;

                public static readonly System.Drawing.Font Display = Get(21f, FontStyle.Bold);       // 28px StatCard 主数值
                public static readonly System.Drawing.Font H1 = Get(15f, FontStyle.Bold);            // 20px 页面主标题
                public static readonly System.Drawing.Font H2 = Get(12f, FontStyle.Bold);            // 16px 卡片/区块标题
                public static readonly System.Drawing.Font Body = Get(9.75f, FontStyle.Regular);     // 13px 正文默认
                public static readonly System.Drawing.Font BodyStrong = Get(9.75f, FontStyle.Bold);  // 13px 正文强调
                public static readonly System.Drawing.Font Caption = Get(9f, FontStyle.Regular);     // 12px 次要说明、单位
                public static readonly System.Drawing.Font CaptionStrong = Get(9f, FontStyle.Bold);
                public static readonly System.Drawing.Font Tiny = Get(8.25f, FontStyle.Regular);     // 11px 辅助文字、时间戳
                public static readonly System.Drawing.Font Mono = Get(9f, FontStyle.Regular, "Consolas");
                public static readonly System.Drawing.Font MonoB = Get(9f, FontStyle.Bold, "Consolas");

                /// <summary>字体回退链（规格 §4.5）：YaHei UI → YaHei → SimSun，老系统可能没有 YaHei UI。</summary>
                public static string Family
                {
                    get
                    {
                        if (_family != null) return _family;
                        string[] chain = new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimSun" };
                        foreach (string name in chain)
                        {
                            try
                            {
                                using (System.Drawing.FontFamily probe = new System.Drawing.FontFamily(name))
                                {
                                    _family = probe.Name;
                                    return _family;
                                }
                            }
                            catch
                            {
                            }
                        }
                        _family = System.Drawing.SystemFonts.DefaultFont.FontFamily.Name;
                        return _family;
                    }
                }

                /// <summary>字体缓存唯一出口：相同 (pt, style, family) 返回同一实例。</summary>
                public static System.Drawing.Font Get(float pt, FontStyle style)
                {
                    return Get(pt, style, null);
                }

                public static System.Drawing.Font Get(float pt, FontStyle style, string family)
                {
                    string fam = family == null ? Family : family;
                    long key = (long)Math.Round(pt * 100f) * 1000000L + (int)style * 1000L + (uint)fam.GetHashCode() % 1000L;
                    System.Drawing.Font f;
                    if (_cache.TryGetValue(key, out f)) return f;
                    f = new System.Drawing.Font(fam, pt, style);
                    _cache[key] = f;
                    return f;
                }
            }

            private static float _dpi = 0f;

            /// <summary>DPI 缩放单一出口（规格 §4.7）：所有像素尺寸计算走这里。</summary>
            public static int Scale(int px)
            {
                float dpi = Dpi();
                if (dpi <= 96f) return px;
                return (int)Math.Round(px * dpi / 96f);
            }

            /// <summary>浮点缩放（线宽、圆角等非整数场景）。</summary>
            public static float ScaleF(float px)
            {
                float dpi = Dpi();
                if (dpi <= 96f) return px;
                return px * dpi / 96f;
            }

            private static float Dpi()
            {
                if (_dpi <= 0f)
                {
                    try
                    {
                        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                        {
                            _dpi = g.DpiX;
                        }
                    }
                    catch
                    {
                        _dpi = 96f;
                    }
                    if (_dpi <= 0f) _dpi = 96f;
                }
                return _dpi;
            }
        }

        /// <summary>当前主题色查询（规格 §4.1：亮/暗切换时换整张表）。委托到 Ui.cs 的静态属性。</summary>
        public static class Theme
        {
            public static Color Primary { get { return Ui.Accent; } }
            public static Color PrimaryHover { get { return Ui.AccentHover; } }
            public static Color PrimaryActive { get { return Ui.AccentDark; } }
            public static Color Info { get { return Ui.Accent; } }
            public static Color Bg { get { return Ui.Bg; } }
            public static Color Container { get { return Ui.CardBg; } }
            public static Color ContainerSub { get { return Ui.RawBg; } }
            public static Color Border { get { return Ui.Border; } }
            public static Color BorderHover { get { return Ui.BorderStrong; } }
            public static Color Divider { get { return Ui.GridLine; } }
            public static Color Text { get { return Ui.TextColor; } }
            public static Color TextSecondary { get { return Ui.Muted; } }
            public static Color TextTertiary { get { return Ui.MutedLight; } }
            public static Color Success { get { return Ui.Green; } }
            public static Color Warning { get { return Ui.Amber; } }
            public static Color Danger { get { return Ui.Red; } }
            public static Color Sidebar { get { return Ui.Sidebar; } }
            public static Color SidebarHover { get { return Ui.SidebarHover; } }
            public static Color SidebarSelected { get { return Ui.SidebarSelected; } }
            public static Color SidebarText { get { return Ui.SidebarText; } }
            public static Color InputBg { get { return Ui.InputBg; } }
            public static Color SoftBlue { get { return Ui.SoftBlue; } }
            public static Color SoftGreen { get { return Ui.SoftGreen; } }
            public static Color SoftAmber { get { return Ui.SoftAmber; } }
            public static Color SoftRed { get { return Ui.SoftRed; } }
            public static Color SoftGray { get { return Ui.SoftGray; } }
            public static Color TintIndigo { get { return Ui.TintIndigo; } }
            public static Color TintBlue { get { return Ui.TintBlue; } }
            public static Color TintGreen { get { return Ui.TintGreen; } }
            public static Color TintAmber { get { return Ui.TintAmber; } }
            public static Color TintRed { get { return Ui.TintRed; } }
            public static Color Indigo { get { return Ui.Indigo; } }
            public static Color GridHeadBg { get { return Ui.GridHeadBg; } }
            public static Color GridHeadFg { get { return Ui.GridHeadFg; } }
            public static Color GridAlt { get { return Ui.GridAlt; } }
            public static Color GridSel { get { return Ui.GridSel; } }
            public static Color GridLine { get { return Ui.GridLine; } }

            /// <summary>
            /// 亮色 Token 表（规格 §4.2 色板 + 本应用补充的侧栏/软底色）。
            /// 顺序与 Names 一致；SetPalette 按序取值，BuildPairs 按序配对。
            /// 注意：同一亮色值不允许对应不同暗色值（Remap 配对要求一一对应）。
            /// </summary>
            public static Color[] LightTable()
            {
                return new Color[]
                {
                    X(22, 119, 255),   // Primary  #1677FF
                    X(64, 150, 255),   // PrimaryHover #4096FF
                    X(9, 88, 217),     // PrimaryActive #0958D9
                    X(22, 119, 255),   // Info = Primary
                    X(242, 244, 248),  // Bg  略深一档，让白卡浮起来（shadcn: canvas 与 card 必须有层次差）
                    X(255, 255, 255),  // Container #FFFFFF
                    X(250, 251, 252),  // ContainerSub #FAFBFC
                    X(228, 233, 240),  // Border #E4E9F0
                    X(201, 210, 222),  // BorderHover #C9D2DE
                    X(239, 242, 245),  // Divider #EFF2F5
                    X(31, 35, 41),     // Text #1F2329
                    X(100, 106, 115),  // TextSecondary #646A73
                    X(143, 149, 158),  // TextTertiary #8F959E
                    X(0, 180, 42),     // Success #00B42A
                    X(255, 125, 0),    // Warning #FF7D00
                    X(245, 63, 63),    // Danger #F53F3F
                    X(240, 243, 248),  // Sidebar  比 Bg 再沉一档（Linear：侧栏不抢主内容的注意力）
                    X(232, 236, 243),  // SidebarHover
                    X(223, 232, 246),  // SidebarSelected
                    X(71, 85, 110),    // SidebarText
                    X(255, 255, 255),  // InputBg = Container
                    X(235, 243, 255),  // SoftBlue 主色软底
                    X(232, 248, 240),  // SoftGreen
                    X(255, 247, 230),  // SoftAmber
                    X(254, 238, 238),  // SoftRed
                    X(241, 244, 249),  // SoftGray
                    X(240, 243, 255),  // TintIndigo
                    X(235, 243, 255),  // TintBlue = SoftBlue
                    X(232, 248, 240),  // TintGreen = SoftGreen
                    X(255, 247, 230),  // TintAmber = SoftAmber
                    X(254, 238, 238),  // TintRed = SoftRed
                    X(79, 70, 229),    // Indigo
                    X(245, 248, 252),  // GridHeadBg 比 ContainerSub 再深一档，表头形成一条带
                    X(100, 106, 115),  // GridHeadFg = TextSecondary
                    X(250, 251, 253),  // GridAlt  极淡斑马纹（Stripe：网格线要"融进"背景）
                    X(232, 240, 254),  // GridSel
                    X(239, 242, 245),  // GridLine = Divider
                    X(250, 251, 252)   // RawBg = ContainerSub
                };
            }

            /// <summary>暗色 Token 表，顺序与 Names/LightTable 一致。</summary>
            public static Color[] DarkTable()
            {
                return new Color[]
                {
                    X(60, 140, 255),   // Primary  #3C8CFF
                    X(92, 163, 255),   // PrimaryHover #5CA3FF
                    X(43, 114, 219),   // PrimaryActive #2B72DB
                    X(60, 140, 255),   // Info = Primary
                    X(15, 17, 20),     // Bg  #0F1114 背景层压最深（Linear 暗色：背景/表面/抬升三级递进）
                    X(30, 33, 39),     // Container #1E2127 表面层提亮，与 Bg 层差 15
                    X(38, 42, 49),     // ContainerSub #262A31
                    X(46, 51, 59),     // Border #2E333B
                    X(60, 67, 78),     // BorderHover #3C434E
                    X(44, 49, 57),     // Divider #2C3139
                    X(230, 232, 235),  // Text #E6E8EB
                    X(154, 160, 169),  // TextSecondary #9AA0A9
                    X(107, 114, 128),  // TextTertiary #6B7280
                    X(55, 214, 122),   // Success #37D67A
                    X(255, 169, 64),   // Warning #FFA940
                    X(247, 101, 96),   // Danger #F76560
                    X(11, 13, 16),     // Sidebar 最深层
                    X(32, 36, 43),     // SidebarHover
                    X(36, 45, 58),     // SidebarSelected
                    X(134, 150, 176),  // SidebarText
                    X(30, 33, 39),     // InputBg = Container
                    X(30, 44, 72),     // SoftBlue
                    X(22, 48, 42),     // SoftGreen
                    X(52, 42, 24),     // SoftAmber
                    X(56, 32, 32),     // SoftRed
                    X(28, 36, 52),     // SoftGray
                    X(32, 42, 72),     // TintIndigo
                    X(30, 44, 72),     // TintBlue = SoftBlue
                    X(22, 48, 42),     // TintGreen = SoftGreen
                    X(52, 42, 24),     // TintAmber = SoftAmber
                    X(56, 32, 32),     // TintRed = SoftRed
                    X(129, 140, 248),  // Indigo
                    X(42, 46, 54),     // GridHeadBg 表头带在 Container 上更明显
                    X(154, 160, 169),  // GridHeadFg = TextSecondary
                    X(24, 26, 31),     // GridAlt 斑马纹跟随新层级
                    X(36, 42, 54),     // GridSel
                    X(44, 49, 57),     // GridLine = Divider
                    X(38, 42, 49)      // RawBg = ContainerSub
                };
            }
        }

        private static Color X(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }

        /// <summary>叠层混色（规格 §4.2）：把 layer 以 alphaPct% 叠到 baseColor 上。</summary>
        internal static Color Overlay(Color baseColor, Color layer, int alphaPct)
        {
            float t = alphaPct / 100f;
            return Color.FromArgb(
                (int)Math.Round(baseColor.R + (layer.R - baseColor.R) * t),
                (int)Math.Round(baseColor.G + (layer.G - baseColor.G) * t),
                (int)Math.Round(baseColor.B + (layer.B - baseColor.B) * t));
        }

        /// <summary>焦点环颜色：Primary @ 20% alpha（规格 §4.2）。</summary>
        public static Color FocusRing()
        {
            return Color.FromArgb(51, Accent);
        }

        /// <summary>四态配色查询（规格 §4.2 四态规则 + §4.8）。组件内禁止 if(isDark)，一律查这里。</summary>
        public static StateColors StateOf(UiState state)
        {
            return StateOf(state, UiRole.Neutral);
        }

        public static StateColors StateOf(UiState state, UiRole role)
        {
            StateColors s;
            Color pressLayer = Dark ? Color.White : Color.Black;

            if (state == UiState.Disabled)
            {
                // Disabled：文字 TextTertiary、填充 ContainerSub、描边 Border、无焦点环
                s.Back = Theme.ContainerSub;
                s.Border = Theme.Border;
                s.Fore = Theme.TextTertiary;
                s.FocusRing = Color.Empty;
                return s;
            }

            switch (role)
            {
                case UiRole.Primary:
                    s.Fore = Color.White;
                    s.Border = Color.Empty;
                    s.FocusRing = state == UiState.Focused ? FocusRing() : Color.Empty;
                    if (state == UiState.Hover) s.Back = Theme.PrimaryHover;
                    else if (state == UiState.Pressed) s.Back = Theme.PrimaryActive;
                    else s.Back = Theme.Primary;
                    return s;

                case UiRole.Danger:
                    s.Fore = Color.White;
                    s.Border = Color.Empty;
                    s.FocusRing = state == UiState.Focused ? FocusRing() : Color.Empty;
                    if (state == UiState.Hover) s.Back = Overlay(Theme.Danger, Color.White, 10);
                    else if (state == UiState.Pressed) s.Back = Overlay(Theme.Danger, pressLayer, 12);
                    else s.Back = Theme.Danger;
                    return s;

                case UiRole.Success:
                case UiRole.Warning:
                    Color soft = role == UiRole.Success ? SoftGreen : SoftAmber;
                    Color strong = role == UiRole.Success ? Theme.Success : Theme.Warning;
                    s.Fore = strong;
                    s.Back = soft;
                    s.Border = Overlay(strong, soft, 55);
                    s.FocusRing = state == UiState.Focused ? FocusRing() : Color.Empty;
                    if (state == UiState.Hover) s.Back = Overlay(soft, strong, 10);
                    else if (state == UiState.Pressed) s.Back = Overlay(soft, strong, 18);
                    return s;

                case UiRole.Ghost:
                    s.Fore = state == UiState.Hover || state == UiState.Pressed ? Theme.Text : Theme.TextSecondary;
                    s.Back = Theme.Container;
                    s.Border = Theme.Border;
                    s.FocusRing = state == UiState.Focused ? FocusRing() : Color.Empty;
                    if (state == UiState.Hover) { s.Back = Overlay(Theme.Container, Color.White, 8); s.Border = Theme.BorderHover; }
                    else if (state == UiState.Pressed) { s.Back = Overlay(Theme.Container, pressLayer, 12); s.Border = Theme.BorderHover; }
                    return s;

                default: // Neutral
                    s.Back = Theme.Container;
                    s.Border = Theme.Border;
                    s.Fore = Theme.Text;
                    s.FocusRing = state == UiState.Focused ? FocusRing() : Color.Empty;
                    if (state == UiState.Hover) { s.Back = Overlay(Theme.Container, Color.White, 8); s.Border = Theme.BorderHover; }
                    else if (state == UiState.Pressed) { s.Back = Overlay(Theme.Container, pressLayer, 12); s.Border = Theme.BorderHover; }
                    return s;
            }
        }
    }
}
