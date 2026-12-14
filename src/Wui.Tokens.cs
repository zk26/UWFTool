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
            d[KBg] = B(C("#F5F6F8"));
            d[KCard] = B(C("#FFFFFF"));
            d[KCardSub] = B(C("#F1F3F6"));
            d[KInputBg] = B(C("#FFFFFF"));
            d[KBorder] = B(C("#E5E8EC"));
            d[KBorderStrong] = B(C("#CDD3DC"));
            d[KText] = B(C("#171A20"));
            d[KTextMut] = B(C("#5D6470"));
            d[KTextMut2] = B(C("#9AA1AC"));
            d[KAccent] = B(C("#5E6AD2"));
            d[KAccentHover] = B(C("#4C56C4"));
            d[KAccentSoft] = B(C("#DDE3FA"));
            d[KGreen] = B(C("#1F9D4D"));
            d[KGreenSoft] = B(C("#E3F4E9"));
            d[KAmber] = B(C("#B97F0A"));
            d[KAmberSoft] = B(C("#FAF0DB"));
            d[KRed] = B(C("#D64545"));
            d[KRedSoft] = B(C("#FBE9E9"));
            d[KSidebar] = B(C("#ECEDF1"));
            d[KSidebarSel] = B(C("#DCDFE7"));
            d[KSidebarText] = B(C("#2A2E37"));
            d[KSidebarMut] = B(C("#6B7280"));
            d[KDivider] = B(C("#ECEEF2"));
            d[KShadow] = B(C("#22000000"));
            return d;
        }

        private static ResourceDictionary DarkDict()
        {
            ResourceDictionary d = new ResourceDictionary();
            // 表面阶梯：画布 → 卡片 → 悬浮/输入，每级都比上一级亮一档，层级靠“提亮”不靠阴影
            d[KBg] = B(C("#0E1116"));
            d[KCard] = B(C("#151920"));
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
            Action h = ThemeChanged;
            if (h != null) h();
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
