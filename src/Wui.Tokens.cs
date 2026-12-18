using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace UwfTeacher
{
    /// <summary>
    /// WPF 渲染层的设计 Token（纯代码，无 XAML）。
    /// 色板以 Brush 放进 Application 资源，控件一律 SetResourceReference 引用；
    /// 切换主题 = 整本字典换掉，所有 DynamicResource 引用自动更新，无需遍历控件树。
    /// </summary>
    public static partial class Wui
    {
        // ---------------------------------------------------------------- 资源键
        public const string KBg = "Bg";                 // 窗口/页面底色
        public const string KCard = "Card";             // 卡片
        public const string KCardSub = "CardSub";       // 输入框底 / hover 面
        public const string KInputBg = "InputBg";
        public const string KBorder = "Border";
        public const string KBorderStrong = "BorderStrong";
        public const string KText = "Text";
        public const string KTextMut = "TextMut";       // 次要文字
        public const string KTextMut2 = "TextMut2";     // 辅助文字
        public const string KAccent = "Accent";
        public const string KAccentHover = "AccentHover";
        public const string KAccentSoft = "AccentSoft"; // 主色软底（选中行/焦点面）
        public const string KGreen = "Green";
        public const string KGreenSoft = "GreenSoft";
        public const string KAmber = "Amber";
        public const string KAmberSoft = "AmberSoft";
        public const string KRed = "Red";
        public const string KRedSoft = "RedSoft";
        public const string KSidebar = "Sidebar";       // 侧栏底（亮暗主题都保持深色）
        public const string KTopBar = "TopBar";         // 顶栏底（默认与卡片同色，可自定义）
        public const string KSidebarSel = "SidebarSel";
        public const string KSidebarText = "SidebarText";
        public const string KSidebarMut = "SidebarMut";
        public const string KDivider = "Divider";
        public const string KShadow = "Shadow";         // 弹窗投影色

        public static bool Dark { get; private set; }

        /// <summary>主题切换后通知（窗口标题栏等需要重算的地方订阅）。</summary>
        public static event Action ThemeChanged;

        // ---------------------------------------------------------------- 字体
        public static readonly FontFamily FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        public static readonly FontFamily MonoFamily = new FontFamily("Consolas, Microsoft YaHei UI");

        public const double SizeTitle = 20;   // 页面主标题
        public const double SizeH2 = 14.5;    // 卡片标题 / 弹窗标题
        public const double SizeBody = 13;    // 正文
        public const double SizeCap = 12;     // 说明
        public const double SizeTiny = 11;    // 辅助 / 时间戳

        // ---------------------------------------------------------------- 间距 / 圆角
        public static class Space
        {
            public const int Xs = 4;
            public const int Sm = 8;
            public const int Md = 12;
            public const int Lg = 16;
            public const int Xl = 20;
            public const int Xxl = 24;
            public const int Xxxl = 32;
        }

        public static class Radius
        {
            public const int Control = 8;   // 按钮 / 输入框（Linear rounded.md）
            public const int Card = 12;     // 卡片（Linear rounded.lg）
        }

        // ---------------------------------------------------------------- 色板
        private static Color C(string hex)
        {
            // #AARRGGBB / #RRGGBB 都支持
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private static Brush B(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>亮 / 暗两本字典。键一致，值不同；整本替换即完成主题切换。
        /// 色板风格：Linear 式——近黑蓝调画布 + 表面阶梯 + 1px hairline 边框，
        /// 单一薰衣草蓝主色，语义色只在状态处出现。</summary>
        private static ResourceDictionary LightDict()
        {
            ResourceDictionary d = new ResourceDictionary();
            // 整体提亮版：画布更接近白、边框更淡、软色底更浅，卡片靠 1px hairline 与画布分层
            d[KBg] = B(C("#F7F8FA"));
            d[KCard] = B(C("#FFFFFF"));
            d[KCardSub] = B(C("#F3F5F8"));
            d[KTopBar] = B(C("#FFFFFF"));
            d[KInputBg] = B(C("#FFFFFF"));
            d[KBorder] = B(C("#E9ECF0"));
            d[KBorderStrong] = B(C("#D4DAE3"));
            d[KText] = B(C("#171A20"));
            d[KTextMut] = B(C("#616874"));
            d[KTextMut2] = B(C("#A0A7B2"));
            d[KAccent] = B(C("#5B69E6"));
            d[KAccentHover] = B(C("#4E5BD8"));
            d[KAccentSoft] = B(C("#E4E8FC"));
            d[KGreen] = B(C("#22A050"));
            d[KGreenSoft] = B(C("#E7F5EB"));
            d[KAmber] = B(C("#BC8409"));
            d[KAmberSoft] = B(C("#FBF2DF"));
            d[KRed] = B(C("#D84848"));
            d[KRedSoft] = B(C("#FCEDED"));
            d[KSidebar] = B(C("#F3F4F7"));
            d[KSidebarSel] = B(C("#E7EAF0"));
            d[KSidebarText] = B(C("#2A2E37"));
            d[KSidebarMut] = B(C("#6B7280"));
            d[KDivider] = B(C("#EFF1F5"));
            d[KShadow] = B(C("#22000000"));
            return d;
        }

        private static ResourceDictionary DarkDict()
        {
            ResourceDictionary d = new ResourceDictionary();
            // 表面阶梯：画布 → 卡片 → 悬浮/输入，每级都比上一级亮一档，层级靠“提亮”不靠阴影
            d[KBg] = B(C("#0E1116"));
            d[KCard] = B(C("#151920"));
            d[KTopBar] = B(C("#151920"));
            d[KCardSub] = B(C("#1C2129"));
            d[KInputBg] = B(C("#181D25"));
            d[KBorder] = B(C("#262B34"));
            d[KBorderStrong] = B(C("#343B46"));
            d[KText] = B(C("#F2F4F7"));
            d[KTextMut] = B(C("#9AA3B0"));
            d[KTextMut2] = B(C("#646C78"));
            d[KAccent] = B(C("#6E79E0"));
            d[KAccentHover] = B(C("#828FFF"));
            d[KAccentSoft] = B(C("#2A3554"));
            d[KGreen] = B(C("#2BA658"));
            d[KGreenSoft] = B(C("#16241B"));
            d[KAmber] = B(C("#D9A13B"));
            d[KAmberSoft] = B(C("#2A2416"));
            d[KRed] = B(C("#E05B55"));
            d[KRedSoft] = B(C("#2C1B1A"));
            d[KSidebar] = B(C("#0B0E12"));
            d[KSidebarSel] = B(C("#1C222D"));
            d[KSidebarText] = B(C("#DFE3EA"));
            d[KSidebarMut] = B(C("#6E7683"));
            d[KDivider] = B(C("#232830"));
            d[KShadow] = B(C("#66000000"));
            return d;
        }

        /// <summary>初始化 / 切换主题：整本资源字典替换，DynamicResource 引用全部自动跟随。</summary>
        public static void SetTheme(bool dark)
        {
            Dark = dark;
            ResourceDictionary dict = dark ? DarkDict() : LightDict();
            Application app = Application.Current;
            if (app == null) return;
            app.Resources.MergedDictionaries.Clear();
            app.Resources.MergedDictionaries.Add(dict);
            BuildStyles(app.Resources);
            ApplyOverrides(app.Resources);
            ApplyCardAlpha(app.Resources);
            ApplySidebarAlpha(app.Resources);
            ApplyTopAlpha(app.Resources);
            Action h = ThemeChanged;
            if (h != null) h();
        }

        // ---------------------------------------------------------------- 用户自定义颜色覆盖

        private static string _ovAccent = "";
        private static string _ovSidebar = "";
        private static string _ovBg = "";
        private static string _ovText = "";
        private static string _ovTop = "";
        private static string _ovSideText = "";

        /// <summary>
        /// 应用用户自定义颜色（#RRGGBB；空串 = 用主题默认）。
        /// 在 SetTheme 之后调用；之后每次 SetTheme（亮暗切换）都会自动重放这些覆盖。
        /// </summary>
        public static void Customize(string accent, string sidebar, string bg, string text, string topBar, string sideText)
        {
            _ovAccent = accent ?? "";
            _ovSidebar = sidebar ?? "";
            _ovBg = bg ?? "";
            _ovText = text ?? "";
            _ovTop = topBar ?? "";
            _ovSideText = sideText ?? "";
            Application app = Application.Current;
            if (app != null)
            {
                ApplyOverrides(app.Resources);
                // 颜色覆盖会盖掉透明度效果，重放一遍透明度让两者叠加生效
                ApplyCardAlpha(app.Resources);
                ApplySidebarAlpha(app.Resources);
                ApplyTopAlpha(app.Resources);
            }
        }

        private static void ApplyOverrides(ResourceDictionary d)
        {
            Color c;
            if (TryHex(_ovAccent, out c))
            {
                d[KAccent] = B(c);
                d[KAccentHover] = B(Mix(c, Dark ? Colors.White : Colors.Black, Dark ? 0.25 : 0.16));
                d[KAccentSoft] = B(Mix(c, Dark ? Colors.Black : Colors.White, Dark ? 0.72 : 0.84));
            }
            if (TryHex(_ovSidebar, out c))
            {
                d[KSidebar] = B(c);
                d[KSidebarSel] = B(Mix(c, Dark ? Colors.White : Colors.Black, 0.07));
            }
            if (TryHex(_ovBg, out c)) d[KBg] = B(c);
            if (TryHex(_ovTop, out c)) d[KTopBar] = B(c);
            if (TryHex(_ovSideText, out c))
            {
                d[KSidebarText] = B(c);
                d[KSidebarMut] = B(Mix(c, Dark ? Colors.Black : Colors.White, 0.35));
            }
            if (TryHex(_ovText, out c))
            {
                d[KText] = B(c);
                d[KSidebarText] = B(Mix(c, Dark ? Colors.Black : Colors.White, 0.12));
            }
        }

        private static bool TryHex(string hex, out Color c)
        {
            c = default(Color);
            if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#') return false;
            try
            {
                c = (Color)ColorConverter.ConvertFromString(hex);
                return true;
            }
            catch { return false; }
        }

        private static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        // ---------------------------------------------------------------- 卡片透明度（背景图透出来）

        private static int _cardAlpha = 100;   // 卡片不透明度 %

        /// <summary>卡片表面（卡片/子卡/输入框）整体调半透明，背景图从底下透出来；100 = 不透明。</summary>
        public static void SetCardAlpha(int percent)
        {
            _cardAlpha = Math.Max(30, Math.Min(100, percent));
            Application app = Application.Current;
            if (app != null) ApplyCardAlpha(app.Resources);
        }

        private static void ApplyCardAlpha(ResourceDictionary d)
        {
            ResourceDictionary baseDict = Dark ? DarkDict() : LightDict();
            if (_cardAlpha >= 100)
            {
                // 回到不透明：还原主题原色（不能提前返回，否则从低值拖回 100 时还留着半透明）
                d[KCard] = baseDict[KCard];
                d[KInputBg] = baseDict[KInputBg];
                return;
            }
            byte a = (byte)Math.Round(255.0 * _cardAlpha / 100.0);
            AlphaCopy(baseDict, d, KCard, a);
            AlphaCopy(baseDict, d, KInputBg, a);
            // 注意：KCardSub（表头/悬浮底）保持实底，否则表格列头压在背景图上文字会看不清
        }

        private static void AlphaCopy(ResourceDictionary src, ResourceDictionary dst, string key, byte alpha)
        {
            Color c = ((SolidColorBrush)src[key]).Color;
            dst[key] = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        // ---------------------------------------------------------------- 侧栏/顶栏透明度（背景图透出来）

        private static int _sidebarAlpha = 100;   // 侧栏不透明度 %
        private static int _topAlpha = 100;       // 顶栏不透明度 %

        /// <summary>侧栏整体调半透明，背景图从底下透出来；100 = 不透明。</summary>
        public static void SetSidebarAlpha(int percent)
        {
            _sidebarAlpha = Math.Max(30, Math.Min(100, percent));
            Application app = Application.Current;
            if (app != null) ApplySidebarAlpha(app.Resources);
        }

        /// <summary>顶栏整体调半透明，背景图从底下透出来；100 = 不透明。</summary>
        public static void SetTopAlpha(int percent)
        {
            _topAlpha = Math.Max(30, Math.Min(100, percent));
            Application app = Application.Current;
            if (app != null) ApplyTopAlpha(app.Resources);
        }

        /// <summary>取某个位置的有效颜色：用户自定义了就用自定义色，否则用主题基色。</summary>
        private static Color Effective(string overrideHex, ResourceDictionary baseDict, string key)
        {
            Color c;
            if (TryHex(overrideHex, out c)) return c;
            return ((SolidColorBrush)baseDict[key]).Color;
        }

        private static void ApplySidebarAlpha(ResourceDictionary d)
        {
            ResourceDictionary baseDict = Dark ? DarkDict() : LightDict();
            Color sc = Effective(_ovSidebar, baseDict, KSidebar);
            if (_sidebarAlpha >= 100)
            {
                d[KSidebar] = B(sc);
                d[KSidebarSel] = B(Mix(sc, Dark ? Colors.White : Colors.Black, 0.07));
                return;
            }
            byte a = (byte)Math.Round(255.0 * _sidebarAlpha / 100.0);
            d[KSidebar] = WithAlpha(sc, a);
            d[KSidebarSel] = WithAlpha(Mix(sc, Dark ? Colors.White : Colors.Black, 0.07), a);
        }

        private static void ApplyTopAlpha(ResourceDictionary d)
        {
            ResourceDictionary baseDict = Dark ? DarkDict() : LightDict();
            Color tc = Effective(_ovTop, baseDict, KTopBar);
            if (_topAlpha >= 100)
            {
                d[KTopBar] = B(tc);
                return;
            }
            byte a = (byte)Math.Round(255.0 * _topAlpha / 100.0);
            d[KTopBar] = WithAlpha(tc, a);
        }

        private static SolidColorBrush WithAlpha(Color c, byte a)
        {
            return new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        }

        /// <summary>取当前主题的 Brush（按 key）。偶尔需要直接赋值的地方用。</summary>
        public static Brush Brush(string key)
        {
            return (Brush)Application.Current.Resources[key];
        }

        public static Color ColorOf(string key)
        {
            return ((SolidColorBrush)Brush(key)).Color;
        }

        // ---------------------------------------------------------------- 通用取控件资源
        /// <summary>让控件属性跟随主题（DynamicResource）。亮暗切换零代码。</summary>
        public static void Theme(System.Windows.Controls.Control c, DependencyProperty prop, string key)
        {
            c.SetResourceReference(prop, key);
        }

        // ---------------------------------------------------------------- 文本工具
        /// <summary>压成单行、收紧连续空格并截断（日志/输出摘要用）。</summary>
        public static string Short(string text, int max)
        {
            if (text == null) return "";
            string s = text.Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.IndexOf("  ") >= 0) s = s.Replace("  ", " ");
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }
}
