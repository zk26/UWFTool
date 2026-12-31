// 应用内更新：GitHub 查询最新版本 → 多源测速下载（GitHub / 两个加速代理 / Gitee）→ 校验解压 → 替换自身重启。
// C#5 + csc 编译，不用 async/await 语法糖之外的新特性。
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    public static class Updater
    {
        public class Release
        {
            public string Tag = "";
            public string Ver = "";
            public string Notes = "";
        }

        private const string GithubApi = "https://api.github.com/repos/zk26/UWFTool/releases/latest";
        private const string GiteeApi = "https://gitee.com/api/v5/repos/ikee002/UWFTool/releases/latest";
        // 更新载体是安装包（Setup.exe）而不是 zip：下载完直接跑安装程序替换文件，
        // 比过去“写 bat 等进程退出再 xcopy”可靠得多（那种方式经常等不到程序退出，更新卡住）。
        // 下载源优先级在点击下载时现场测速决定，这里是候选池：官方 GitHub → 两个加速代理 → Gitee 镜像
        private const string GithubDownload = "https://github.com/zk26/UWFTool/releases/download/{0}/UWFtool-Setup-v{1}.exe";
        private const string ProxyA = "https://ghfast.top/https://github.com/zk26/UWFTool/releases/download/{0}/UWFtool-Setup-v{1}.exe";
        private const string ProxyB = "https://gh-proxy.com/https://github.com/zk26/UWFTool/releases/download/{0}/UWFtool-Setup-v{1}.exe";
        private const string GiteeDownload = "https://gitee.com/ikee002/UWFTool/releases/download/{0}/UWFtool-Setup-v{1}.exe";

        /// <summary>便携版更新时引导的下载页。</summary>
        private const string UpdatePage = "https://github.com/zk26/UWFTool/releases/latest";

        /// <summary>%TEMP% 下的更新下载目录名（下载与清理共用）。</summary>
        private const string UpdateDirName = "UWFToolUpdate";

        static Updater()
        {
            try
            {
                // 部分 Win7/老系统默认没开 TLS1.2，GitHub/Gitee 全要它
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch { }
        }

        // ---------------------------------------------------------------- 临时目录清理

        /// <summary>启动时清掉上次更新留在 %TEMP%\UWFToolUpdate 的安装包。
        /// Inno 安装程序不会删除自己的源文件，不清的话每次自动更新都攒一个 Setup exe。
        /// 能走到这里说明旧安装包早已运行完毕（无锁），整个目录删掉即可；
        /// 本次会话刚下载还没装的包不受影响——那是更新流程自己用的，装完靠下一次启动清。</summary>
        public static void CleanupTemp()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), UpdateDirName);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 版本比较

        public static int CompareVersion(string a, string b)
        {
            Version va, vb;
            if (!TryVer(a, out va) || !TryVer(b, out vb)) return 0;
            return va.CompareTo(vb);
        }

        private static bool TryVer(string s, out Version v)
        {
            v = null;
            if (string.IsNullOrEmpty(s)) return false;
            // 两段也要认：x.y.0 的版本 ShortVersion 显示成 "v5.2"（build=0 只显示两段），
            // 只认三段的话 5.2.4 和 5.2 比较会解析失败 → 永远判“已是最新”，收不到推送
            Match m = Regex.Match(s, @"v?(\d+\.\d+(?:\.\d+)?)");
            return m.Success && Version.TryParse(m.Groups[1].Value, out v);
        }

        // ---------------------------------------------------------------- 查询最新版本

        /// <summary>查最新 release：GitHub API 优先，失败退 Gitee API。全部失败返回 null。</summary>
        public static Release CheckLatest()
        {
            Release r = CheckGithub();
            if (r != null) return r;
            return CheckGitee();
        }

        private static Release CheckGithub()
        {
            Action<HttpWebRequest> init = delegate(HttpWebRequest q) { q.Accept = "application/vnd.github+json"; };
            try { return ParseTag(HttpGet(GithubApi, 8000, init, false)); }
            catch { }
            // 系统代理没开时第一轮会全挂：直连再试一次（国内直连 GitHub API 不稳，但值得一试）
            try { return ParseTag(HttpGet(GithubApi, 8000, init, true)); }
            catch { return null; }
        }

        private static Release CheckGitee()
        {
            try { return ParseTag(HttpGet(GiteeApi, 8000, null, false)); }
            catch { }
            try { return ParseTag(HttpGet(GiteeApi, 8000, null, true)); }
            catch { return null; }
        }

        private static Release ParseTag(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return null;
            Version v;
            if (!TryVer(m.Groups[1].Value, out v)) return null;
            Release r = new Release();
            r.Tag = m.Groups[1].Value;
            r.Ver = v.ToString();
            Match n = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (n.Success)
            {
                r.Notes = n.Groups[1].Value
                    .Replace("\\r\\n", "\r\n").Replace("\\n", "\r\n")
                    .Replace("\\\"", "\"").Replace("\\\\", "\\");
                if (r.Notes.Length > 800) r.Notes = r.Notes.Substring(0, 800) + "…";
            }
            return r;
        }

        /// <summary>direct=false 走系统代理，true 强制直连。系统代理没开的应用必须能落到直连。</summary>
        private static string HttpGet(string url, int timeoutMs, Action<HttpWebRequest> init, bool direct)
        {
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "UWFtool-Updater";
            q.Timeout = timeoutMs;
            q.ReadWriteTimeout = timeoutMs;
            if (direct) q.Proxy = NoProxy();
            if (init != null) init(q);
            using (HttpWebResponse resp = (HttpWebResponse)q.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        /// <summary>空代理 = 绕开系统代理直连（系统代理指向 127.0.0.1 但代理软件没开时用它兜底）。</summary>
        private static WebProxy NoProxy()
        {
            return new WebProxy();
        }

        // ---------------------------------------------------------------- 多源测速下载

        private static string[] Candidates(Release rel)
        {
            return new string[]
            {
                string.Format(GithubDownload, rel.Tag, rel.Ver),
                string.Format(ProxyA, rel.Tag, rel.Ver),
                string.Format(ProxyB, rel.Tag, rel.Ver),
                string.Format(GiteeDownload, rel.Tag, rel.Ver),
            };
        }

        /// <summary>并行测速（各拉 64KB），最先吐出数据的源胜出；全部失败退回 GitHub 官方源。</summary>
        /// <summary>并行测速（各拉 64KB），最先吐出数据的源胜出：先走系统代理，全挂再直连一轮；都失败退回 GitHub 官方源。</summary>
        public static string PickFastest(string[] urls)
        {
            string w = PickFastestOnce(urls, false);
            if (w != null) return w;
            w = PickFastestOnce(urls, true);
            return w != null ? w : urls[0];
        }

        private static string PickFastestOnce(string[] urls, bool direct)
        {
            Task<string>[] tasks = new Task<string>[urls.Length];
            for (int i = 0; i < urls.Length; i++)
            {
                string url = urls[i];
                tasks[i] = Task.Factory.StartNew(delegate
                {
                    try
                    {
                        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
                        q.UserAgent = "UWFtool-Updater";
                        q.Timeout = 6000;
                        q.ReadWriteTimeout = 6000;
                        if (direct) q.Proxy = NoProxy();
                        q.AddRange(0, 65535);
                        using (HttpWebResponse resp = (HttpWebResponse)q.GetResponse())
                        {
                            if (resp.StatusCode != HttpStatusCode.OK && resp.StatusCode != HttpStatusCode.PartialContent) return null;
                            using (Stream s = resp.GetResponseStream())
                            {
                                byte[] buf = new byte[4096];
                                return s.Read(buf, 0, buf.Length) > 0 ? url : null;
                            }
                        }
                    }
                    catch { return null; }
                });
            }
            int done = Task.WaitAny(tasks, 9000);
            return done >= 0 ? tasks[done].Result : null;
        }

        /// <summary>整包下载：系统代理失败自动直连重试。返回是否完整下完（取消/异常返回 false）。</summary>
        public static bool Download(string url, string file, Action<long, long> progress)
        {
            if (DownloadOnce(url, file, progress, false)) return true;
            return DownloadOnce(url, file, progress, true);
        }

        private static bool DownloadOnce(string url, string file, Action<long, long> progress, bool direct)
        {
            try
            {
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
                q.UserAgent = "UWFtool-Updater";
                q.Timeout = 20000;
                q.ReadWriteTimeout = 30000;
                if (direct) q.Proxy = NoProxy();
                using (HttpWebResponse resp = (HttpWebResponse)q.GetResponse())
                {
                    long total = resp.ContentLength;
                    using (Stream src = resp.GetResponseStream())
                    using (FileStream dst = new FileStream(file, FileMode.Create, FileAccess.Write))
                    {
                        byte[] buf = new byte[65536];
                        long got = 0;
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n);
                            got += n;
                            if (progress != null) progress(got, total);
                        }
                    }
                }
                return true;
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------- 更新编排（UI）

        /// <summary>启动时后台检查 + 每 2 小时周期复检：有新版本 → 红点 + 提醒（可现在更新 / 稍后更新）。</summary>
        public static void StartupCheck(WShell shell)
        {
            // SynchronizationContext 只在 UI 线程上存在，必须在这里捕获，
            // 到后台线程里取永远是 null（之前的写法就是踩了这个坑）
            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            CheckNotifyLater(shell, ui);
            // 程序可能长期挂着不关：只靠启动时查一次，挂一天也收不到新版本提醒，
            // 所以挂个周期计时器每 2 小时自动复检（点过“稍后”的版本不会重复弹）
            System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromHours(2);
            timer.Tick += delegate { CheckNotifyLater(shell, ui); };
            timer.Start();
        }

        /// <summary>后台查最新版，查到后回 UI 线程弹提醒。</summary>
        private static void CheckNotifyLater(WShell shell, System.Threading.SynchronizationContext ui)
        {
            Task.Factory.StartNew(delegate
            {
                Release rel = CheckLatest();
                if (rel == null) return;
                Action show = delegate { CheckAndPrompt(shell, rel, true); };
                if (ui != null) ui.Post(delegate { try { show(); } catch { } }, null);
                else shell.Dispatcher.BeginInvoke(show, null);
            });
        }

        /// <summary>点版本号按钮：有新版弹确认（现在更新 / 稍后更新），没新版提示已是最新。</summary>
        public static void CheckAndPrompt(WShell shell, bool startup)
        {
            Release rel = CheckLatest();
            if (rel == null)
            {
                if (!startup)
                    Wui.Message(shell, "检查更新", "没能查询到最新版本（网络不可达或被拦截）。\r\n\r\n可稍后再试，或到 GitHub / Gitee 项目主页手动下载。");
                return;
            }
            CheckAndPrompt(shell, rel, startup);
        }

        private static void CheckAndPrompt(WShell shell, Release rel, bool startup)
        {
            string cur = WShell.ShortVersion;
            bool newer = CompareVersion(rel.Ver, cur) > 0;
            if (!newer)
            {
                shell.ShowUpdateDot(false);
                if (!startup)
                    Wui.Message(shell, "检查更新", "当前已是最新版本 v" + cur + "。");
                return;
            }
            shell.ShowUpdateDot(true);
            // 点过“稍后”的版本：启动时不再弹窗，红点保留（点版本号还能进这里手动更新）
            if (startup && rel.Ver == shell.Settings.SkipUpdate) return;

            if (ConfirmUpdate(shell, rel))
            {
                shell.Settings.SkipUpdate = "";
                SettingsStore.Save(shell.Settings);
                UpdateNow(shell, rel);
            }
            else
            {
                shell.Settings.SkipUpdate = rel.Ver;
                SettingsStore.Save(shell.Settings);
            }
        }

        /// <summary>更新确认弹窗：宽高比例与主窗一致（1280x820 ≈ 720x460），更新内容放在圆角滚动框里，
        /// 超长出滚动条；Markdown 粗标题 / 加粗 / 列表转成轻量排版，不再原样显示井号和星号。</summary>
        private static bool ConfirmUpdate(WShell shell, Release rel)
        {
            string cur = WShell.ShortVersion;
            Window w = new Window();
            Grid body;
            Wui.Frame(w, "软件更新", out body, 720, 460, false, true, true);
            Wui.Center(w, shell);

            Grid g = new Grid();
            g.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Lg, Wui.Space.Xxl, Wui.Space.Xxl);
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.Children.Add(g);

            TextBlock head = Wui.Text("发现新版本 v" + rel.Ver + "（当前 v" + cur + "）", Wui.SizeH2, true, Wui.KText);
            head.Margin = new Thickness(0, 0, 0, Wui.Space.Md);
            g.Children.Add(head);

            // 更新内容：圆角滚动框，内容按轻量 Markdown 排版（## 分节加粗、- 列表、**加粗**）
            Border notesCard = new Border();
            notesCard.CornerRadius = new CornerRadius(Wui.Radius.Card);
            notesCard.BorderThickness = new Thickness(1);
            notesCard.SetResourceReference(Border.BackgroundProperty, Wui.KCardSub);
            notesCard.SetResourceReference(Border.BorderBrushProperty, Wui.KDivider);
            notesCard.Padding = new Thickness(Wui.Space.Lg, Wui.Space.Md, Wui.Space.Lg, Wui.Space.Md);
            Grid.SetRow(notesCard, 1);
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            StackPanel np = Wui.VStack();
            sv.Content = np;
            notesCard.Child = sv;
            g.Children.Add(notesCard);
            FillNotes(np, rel.Notes);

            TextBlock tip = Wui.Wrap(Wui.Text(
                "点「现在更新」自动下载安装包并安装，装完自动打开新版；点「稍后更新」本次版本不再提醒。",
                Wui.SizeCap, false, Wui.KTextMut));
            tip.LineHeight = 17;
            tip.Margin = new Thickness(0, Wui.Space.Md, 0, 0);
            Grid.SetRow(tip, 2);
            g.Children.Add(tip);

            StackPanel btns = Wui.HStack();
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, Wui.Space.Lg, 0, 0);
            Grid.SetRow(btns, 3);
            WinButton later = Wui.Button("稍后更新");
            later.Padding = new Thickness(16, 7, 16, 8);
            WinButton now = Wui.PrimaryButton("现在更新");
            now.Padding = new Thickness(16, 7, 16, 8);
            now.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            btns.Children.Add(later);
            btns.Children.Add(now);
            g.Children.Add(btns);

            bool ok = false;
            now.Click += delegate { ok = true; w.Close(); };
            later.Click += delegate { w.Close(); };
            w.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape) w.Close();
            };
            w.ShowDialog();
            return ok;
        }

        /// <summary>把 release 说明的 Markdown 转成轻量排版：# 分节加粗、- 列表、**加粗**、链接取文字。</summary>
        private static void FillNotes(StackPanel host, string md)
        {
            if (string.IsNullOrEmpty(md)) return;
            string s = md.Replace("\r\n", "\n");
            s = Regex.Replace(s, "<!--.*?-->", "", RegexOptions.Singleline);
            s = Regex.Replace(s, "!\\[[^\\]]*\\]\\([^)]*\\)", "");     // 图片直接去掉
            s = Regex.Replace(s, "\\[([^\\]]*)\\]\\([^)]*\\)", "$1");  // 链接只留文字
            string[] lines = s.Split('\n');
            bool firstBlock = true;
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();
                if (line.Trim().Length == 0) { firstBlock = true; continue; }
                TextBlock t = new TextBlock();
                t.TextWrapping = TextWrapping.Wrap;
                t.SetResourceReference(TextBlock.ForegroundProperty, Wui.KText);
                if (line.TrimStart().StartsWith("#"))
                {
                    // 分节标题：去掉井号，加粗，与上文空开一段
                    t.FontSize = Wui.SizeBody;
                    t.FontWeight = FontWeights.SemiBold;
                    t.Margin = new Thickness(0, firstBlock ? 0 : Wui.Space.Md, 0, Wui.Space.Xs);
                    FillRuns(t, Regex.Replace(line, "^\\s*#{1,6}\\s*", ""));
                }
                else
                {
                    t.FontSize = Wui.SizeCap;
                    t.LineHeight = 18;
                    t.Margin = new Thickness(0, 0, 0, 2);
                    string body = line.TrimStart();
                    if (body.StartsWith("- ") || body.StartsWith("* ")) body = "·  " + body.Substring(2);
                    FillRuns(t, body);
                }
                host.Children.Add(t);
                firstBlock = false;
            }
        }

        /// <summary>按 ** 加粗分段填充文本行。</summary>
        private static void FillRuns(TextBlock t, string line)
        {
            string[] parts = line.Split(new string[] { "**" }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                System.Windows.Documents.Run r = new System.Windows.Documents.Run(parts[i]);
                if (i % 2 == 1) r.FontWeight = FontWeights.SemiBold;
                t.Inlines.Add(r);
            }
            if (t.Inlines.Count == 0) t.Text = " ";
        }

        /// <summary>是否由安装包装出来的（目录里有 Inno 生成的卸载程序）。便携版没有，不能自动更新。</summary>
        private static bool IsInstalled()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string dir = Path.GetDirectoryName(exe);
                return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "unins000.exe"));
            }
            catch { return false; }
        }

        /// <summary>下载安装包 → 直接启动安装程序（自动静默装 / 手动选安装位置），装完由安装包自己打开新版。</summary>
        public static void UpdateNow(WShell shell, Release rel)
        {
            // 便携版没有卸载记录，自动覆盖自己的文件既不可靠也容易半残：引导去发布页下载新版压缩包
            if (!IsInstalled())
            {
                Log.Info("便携版更新：引导到发布页手动下载 v" + rel.Ver);
                if (Wui.Confirm(shell, "便携版更新",
                    "当前是便携版（不是用安装包装的），不能自动替换程序文件。\r\n\r\n" +
                    "点「确定」打开下载页面，下载新版压缩包解压覆盖即可。\r\n" +
                    "想以后能一键自动更新，请改用安装包版本。"))
                {
                    try { Process.Start(UpdatePage); }
                    catch (Exception ex) { Wui.Message(shell, "打不开浏览器", "请手动访问：" + UpdatePage + "\r\n\r\n" + ex.Message); }
                }
                return;
            }

            Window w = new Window();
            w.Title = "软件更新";
            // 走统一弹窗框架：实底圆角卡 + 1px 边框 + 投影。之前是手工裸窗，没背景没边框，
            // 白窗叠在浅色页面上几乎看不出来（纯白底是「等待进度」类弹窗的既有约定）
            Grid body;
            Wui.Frame(w, "软件更新", out body, 380, 0, false, true, true);
            Wui.Center(w, shell);
            // Frame 的高度自适应会连宽度一起自适应（WidthAndHeight）：进度文字一变窗口就跟着抖，
            // 这里锁死宽度、只留高度自适应
            w.SizeToContent = SizeToContent.Height;
            body.Margin = new Thickness(22);
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock title = Wui.Text("正在更新到 v" + rel.Ver, Wui.SizeH2, true, Wui.KText);
            title.Margin = new Thickness(0, 0, 0, 12);
            body.Children.Add(title);

            ProgressBar bar = new ProgressBar();
            bar.Style = (Style)Application.Current.Resources["Progress"];
            bar.Height = 8;
            bar.Minimum = 0;
            bar.Maximum = 100;
            bar.Value = 0;
            Grid.SetRow(bar, 1);
            body.Children.Add(bar);

            TextBlock status = Wui.Text("准备下载…", Wui.SizeCap, false, Wui.KTextMut);
            status.Margin = new Thickness(0, 10, 0, 16);
            status.TextTrimming = TextTrimming.CharacterEllipsis;   // 单行省略，长文字不换行推高窗口
            Grid.SetRow(status, 2);
            body.Children.Add(status);

            WinButton cancel = Wui.Button("取消");
            cancel.Padding = new Thickness(14, 6, 14, 7);
            cancel.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(cancel, 3);
            body.Children.Add(cancel);

            string dir = Path.Combine(Path.GetTempPath(), UpdateDirName);
            string setupPath = Path.Combine(dir, "UWFtool-Setup-v" + rel.Ver + ".exe");
            bool[] cancelled = new bool[1];
            cancel.Click += delegate { cancelled[0] = true; w.Close(); };

            w.Owner = shell;
            shell.ShowUpdateDot(true);
            w.Show();

            System.Threading.SynchronizationContext ui = System.Threading.SynchronizationContext.Current;
            Task.Factory.StartNew(delegate
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    string[] urls = Candidates(rel);
                    Post(ui, w, delegate { status.Text = "正在测试下载源速度…"; });
                    string best = PickFastest(urls);
                    if (cancelled[0]) return;
                    Post(ui, w, delegate { status.Text = "正在下载安装包…"; });
                    bool ok = Download(best, setupPath, delegate(long got, long total)
                    {
                        if (cancelled[0]) throw new OperationCanceledException();
                        long t = total > 0 ? total : 2700000;
                        int pct = (int)Math.Min(100, got * 100 / Math.Max(1, t));
                        Post(ui, w, delegate
                        {
                            bar.Value = pct;
                            status.Text = "下载中 " + pct + "%（" + (got / 1024) + " KB / " +
                                          (total > 0 ? (total / 1024) + " KB" : "未知大小") + "）";
                        });
                    });
                    if (!ok) throw new Exception("下载失败：所有下载源都不可用。");

                    // 下载完整校验：截断的安装包双击会报“安装文件损坏”，不如提前拦下
                    long len = 0;
                    try { len = new FileInfo(setupPath).Length; } catch { }
                    if (len < 512 * 1024)
                        throw new Exception("安装包不完整（只有 " + (len / 1024) + " KB），请重试或到发布页手动下载。");

                    Post(ui, w, delegate { status.Text = "下载完成，准备安装…"; bar.Value = 100; });

                    bool[] go = new bool[1];
                    string readyMsg = "v" + rel.Ver + " 安装包已下载完成。\r\n\r\n" +
                                      "点「确定」立即自动安装（全程无需操作，装完自动打开新版）；\r\n" +
                                      "点「取消」打开安装向导，可以自己选安装位置。";
                    if (ui != null)
                    {
                        ui.Post(delegate
                        {
                            try { w.Close(); go[0] = Wui.Confirm(shell, "更新就绪", readyMsg); }
                            catch { }
                        }, null);
                    }
                    else
                    {
                        go[0] = Wui.Confirm(shell, "更新就绪", readyMsg);
                    }
                    // 等用户确认（最多 5 分钟）；没确认就留在临时目录，下次点版本号还能重来
                    for (int i = 0; i < 3000 && !go[0] && !cancelled[0]; i++)
                        System.Threading.Thread.Sleep(100);
                    if (cancelled[0]) return;

                    // 确定 = 静默自动安装；取消 = 显示安装向导，用户可以自己选安装位置
                    bool silent = go[0];

                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(setupPath);
                        psi.UseShellExecute = true;
                        // Inno Setup：/SILENT 显示进度条但不需要交互；/CLOSEAPPLICATIONS 让安装程序
                        // 自己关掉还占着文件的旧进程，避免“覆盖失败”。
                        psi.Arguments = silent ? "/SILENT /NORESTART /CLOSEAPPLICATIONS" : "";
                        Process.Start(psi);
                        Log.Info("已启动更新安装程序：" + setupPath + (silent ? "（自动安装）" : "（手动安装）"));
                    }
                    catch (Exception ex)
                    {
                        Post(ui, w, delegate
                        {
                            w.Close();
                            Wui.Message(shell, "更新失败",
                                "安装程序没能启动：" + ex.Message + "\r\n\r\n可到发布页手动下载安装包：" + UpdatePage);
                        });
                        return;
                    }

                    // 安装程序接手后本进程退出，剩下的交给它替换文件并启动新版。
                    // 先标记真退出：这次 Close 是更新流程的一部分，不能弹「托盘还是退出」询问，
                    // 否则系统关窗流程里弹框/隐藏窗口会抛 InvalidOperationException。
                    shell.PrepareExit();
                    shell.Dispatcher.BeginInvoke(new Action(delegate { shell.Close(); }), null);
                }
                catch (Exception ex)
                {
                    Post(ui, w, delegate
                    {
                        w.Close();
                        Wui.Message(shell, "更新失败", "更新没能完成：" + ex.Message + "\r\n\r\n可以稍后再试，或到发布页手动下载安装包。");
                    });
                }
            });
        }

        private static void Post(System.Threading.SynchronizationContext ui, Window w, Action a)
        {
            if (ui == null) return;
            ui.Post(delegate
            {
                try { a(); }
                catch { }
            }, null);
        }
    }
}
