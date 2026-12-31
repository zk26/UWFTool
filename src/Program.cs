using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UwfTeacher
{
    internal static class Program
    {
        /// <summary>--page N：启动后直接落到指定页（WShell.Loaded 里消费）。</summary>
        internal static int StartPage = -1;
        [STAThread]
        private static int Main(string[] args)
        {
            // --page N：启动后直接落到指定页（隐藏参数，README 截图 / 快捷直达用）
            if (args.Length >= 2 && args[0] == "--page")
            {
                int sp;
                if (int.TryParse(args[1], out sp)) StartPage = sp;
            }
            if (args.Length > 0 && args[0].StartsWith("--") && args[0] != "--page")
            {
                return Cli.Run(args);
            }

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                if (ex != null) Fatal(ex);
            };
            TaskScheduler.UnobservedTaskException += delegate(object s, UnobservedTaskExceptionEventArgs e)
            {
                // 后台任务里没被 await 的异常：记下来并标记已观察，别让它把进程带走
                try
                {
                    if (e.Exception != null) Log.Error("后台任务异常：" + e.Exception.GetBaseException().Message);
                    e.SetObserved();
                }
                catch { }
            };

            try
            {
                // 上次更新下载的安装包已运行完毕，清掉残留（Inno 不会删自己的源文件）
                Updater.CleanupTemp();
                // 渲染层：WPF 纯代码（无 XAML）；业务层不动。
                System.Windows.Application app = new System.Windows.Application();
                app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    Fatal(e.Exception);
                    e.Handled = true;
                };
                app.Run(new WShell());
                return 0;
            }
            catch (Exception ex)
            {
                Fatal(ex);
                return 1;
            }
        }

        /// <summary>致命错误：写日志 + 弹系统消息框（不能依赖自家 UI，此时可能还没建起来）。</summary>
        private static void Fatal(Exception ex)
        {
            try { Log.Error("致命异常：" + ex); } catch { }
            try
            {
                System.Windows.MessageBox.Show(
                    ex.GetType().Name + "：" + ex.Message + "\r\n\r\n" + (ex.StackTrace ?? ""),
                    "UWFtool 运行错误",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
            }
            catch { }
        }
    }

    internal static class Cli
    {
        public static int Run(string[] args)
        {
            string mode = args[0].ToLowerInvariant();
            string outFile = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "uwf_cli.txt");
            StringBuilder sb = new StringBuilder();
            int rc = 0;
            try
            {
                if (mode == "--status" || mode == "--selftest")
                {
                    rc = DumpStatus(sb);
                }
                else if (mode == "--uwf")
                {
                    string cmd = args.Length > 2 ? args[2] : "get-config";
                    UwfResult r = Uwf.Run(cmd);
                    sb.AppendLine("COMMAND: " + r.Command);
                    sb.AppendLine("EXIT   : " + r.ExitCode);
                    sb.AppendLine("-------- output --------");
                    sb.AppendLine(r.All);
                    rc = r.Ok ? 0 : 2;
                }
                else if (mode == "--master")
                {
                    System.Collections.Generic.List<AuditResult> results = MasterAudit.RunAll();
                    foreach (AuditResult r in results)
                    {
                        sb.AppendLine((r.Ok ? "[OK]  " : (r.Required ? "[FAIL]" : "[WARN]")) + " " +
                                      r.Category + " / " + r.Name + "：" + (r.Ok ? "已放行" : r.Message));
                    }
                    AuditVerdict v = MasterAudit.Verdict(results);
                    sb.AppendLine();
                    sb.AppendLine(v.Headline);
                    sb.AppendLine(v.Detail);
                    rc = v.MasterReady ? 0 : 2;
                }
                else
                {
                    sb.AppendLine("unknown mode: " + mode);
                    rc = 64;
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("EXCEPTION: " + ex);
                rc = 99;
            }

            try
            {
                string target = Directory.Exists(outFile) ? Path.Combine(outFile, "shots.log") : outFile;
                File.WriteAllText(target, sb.ToString(), new UTF8Encoding(true));
            }
            catch
            {
            }
            return rc;
        }

        private static int DumpStatus(StringBuilder sb)
        {
            sb.AppendLine("== machine ==");
            sb.AppendLine("Computer : " + Environment.MachineName);
            sb.AppendLine("User     : " + Environment.UserDomainName + "\\" + Environment.UserName);
            sb.AppendLine("OS       : " + Environment.OSVersion.VersionString + " (" + Environment.OSVersion.Version.Build + ")");
            sb.AppendLine("64bit    : " + Environment.Is64BitOperatingSystem + " / process " + Environment.Is64BitProcess);
            sb.AppendLine("Admin    : " + Uwf.IsAdmin());
            sb.AppendLine("uwfmgr   : " + Uwf.ExePath + " exists=" + File.Exists(Uwf.ExePath));
            sb.AppendLine();

            UwfState st = Uwf.Read();
            sb.AppendLine("== uwf state ==");
            sb.AppendLine("Installed      : " + st.Installed);
            sb.AppendLine("WMI present    : " + st.WmiPresent);
            sb.AppendLine("uwfmgr present : " + st.UwfmgrPresent);
            sb.AppendLine("Filter cur/next: " + st.FilterCurrent + " / " + st.FilterNext);
            sb.AppendLine("Servicing      : " + st.ServicingCurrent + " / " + st.ServicingNext);
            sb.AppendLine("ProtectedNow   : " + st.ProtectedNow);
            sb.AppendLine("PendingReboot  : " + st.PendingReboot);
            sb.AppendLine("Overlay MB     : used=" + st.OverlayUsedMb + " free=" + st.OverlayFreeMb + " max=" + st.OverlayMaxMb + " warn=" + st.OverlayWarnMb + " crit=" + st.OverlayCritMb + " type=" + st.OverlayType);
            sb.AppendLine("Error          : " + st.Error);
            sb.AppendLine("Volumes:");
            foreach (VolumeState v in st.Volumes)
            {
                sb.AppendLine("  " + v.Letter + "  label=" + v.Label + "  cur=" + v.ProtectedCurrent + " next=" + v.ProtectedNext + "  sizeGB=" + Math.Round(v.CapacityGb, 1));
            }
            sb.AppendLine("File exclusions (" + st.FileExclusions.Count + "):");
            foreach (string p in st.FileExclusions) sb.AppendLine("  " + p);
            sb.AppendLine("Registry exclusions (" + st.RegExclusions.Count + "):");
            foreach (string p in st.RegExclusions) sb.AppendLine("  " + p);
            sb.AppendLine();
            sb.AppendLine("== raw get-config ==");
            sb.AppendLine(st.RawConfig);
            sb.AppendLine();
            sb.AppendLine("== raw overlay get-config ==");
            sb.AppendLine(st.RawOverlay);
            return 0;
        }
    }
}
