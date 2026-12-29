using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace UwfTeacher
{
    public enum RemoteTransport
    {
        None = 0,
        Wmi = 1,
        Smb = 2
    }

    public class RemoteTarget
    {
        public string Host = "";
        public string User = "";
        public string Password = "";
    }

    public class RemoteState
    {
        public bool Ok;
        public bool UwfPresent;
        public string Error = "";
        public string Raw = "";
        public RemoteTransport Transport = RemoteTransport.None;
        public string MachineName = "";
        public DateTime At = DateTime.Now;

        public bool FilterCurrent, FilterNext;
        public bool ServicingCurrent, ServicingNext;

        /// <summary>多个 WMI 实例给出的值互相矛盾（部分 UWF 版本会返回陈旧实例）：需要文本复核。</summary>
        public bool SourceConflict;

        /// <summary>状态被按运行时事实（缓存占用）修正过时的说明文字。</summary>
        public string StateFix = "";

        /// <summary>uwfmgr 文本复核的原始输出（诊断用，随“原始输出”一起展示）。</summary>
        public string TextRaw = "";

        public int Used = -1, Free = -1, Max = -1, Warn = -1, Crit = -1, Type = -1;

        /// <summary>下次启动（重启后生效）的覆盖层配置；-1 = 未读到。用于详情里显示“待重启生效”的值。</summary>
        public int NextMax = -1, NextWarn = -1, NextCrit = -1, NextType = -1;

        public List<VolumeState> Volumes = new List<VolumeState>();

        /// <summary>是否真的读到了卷列表：没读到就不能断言"没有卷受保护"。</summary>
        public bool VolumeInfoKnown;

        public bool HasProtectedVolume
        {
            get
            {
                foreach (VolumeState v in Volumes) if (v.ProtectedCurrent) return true;
                return false;
            }
        }

        public bool HasProtectedVolumeNext
        {
            get
            {
                foreach (VolumeState v in Volumes) if (v.ProtectedNext) return true;
                return false;
            }
        }

        public bool ProtectedNow { get { return FilterCurrent && !ServicingCurrent; } }

        /// <summary>不还原状态：UWF 保护已关闭（filter disable），或正处于维修模式 Servicing（两种情况下改动都会永久保存）。</summary>
        public bool InMaintenance { get { return UwfPresent && (ServicingCurrent || !FilterCurrent); } }

        /// <summary>有卷的保护状态排队，需要重启一次才生效。</summary>
        public bool HasQueuedVolume
        {
            get
            {
                foreach (VolumeState v in Volumes)
                {
                    if (v.ProtectedCurrent != v.ProtectedNext) return true;
                }
                return false;
            }
        }

        /// <summary>已排队、重启后才开始保护（过滤器或卷）。</summary>
        public bool QueuedProtect
        {
            get
            {
                if (!FilterCurrent && FilterNext) return true;
                if (!HasProtectedVolume && HasProtectedVolumeNext) return true;
                foreach (VolumeState v in Volumes)
                {
                    if (!v.ProtectedCurrent && v.ProtectedNext) return true;
                }
                return false;
            }
        }

        /// <summary>给中文界面用的失败提示（把常见 WMI/共享错误翻译成可操作的建议）。</summary>
        public string ErrorHint
        {
            get
            {
                string e = Error == null ? "" : Error;
                if (e.Length == 0) return "";
                if (Contains(e, "0x80070005", "拒绝访问", "Access is denied", "Access denied"))
                    return "账号不是目标机管理员，或密码不正确。";
                if (Contains(e, "0x800706BA", "RPC 服务器不可用", "RPC server is unavailable"))
                    return "目标机未开机、防火墙拦截 WMI，或 RPC 端口不可达。";
                if (Contains(e, "0x800706BE", "RPC 服务器已停止", "RPC server is stopped"))
                    return "目标机的 WMI 服务已停止，请在目标机运行一次放行脚本。";
                if (Contains(e, "超时", "timeout", "Timeout", "timed out"))
                    return "目标机响应超时：检查它是否已开机并连上网络。";
                if (Contains(e, "无效命名空间", "Invalid namespace", "无效的命名空间"))
                    return "目标机没有 UWF 组件（需要企业版 / 教育版 / IoT 版）。";
                if (Contains(e, "找不到网络路径", "network path was not found"))
                    return "找不到目标机：检查计算机名 / IP、DNS 与文件共享是否开启。";
                if (Contains(e, "不能访问", "无法访问", "not accessible", "拒绝"))
                    return "无法访问目标机的共享：确认共享已开启、账号是管理员。";
                return "";
            }
        }

        private static bool Contains(string text, params string[] words)
        {
            foreach (string w in words)
            {
                if (text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        public bool PendingReboot
        {
            get
            {
                if (FilterCurrent != FilterNext) return true;
                if (ServicingCurrent != ServicingNext) return true;
                foreach (VolumeState v in Volumes)
                {
                    if (v.ProtectedCurrent != v.ProtectedNext) return true;
                }
                return false;
            }
        }

        public string VolumeText
        {
            get
            {
                List<string> list = new List<string>();
                foreach (VolumeState v in Volumes)
                {
                    if (!v.ProtectedCurrent) continue;
                    if (v.Letter.Length > 0) list.Add(v.Letter);
                    else if (v.VolumeName.Length > 0) list.Add(v.VolumeName);
                }
                return list.Count == 0 ? "—" : string.Join(" ", list.ToArray());
            }
        }

        public string PendingVolumeText
        {
            get
            {
                List<string> list = new List<string>();
                foreach (VolumeState v in Volumes)
                {
                    if (!v.ProtectedNext || v.ProtectedCurrent) continue;
                    if (v.Letter.Length > 0) list.Add(v.Letter);
                    else if (v.VolumeName.Length > 0) list.Add(v.VolumeName);
                }
                return list.Count == 0 ? "—" : string.Join(" ", list.ToArray());
            }
        }

        public string TransportText
        {
            get
            {
                if (Transport == RemoteTransport.Wmi) return "WMI";
                if (Transport == RemoteTransport.Smb) return "SMB";
                return "—";
            }
        }
    }

    public static class Remote
    {
        public const string RemoteDir = @"C:\Windows\Temp\UWFTeacher";
        private const string UwfNs = @"root\standardcimv2\embedded";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class NetResource
        {
            public int Scope;
            public int Type;
            public int DisplayType;
            public int Usage;
            public string LocalName;
            public string RemoteName;
            public string Comment;
            public string Provider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetAddConnection2(NetResource netResource, string password, string username, int flags);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetCancelConnection2(string name, int flags, bool force);

        // ---------------------------------------------------------------- basics

        public static bool Ping(string host, int timeoutMs)
        {
            try
            {
                using (Ping p = new Ping())
                {
                    PingReply r = p.Send(host, timeoutMs);
                    return r != null && r.Status == IPStatus.Success;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 在线判断：ping 只是其中一种。机房防火墙常把 ICMP 关掉，
        /// 所以再探 SMB / RPC / 远程桌面端口，最后用 ARP 兜底（同网段即使全禁也能发现）。
        /// </summary>
        public static bool IsAlive(string host)
        {
            if (Ping(host, 400)) return true;
            // 端口并行探：串行最坏要 5×260ms，几十台机器叠起来就是一次明显卡顿
            int[] ports = { 445, 135, 139, 3389, 5985 };
            int hit = 0;
            System.Threading.Tasks.Parallel.ForEach(ports, delegate(int port)
            {
                if (TcpAlive(host, port, 260)) System.Threading.Interlocked.Exchange(ref hit, 1);
            });
            if (hit != 0) return true;
            return ArpAlive(host);
        }

        /// <summary>读目标机当前活动网卡的 IPv4 地址（读不到 / 离线返回空串）。给「改静态IP」页显示现状用。</summary>
        public static string QueryIp(RemoteTarget t)
        {
            try
            {
                ManagementScope scope = BuildScope(t, @"root\cimv2", 10);
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE")))
                using (ManagementObjectCollection list = s.Get())
                {
                    foreach (ManagementObject mo in list)
                    {
                        using (mo)
                        {
                            string[] ips = mo["IPAddress"] as string[];
                            if (ips == null) continue;
                            foreach (string a in ips)
                            {
                                System.Net.IPAddress v;
                                if (System.Net.IPAddress.TryParse(a, out v) && v.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                                    return a;
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static bool TcpAlive(string host, int port, int timeoutMs)
        {
            TcpClient client = null;
            IAsyncResult ar = null;
            try
            {
                client = new TcpClient();
                ar = client.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                client.EndConnect(ar);
                return client.Connected;
            }
            catch
            {
                return false;
            }
            finally
            {
                // BeginConnect 每次都会分配一个 OS 等待句柄，必须显式释放，
                // 否则几十台机器反复探活会把句柄数堆上去。
                if (ar != null) { try { ((IDisposable)ar.AsyncWaitHandle).Dispose(); } catch { } }
                if (client != null)
                {
                    try { client.Close(); } catch { }
                }
            }
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref int phyAddrLen);

        /// <summary>同网段用 ARP 确认主机存在：不依赖目标机是否响应 ping / 端口是否开放。</summary>
        public static bool ArpAlive(string host)
        {
            try
            {
                IPAddress ip;
                if (!IPAddress.TryParse(host, out ip)) return false;
                byte[] addr = ip.GetAddressBytes();
                if (addr.Length != 4) return false;
                int dest = addr[0] | (addr[1] << 8) | (addr[2] << 16) | (addr[3] << 24);
                byte[] mac = new byte[6];
                int len = mac.Length;
                int rc = SendARP(dest, 0, mac, ref len);
                if (rc != 0) return false;
                for (int i = 0; i < len && i < mac.Length; i++) if (mac[i] != 0) return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static string ConnectShare(RemoteTarget t)
        {
            if (string.IsNullOrEmpty(t.User)) return "";
            try
            {
                NetResource nr = new NetResource();
                nr.Type = 0x00000001;
                nr.RemoteName = @"\\" + t.Host + @"\IPC$";
                int rc = WNetAddConnection2(nr, t.Password, t.User, 0);
                if (rc != 0 && rc != 1219 && t.User.IndexOf('\\') < 0)
                {
                    // 裸用户名会被 Windows 当成教师机这边的账号去验证；
                    // 学生机通常是本地账号，补上“机器名\用户名”前缀再试一次。
                    // 这一步成功后资源管理器复用同一会话，就不会弹“输入网络凭据”了。
                    rc = WNetAddConnection2(nr, t.Password, t.Host + "\\" + t.User, 0);
                }
                if (rc == 1219)
                {
                    // 凭据冲突：同一台机器上已有其它账号的连接。
                    // 只断开本工具自己建的 IPC$，不去 force 断别人正在用的 C$（会把资源管理器的会话一起切掉）。
                    WNetCancelConnection2(nr.RemoteName, 0, false);
                    string u1 = t.User.IndexOf('\\') < 0 ? t.Host + "\\" + t.User : t.User;
                    rc = WNetAddConnection2(nr, t.Password, u1, 0);
                }
                if (rc == 1219)
                {
                    return "无法连接 \\\\" + t.Host + "：这台机器上已有其它账号的连接（Windows 错误 1219）。" +
                           "请先在教师机断开它的共享会话，或改用与该会话相同的账号。";
                }
                if (rc != 0)
                {
                    return "无法用指定账号连接 \\\\" + t.Host + "（Windows 错误 " + rc + "）。请检查账号、密码，以及目标机是否开启了文件共享。";
                }
                return "";
            }
            catch (Exception ex)
            {
                return "连接共享失败：" + ex.Message;
            }
        }

        /// <summary>用完后释放 ConnectShare 建立的 IPC$ 连接，避免长期运行累积连接。</summary>
        public static void DisconnectShare(RemoteTarget t)
        {
            if (string.IsNullOrEmpty(t.User)) return;
            try { WNetCancelConnection2(@"\\" + t.Host + @"\IPC$", 0, true); }
            catch { }
        }

        public static string ShareRoot(RemoteTarget t)
        {
            return @"\\" + t.Host + @"\C$\Windows\Temp\UWFTeacher";
        }

        private static ManagementScope BuildScope(RemoteTarget t, string ns, int timeoutSeconds)
        {
            ConnectionOptions opt = new ConnectionOptions();
            opt.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            if (!string.IsNullOrEmpty(t.User))
            {
                opt.Username = t.User;
                opt.Password = t.Password;
                opt.Impersonation = ImpersonationLevel.Impersonate;
                opt.EnablePrivileges = true;
                opt.Authentication = AuthenticationLevel.PacketPrivacy;
            }
            ManagementScope scope = new ManagementScope(@"\\" + t.Host + @"\" + ns, opt);
            scope.Connect();
            return scope;
        }

        // ---------------------------------------------------------------- query

        public static RemoteState Query(RemoteTarget t, int timeoutMs)
        {
            // 先快速探活（ping + 135/445/139 + ARP）：机房几十台里总有几台没开机，
            // 直接进 WMI/SMB 会每台白等几十秒，几十台叠起来就像卡死了。
            if (!IsAlive(t.Host))
            {
                RemoteState dead = new RemoteState();
                dead.Transport = RemoteTransport.None;
                dead.Error = "机器不在线：ping 和 135 / 445 / 139 端口都不通。";
                return dead;
            }

            string wmiError = "";
            RemoteState wmi = null;
            try
            {
                wmi = QueryWmi(t);
                if (wmi.Ok)
                {
                    // 状态“可疑”或 WMI 实例互相矛盾时，用 uwfmgr 文本复核：
                    // 文本就是管理员在机器上敲 uwfmgr get-config 看到的真相。
                    // 注意：文本复核要起 PowerShell + 每个盘跑一次 uwfmgr，是最慢的一步，
                    // 只在“当前/下次真的不一致（排队）”或“实例自相矛盾”时才做。
                    // 过滤器和卷任意一侧出现排队都算可疑：卷的状态也经常被 WMI 读成陈旧值，
                    // 只看过滤器会让“重启后卷仍显示未保护”的误报漏网（过滤器读对了就整步跳过）。
                    if (wmi.UwfPresent && (wmi.SourceConflict || wmi.HasQueuedVolume || (!wmi.FilterCurrent && wmi.FilterNext)))
                    {
                        VerifyFromText(t, wmi, timeoutMs);
                    }
                    // 运行时事实纠错：缓存里已有写入 = 此刻确实在拦截写入（UWF 当前就是启用的）。
                    // 部分 UWF 版本的 WMI 会把 CurrentEnabled 读成陈旧的 false，
                    // 结果明明在还原却一直显示“待重启”、总览「保护中」永远是 0。
                    if (wmi.UwfPresent && !wmi.FilterCurrent && wmi.FilterNext && wmi.Used > 0)
                    {
                        wmi.FilterCurrent = true;
                        wmi.FilterNext = true;
                        if (wmi.StateFix.Length == 0)
                            wmi.StateFix = "WMI 报告的过滤器状态与运行时事实不符：缓存已有 " + wmi.Used +
                                           " MB 重定向写入，说明保护此刻确实在工作，已按事实判定为已开启。";
                    }
                    // 最后一道纠错：缓存占用 > 0 = 写入正被拦截（有卷在保护），
                    // 卷状态却显示“当前没有任何卷受保护”时按运行时事实修正（部分 UWF 版本 WMI 会读到陈旧值）
                    if (Uwf.RepairVolumesFromOverlay(wmi.Volumes, wmi.FilterCurrent, wmi.Used))
                        wmi.StateFix = "卷状态已按缓存占用修正：缓存已有 " + wmi.Used + " MB 重定向写入，此刻确实在还原。";
                    return wmi;
                }
                wmiError = wmi.Error;
            }
            catch (Exception ex)
            {
                wmiError = ex.Message;
            }

            RemoteState smb = QuerySmb(t, timeoutMs);
            if (smb.Ok)
            {
                if (smb.UwfPresent && (smb.SourceConflict || smb.HasQueuedVolume || (!smb.FilterCurrent && smb.FilterNext)))
                {
                    VerifyFromText(t, smb, timeoutMs);
                }
                if (smb.UwfPresent && !smb.FilterCurrent && smb.FilterNext && smb.Used > 0)
                {
                    smb.FilterCurrent = true;
                    smb.FilterNext = true;
                    if (smb.StateFix.Length == 0)
                        smb.StateFix = "WMI 报告的过滤器状态与运行时事实不符：缓存已有 " + smb.Used +
                                       " MB 重定向写入，说明保护此刻确实在工作，已按事实判定为已开启。";
                }
                if (Uwf.RepairVolumesFromOverlay(smb.Volumes, smb.FilterCurrent, smb.Used))
                    smb.StateFix = "卷状态已按缓存占用修正：缓存已有 " + smb.Used + " MB 重定向写入，此刻确实在还原。";
                return smb;
            }

            smb.Error = "WMI：" + Wui.Short(wmiError, 100) + "\r\nSMB：" + smb.Error;
            // 两条通道都没通：不要显示成"走了 SMB"，那会误导排障
            smb.Transport = RemoteTransport.None;
            smb.UwfPresent = wmi != null && wmi.UwfPresent;
            return smb;
        }

        private static bool IsInvalidNamespace(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                string m = e.Message ?? "";
                if (m.IndexOf("Invalid namespace", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.IndexOf("无效命名空间", StringComparison.Ordinal) >= 0 ||
                    m.IndexOf("无效的命名空间", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// 目标机没有 UWF 的典型错误：命名空间不存在、类不存在、查询不到对象。
        /// 这些情况要显示为"无 UWF"，而不是"连接失败"。
        /// </summary>
        private static bool IsNoUwfError(Exception ex)
        {
            if (IsInvalidNamespace(ex)) return true;
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                string m = e.Message ?? "";
                if (m.IndexOf("Invalid class", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.IndexOf("无效的类", StringComparison.Ordinal) >= 0 ||
                    m.IndexOf("无效类", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>UWF 命名空间能连上不代表组件已启用：必须真的能查到 UWF_Filter。</summary>
        public static bool UwfFilterPresent(ManagementScope scope, out string error)
        {
            error = "";
            bool found = false;
            try
            {
                EachMo(scope, "SELECT * FROM UWF_Filter", delegate(ManagementObject mo)
                {
                    if (mo != null) found = true;
                });
            }
            catch (Exception ex)
            {
                error = IsNoUwfError(ex) ? "没有 UWF 组件" : ex.Message;
                return false;
            }
            if (!found) error = "没有 UWF 组件";
            return found;
        }

        /// <summary>枚举 WMI 查询结果并逐个释放（ManagementObject 持有 COM 句柄，必须 Dispose）。</summary>
        internal static void EachMo(ManagementScope scope, string query, Action<ManagementObject> handler)
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query)))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        handler(mo);
                    }
                }
            }
        }

        private static RemoteState QueryWmi(RemoteTarget t)
        {
            RemoteState st = new RemoteState();
            st.Transport = RemoteTransport.Wmi;

            // 先连 root\cimv2：这一步成功才说明"机器在线 + 账号可用"，失败原因最准确
            ManagementScope baseScope;
            try
            {
                baseScope = BuildScope(t, @"root\cimv2", 5);
            }
            catch (Exception ex)
            {
                st.Transport = RemoteTransport.None;
                st.Error = ex.Message;
                return st;
            }

            try
            {
                EachMo(baseScope, "SELECT Name FROM Win32_ComputerSystem", delegate(ManagementObject mo)
                {
                    st.MachineName = Str(mo, "Name");
                });
            }
            catch
            {
            }

            ManagementScope scope;
            try
            {
                scope = BuildScope(t, UwfNs, 5);
            }
            catch (Exception ex)
            {
                if (IsInvalidNamespace(ex))
                {
                    // 机器在线、账号可用，只是没有 UWF：这是"无 UWF"，不是"连接失败"
                    st.UwfPresent = false;
                    st.Ok = true;
                    st.Error = "";
                    return st;
                }
                st.Error = "已连上 WMI，但打不开 UWF 接口（" + Wui.Short(ex.Message, 80) + "）。";
                return st;
            }

            bool filterFound = false;
            try
            {
                EachMo(scope, "SELECT * FROM UWF_Filter", delegate(ManagementObject mo)
                {
                    // 部分 UWF 版本返回多个实例、其中一个的值是陈旧的：
                    // 首个实例定基准，后续按“任一为真”合并，并记下矛盾（触发文本复核）。
                    bool c = Bool(mo, "CurrentEnabled");
                    bool n = Bool(mo, "NextEnabled");
                    if (!filterFound)
                    {
                        st.FilterCurrent = c;
                        st.FilterNext = n;
                    }
                    else
                    {
                        if (c != st.FilterCurrent || n != st.FilterNext) st.SourceConflict = true;
                        if (c) st.FilterCurrent = true;
                        if (n) st.FilterNext = true;
                    }
                    filterFound = true;
                });
            }
            catch (Exception ex)
            {
                if (IsNoUwfError(ex))
                {
                    st.UwfPresent = false;
                    st.Ok = true;
                    st.Error = "";
                    return st;
                }
                st.Error = "UWF 接口已连上，但读取过滤器状态失败（" + Wui.Short(ex.Message, 70) + "）。";
                return st;
            }
            if (!filterFound)
            {
                // 命名空间在、类查询成功但没有对象：系统没有启用 UWF
                st.UwfPresent = false;
                st.Ok = true;
                st.Error = "";
                return st;
            }
            st.UwfPresent = true;

            try
            {
                EachMo(scope, "SELECT * FROM UWF_Servicing", delegate(ManagementObject mo)
                {
                    if (Bool(mo, "CurrentEnabled")) st.ServicingCurrent = true;
                    if (Bool(mo, "NextEnabled")) st.ServicingNext = true;
                });
            }
            catch
            {
            }

            List<VolumeState> volumes = new List<VolumeState>();
            // 同一个卷的“当前/下次”两个实例可能一个带盘符、一个只有卷 GUID：
            // 按盘符和卷名双索引合并，避免被拆成两个条目、C: 只剩“下次”的假状态。
            Dictionary<string, VolumeState> byLetter = new Dictionary<string, VolumeState>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, VolumeState> byName = new Dictionary<string, VolumeState>(StringComparer.OrdinalIgnoreCase);
            Dictionary<VolumeState, bool[]> seen = new Dictionary<VolumeState, bool[]>();
            try
            {
                EachMo(scope, "SELECT * FROM UWF_Volume", delegate(ManagementObject mo)
                {
                    string letter = Str(mo, "DriveLetter");
                    string vn = Str(mo, "VolumeName");
                    if (letter.Length == 0 && vn.Length == 0) return;
                    VolumeState v = null;
                    if (vn.Length > 0) byName.TryGetValue(vn, out v);
                    if (v == null && letter.Length > 0) byLetter.TryGetValue(letter, out v);
                    if (v == null)
                    {
                        v = new VolumeState();
                        v.Letter = letter;
                        v.VolumeName = vn;
                        seen[v] = new bool[2];
                        volumes.Add(v);
                    }
                    if (v.Letter.Length == 0 && letter.Length > 0) v.Letter = letter;
                    if (v.VolumeName.Length == 0 && vn.Length > 0) v.VolumeName = vn;
                    if (letter.Length > 0) byLetter[letter] = v;
                    if (vn.Length > 0) byName[vn] = v;

                    bool cur = Bool(mo, "CurrentSession");
                    bool prot = Bool(mo, "Protected");
                    if (cur)
                    {
                        v.ProtectedCurrent = prot;
                        v.SawCurrentSession = true;
                        seen[v][0] = true;
                    }
                    else
                    {
                        v.ProtectedNext = prot;
                        v.SawNextSession = true;
                        seen[v][1] = true;
                    }
                });
            }
            catch
            {
            }

            // 个别 UWF 版本只返回当前会话（或只返回下次会话）的实例：
            // 缺失的一侧按已知的一侧补齐，避免"已保护却显示未保护 / 已排队"。
            foreach (VolumeState v in volumes)
            {
                bool[] s;
                if (!seen.TryGetValue(v, out s)) continue;
                if (s[0] && !s[1]) v.ProtectedNext = v.ProtectedCurrent;
                else if (!s[0] && s[1]) v.ProtectedCurrent = v.ProtectedNext;
            }
            st.Volumes = volumes;
            st.VolumeInfoKnown = volumes.Count > 0;

            try
            {
                EachMo(scope, "SELECT * FROM UWF_Overlay", delegate(ManagementObject mo)
                {
                    st.Used = (int)Num(mo, "OverlayConsumption");
                    st.Free = (int)Num(mo, "AvailableSpace");
                    st.Warn = (int)Num(mo, "WarningOverlayThreshold");
                    st.Crit = (int)Num(mo, "CriticalOverlayThreshold");
                });
            }
            catch
            {
            }
            try
            {
                bool gotNextSession = false;
                EachMo(scope, "SELECT * FROM UWF_OverlayConfig", delegate(ManagementObject mo)
                {
                    // UWF_OverlayConfig 有两个实例：当前会话 / 下次会话（重启后生效）。
                    // 当前会话放 Max/Type（界面判定“生效类型”用）；下次会话放 NextMax/NextType，
                    // 这样刚提交、还没重启时详情也能显示“下次启动：上限 xxx（待重启生效）”。
                    // （WMI 不保证实例枚举顺序：当前会话始终覆盖；下次会话只取第一个。）
                    bool cur = Bool(mo, "CurrentSession");
                    if (cur)
                    {
                        st.Max = (int)Num(mo, "MaximumSize");
                        object ty = Val(mo, "Type");
                        if (ty != null) st.Type = Convert.ToInt32(ty);
                    }
                    else if (!gotNextSession)
                    {
                        gotNextSession = true;
                        st.NextMax = (int)Num(mo, "MaximumSize");
                        object ty = Val(mo, "Type");
                        if (ty != null) st.NextType = Convert.ToInt32(ty);
                    }
                });
            }
            catch
            {
            }

            if (st.MachineName.Length == 0)
            {
                // WMI 通道读不到主机名（SMB 脚本才有 NAME=），用 DNS 反查兜底，供清单备注显示
                try
                {
                    string host = System.Net.Dns.GetHostEntry(t.Host).HostName;
                    int dot = host.IndexOf('.');
                    st.MachineName = dot > 0 ? host.Substring(0, dot) : host;
                }
                catch
                {
                }
            }

            st.Ok = true;
            st.Error = "";
            return st;
        }

        private static RemoteState QuerySmb(RemoteTarget t, int timeoutMs)
        {
            RemoteState st = new RemoteState();
            st.Transport = RemoteTransport.Smb;

            string err = ConnectShare(t);
            if (err.Length > 0)
            {
                st.Error = err;
                return st;
            }

            UwfResult r = Exec(t, EncodedPowerShell(BuildStateScript()), timeoutMs);
            st.Raw = r.All;
            if (!r.Ok)
            {
                st.Error = r.TimedOut ? "查询超时（" + (timeoutMs / 1000) + " 秒）。" :
                           "查询失败（退出码 " + r.ExitCode + "）：" + Wui.Short(r.All, 140);
                return st;
            }

            bool gotOk = false;
            foreach (string rawLine in r.All.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("FILTER="))
                {
                    string[] p = line.Substring(7).Split('|');
                    if (p.Length >= 2) { st.FilterCurrent = p[0] == "1"; st.FilterNext = p[1] == "1"; }
                }
                else if (line.StartsWith("SERV="))
                {
                    string[] p = line.Substring(5).Split('|');
                    if (p.Length >= 2) { st.ServicingCurrent = p[0] == "1"; st.ServicingNext = p[1] == "1"; }
                }
                else if (line.StartsWith("OVL="))
                {
                    string[] p = line.Substring(4).Split('|');
                    int a;
                    if (p.Length >= 1 && int.TryParse(p[0], out a)) st.Used = a;
                    if (p.Length >= 2 && int.TryParse(p[1], out a)) st.Free = a;
                    if (p.Length >= 3 && int.TryParse(p[2], out a)) st.Max = a;
                    if (p.Length >= 4 && int.TryParse(p[3], out a)) st.Type = a;
                    if (p.Length >= 5 && int.TryParse(p[4], out a)) st.Warn = a;
                    if (p.Length >= 6 && int.TryParse(p[5], out a)) st.Crit = a;
                }
                else if (line.StartsWith("OVLN="))
                {
                    string[] p = line.Substring(5).Split('|');
                    int a;
                    if (p.Length >= 1 && int.TryParse(p[0], out a)) st.NextMax = a;
                    if (p.Length >= 2 && int.TryParse(p[1], out a)) st.NextType = a;
                }
                else if (line.StartsWith("VOL="))
                {
                    st.UwfPresent = true;
                    st.VolumeInfoKnown = true;
                    string[] p = line.Substring(4).Split('|');
                    // 新格式：盘符|卷名|当前会话|保护    旧格式：盘符|当前会话|保护
                    string letter = "", vn = "", cur = "", prot = "";
                    if (p.Length >= 4) { letter = p[0].Trim(); vn = p[1].Trim(); cur = p[2]; prot = p[3]; }
                    else if (p.Length >= 3) { letter = p[0].Trim(); cur = p[1]; prot = p[2]; }
                    if (cur.Length > 0)
                    {
                        // 盘符 + 卷名双索引合并：两个实例可能一个带盘符、一个只有卷 GUID
                        VolumeState v = null;
                        foreach (VolumeState x in st.Volumes)
                        {
                            if (letter.Length > 0 && string.Equals(x.Letter, letter, StringComparison.OrdinalIgnoreCase)) { v = x; break; }
                            if (vn.Length > 0 && string.Equals(x.VolumeName, vn, StringComparison.OrdinalIgnoreCase)) { v = x; break; }
                        }
                        if (v == null)
                        {
                            v = new VolumeState();
                            v.Letter = letter;
                            v.VolumeName = vn;
                            st.Volumes.Add(v);
                        }
                        if (v.Letter.Length == 0) v.Letter = letter;
                        if (v.VolumeName.Length == 0) v.VolumeName = vn;
                        bool isProt = prot == "1";
                        if (cur == "1") { v.ProtectedCurrent = isProt; v.SawCurrentSession = true; }
                        else { v.ProtectedNext = isProt; v.SawNextSession = true; }
                    }
                }
                else if (line == "OK=1")
                {
                    gotOk = true;
                    st.UwfPresent = true;
                }
                else if (line.StartsWith("NAME="))
                {
                    st.MachineName = line.Substring(5).Trim();
                }
                else if (line.StartsWith("ERR="))
                {
                    st.Error = "目标机读取 UWF 失败（" + Wui.Short(line.Substring(4), 60) + "）。";
                }
            }

            // 个别 UWF 版本只返回一侧实例：缺的那侧按已知侧补齐，避免"已保护却显示未保护 / 已排队"
            foreach (VolumeState v in st.Volumes)
            {
                if (v.SawCurrentSession && !v.SawNextSession) v.ProtectedNext = v.ProtectedCurrent;
                else if (!v.SawCurrentSession && v.SawNextSession) v.ProtectedCurrent = v.ProtectedNext;
            }

            if (!gotOk)
            {
                if (st.Error.Length == 0) st.Error = "目标机返回内容无法识别。";
                return st;
            }
            st.Ok = true;
            st.Error = "";
            return st;
        }

        /// <summary>
        /// 只取 uwfmgr 文本状态的脚本（用于复核）：
        /// WMI 读出来的“排队 / 未保护”和真实状态经常对不上，而老师核对的是 uwfmgr get-config。
        /// </summary>
        public static string BuildTextStateScript()
        {
            // 逐行输出（CFGL=/VCFGL= 前缀），不要把整个输出拼成一行：
            // 解析器靠“当前会话 / 下次会话”标题分节，拼一行会让分节状态机失效。
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference='Continue'");
            ps.AppendLine("$cfg = (& uwfmgr.exe get-config 2>&1)");
            ps.AppendLine("foreach ($l in @($cfg)) { if ($l) { 'CFGL=' + $l } }");
            ps.AppendLine("foreach ($di in [System.IO.DriveInfo]::GetDrives()) {");
            ps.AppendLine("  if ($di.DriveType -ne 'Fixed') { continue }");
            ps.AppendLine("  $lt = $di.Name.Substring(0,2)");
            ps.AppendLine("  $t = (& uwfmgr.exe volume get-config $lt 2>&1)");
            // 部分系统版本只认 "C:\" 形式的卷参数，"C:" 会拿不到输出（本地兜底有先例）：
            // 第一遍没读出保护状态就用 C:\ 重试，否则卷状态复核整步落空，WMI 陈旧值原样保留。
            ps.AppendLine("  if (-not (($t -join ' ') -match '保护|状态|Protect|State')) { $t = (& uwfmgr.exe volume get-config ($lt + '\\') 2>&1) }");
            ps.AppendLine("  foreach ($l in @($t)) { if ($l) { 'VCFGL=' + $lt + '|' + $l } }");
            ps.AppendLine("}");
            return ps.ToString();
        }

        /// <summary>找卷条目：按盘符，找不到再按卷名。</summary>
        private static VolumeState FindVolume(RemoteState st, string letter, string vn)
        {
            foreach (VolumeState v in st.Volumes)
            {
                if (letter.Length > 0 && string.Equals(v.Letter, letter, StringComparison.OrdinalIgnoreCase)) return v;
                if (vn.Length > 0 && string.Equals(v.VolumeName, vn, StringComparison.OrdinalIgnoreCase)) return v;
            }
            return null;
        }

        /// <summary>用 uwfmgr 文本复核过滤器与卷状态；文本解析出来的值覆盖 WMI（文本是管理员看到的真相）。</summary>
        private static void VerifyFromText(RemoteTarget t, RemoteState st, int timeoutMs)
        {
            // 文本复核要起 PowerShell + 每个盘跑一次 uwfmgr，是最慢的一步。
            // 限得太死（<10s）会在慢机器上整步失败、保留 WMI 陈旧值——误报“待重启”。
            // 只对可疑机器执行这一步，20 秒的预算换得准是划算的。
            UwfResult r = Exec(t, EncodedPowerShell(BuildTextStateScript()), Math.Min(timeoutMs, 20000));
            // 无论成败都留档：原始输出随“原始输出”对话框展示，复核失败时能看到 uwfmgr 到底吐了什么
            st.TextRaw = r.All.Length > 6000 ? r.All.Substring(0, 6000) + "\r\n…（已截断）" : r.All;
            if (!r.Ok || r.All.Length == 0)
            {
                if (st.StateFix.Length == 0)
                    st.StateFix = r.TimedOut
                        ? "uwfmgr 文本复核超时（>20 秒），当前显示的是 WMI 读数（部分版本的 WMI 会把“启用”读成旧的关闭状态）"
                        : "uwfmgr 文本复核失败（退出码 " + r.ExitCode + "），当前显示的是 WMI 读数（部分版本的 WMI 会把“启用”读成旧的关闭状态）";
                return;
            }

            StringBuilder cfg = new StringBuilder();
            Dictionary<string, StringBuilder> vcfg = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in r.All.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("CFGL="))
                {
                    cfg.AppendLine(line.Substring(5));
                }
                else if (line.StartsWith("VCFGL="))
                {
                    string body = line.Substring(6);
                    int bar = body.IndexOf('|');
                    if (bar <= 0) continue;
                    string letter = body.Substring(0, bar).Trim();
                    StringBuilder sb;
                    if (!vcfg.TryGetValue(letter, out sb))
                    {
                        sb = new StringBuilder();
                        vcfg[letter] = sb;
                    }
                    sb.AppendLine(body.Substring(bar + 1));
                }
            }

            bool corrected = false;
            if (cfg.Length > 0)
            {
                bool? cur, next;
                Uwf.ParseFilterStateText(cfg.ToString(), out cur, out next);
                if (cur.HasValue && cur.Value != st.FilterCurrent) corrected = true;
                if (next.HasValue && next.Value != st.FilterNext) corrected = true;
                if (cur.HasValue) st.FilterCurrent = cur.Value;
                if (next.HasValue) st.FilterNext = next.Value;
            }

            foreach (KeyValuePair<string, StringBuilder> kv in vcfg)
            {
                bool? cur, next;
                Uwf.ParseVolumeText(kv.Value.ToString(), out cur, out next);
                VolumeState v = FindVolume(st, kv.Key, "");
                if (v == null)
                {
                    v = new VolumeState();
                    v.Letter = kv.Key;
                    st.Volumes.Add(v);
                    st.VolumeInfoKnown = true;
                }
                if (cur.HasValue) { v.ProtectedCurrent = cur.Value; v.SawCurrentSession = true; }
                if (next.HasValue) { v.ProtectedNext = next.Value; v.SawNextSession = true; }
                // 文本只给出一侧时不要凭空认定“当前没保护”：uwfmgr 的部分版本/语言只在
                // 单处打印保护状态，把它当成“当前=下次”才不会把正在还原的机器显示成待重启。
                if (!cur.HasValue && next.HasValue)
                {
                    v.ProtectedCurrent = next.Value;
                    v.SawCurrentSession = true;
                }
                if (!cur.HasValue && !next.HasValue)
                {
                    // 解析失败：卷的 uwfmgr 文本认不出格式。此时绝不能让 WMI 的陈旧值
                    // 原样保留——它正是“待重启”误报的来源。兜底：
                    // 文本复核已确认过滤器“当前开/下次开”（即没有排队的过滤器变更），
                    // 而 WMI 却说这台卷“下次才保护”——过滤器开着的机器重启后卷必然跟着生效，
                    // 这几乎一定是 WMI 陈旧读数，把当前侧跟随过滤器置为已保护。
                    // （真实的“排队关闭卷保护”形态是 cur=true/next=false，不会被这条兜底碰到。）
                    if (!v.ProtectedCurrent && v.ProtectedNext && st.FilterCurrent && st.FilterNext)
                    {
                        v.ProtectedCurrent = true;
                        v.SawCurrentSession = true;
                        if (st.StateFix.Length == 0)
                            st.StateFix = kv.Key + " 的 uwfmgr 卷输出没能解析（原文见「原始输出」末尾复核段），已按事实修正：" +
                                         "过滤器当前/下次均开启且无排队变更，该卷此刻确实在保护，WMI 的“下次才保护”是陈旧读数。";
                    }
                    else if (st.StateFix.Length == 0)
                    {
                        st.StateFix = "复核读到了 " + kv.Key + " 的 uwfmgr 输出，但没能解析出保护状态（原文见「原始输出」末尾的复核段）。";
                    }
                }
            }
            if (vcfg.Count == 0 && st.StateFix.Length == 0)
                st.StateFix = "复核完成但没有读到任何卷的 uwfmgr 输出（卷命令失败或脚本超时），当前显示的是 WMI 读数。";

            if (corrected && st.StateFix.Length == 0)
                st.StateFix = "WMI 读到的保护状态是陈旧值，已按目标机 uwfmgr 实际输出修正。";
        }

        public static string BuildStateScript()
        {
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference='Stop'");
            ps.AppendLine("try {");
            ps.AppendLine("'NAME=' + $env:COMPUTERNAME");
            ps.AppendLine("$ns='root/standardcimv2/embedded'");
            ps.AppendLine("$f=Get-CimInstance -Namespace $ns -Class UWF_Filter");
            ps.AppendLine("'FILTER=' + [int]$f.CurrentEnabled + '|' + [int]$f.NextEnabled");
            ps.AppendLine("$s=Get-CimInstance -Namespace $ns -Class UWF_Servicing");
            ps.AppendLine("'SERV=' + [int]$s.CurrentEnabled + '|' + [int]$s.NextEnabled");
            ps.AppendLine("$o=Get-CimInstance -Namespace $ns -Class UWF_Overlay");
            // UWF_OverlayConfig 有「当前会话 / 下次会话」两个实例，必须只取当前会话：
            // 否则 $oc.MaximumSize / $oc.Type 会变成数组拼接（如 "4096 8192"），解析失败，上限和类型恒为未知
            ps.AppendLine("$oc=Get-CimInstance -Namespace $ns -Class UWF_OverlayConfig | Where-Object { $_.CurrentSession } | Select-Object -First 1");
            ps.AppendLine("'OVL=' + $o.OverlayConsumption + '|' + $o.AvailableSpace + '|' + $oc.MaximumSize + '|' + $oc.Type + '|' + $o.WarningOverlayThreshold + '|' + $o.CriticalOverlayThreshold");
            ps.AppendLine("$ocn=Get-CimInstance -Namespace $ns -Class UWF_OverlayConfig | Where-Object { -not $_.CurrentSession } | Select-Object -First 1");
            ps.AppendLine("'OVLN=' + $ocn.MaximumSize + '|' + $ocn.Type");
            ps.AppendLine("Get-CimInstance -Namespace $ns -Class UWF_Volume | ForEach-Object { 'VOL=' + $_.DriveLetter + '|' + $_.VolumeName + '|' + [int]$_.CurrentSession + '|' + [int]$_.Protected }");
            ps.AppendLine("'OK=1'");
            ps.AppendLine("} catch { 'ERR=' + $_.Exception.GetType().Name }");
            return ps.ToString();
        }

        public static string EncodedPowerShell(string script)
        {
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return "powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64;
        }

        // ---------------------------------------------------------------- smb exec

        public static UwfResult Exec(RemoteTarget t, string command, int timeoutMs)
        {
            UwfResult r = new UwfResult();
            r.Command = command;

            string auth = ConnectShare(t);
            if (auth.Length > 0)
            {
                r.StdErr = auth;
                r.ExitCode = -14;
                return r;
            }

            try
            {
                string root = ShareRoot(t);
                try
                {
                    Directory.CreateDirectory(root);
                }
                catch (Exception ex)
                {
                    r.StdErr = "无法访问 \\\\" + t.Host + "\\C$（" + ex.Message + "）。目标机需开启“文件和打印机共享”，且当前账号需是它的管理员。";
                    r.ExitCode = -10;
                    return r;
                }

                string id = Guid.NewGuid().ToString("N").Substring(0, 8);
                string runName = "run_" + id + ".cmd";
                string outName = "out_" + id + ".txt";
                string rcName = "rc_" + id + ".txt";
                string doneName = "done_" + id + ".txt";

                string script =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    command + " > \"C:\\Windows\\Temp\\UWFTeacher\\" + outName + "\" 2>&1\r\n" +
                    // 注意：重定向必须写成 "> 文件 echo …" 或 "echo … > 文件"（> 前有空格），
                    // 否则 cmd 会把紧邻的个位数字当作文件句柄（echo 0> f），退出码永远读不回来。
                    "> \"C:\\Windows\\Temp\\UWFTeacher\\" + rcName + "\" echo %ERRORLEVEL%\r\n" +
                    "> \"C:\\Windows\\Temp\\UWFTeacher\\" + doneName + "\" echo 1\r\n";

                try
                {
                    File.WriteAllText(Path.Combine(root, runName), script, ScriptEncoding());
                }
                catch (Exception ex)
                {
                    r.StdErr = "无法写入远程脚本：" + ex.Message;
                    r.ExitCode = -11;
                    return r;
                }

                string err;
                uint pid = 0;
                StartRemoteProcess(t, "cmd.exe /c \"C:\\Windows\\Temp\\UWFTeacher\\" + runName + "\"", out err, out pid);
                if (err.Length > 0)
                {
                    Cleanup(root, id);   // 启动失败也要清掉目标机上的脚本，别把命令明文留在 Temp 里
                    r.StdErr = err;
                    r.ExitCode = -12;
                    return r;
                }

                DateTime deadline = DateTime.Now.AddMilliseconds(timeoutMs);
                string done = Path.Combine(root, doneName);
                while (DateTime.Now < deadline)
                {
                    try
                    {
                        if (File.Exists(done))
                        {
                            string rcText;
                            try { rcText = File.ReadAllText(Path.Combine(root, rcName)).Trim(); }
                            catch { rcText = ""; }
                            int rc;
                            if (!int.TryParse(rcText, out rc)) rc = -1;
                            r.ExitCode = rc;
                            try { r.StdOut = File.ReadAllText(Path.Combine(root, outName), Uwf.OemEncoding()); }
                            catch { r.StdOut = ""; }
                            Cleanup(root, id);
                            return r;
                        }
                    }
                    catch
                    {
                    }
                    System.Threading.Thread.Sleep(300);
                }

                Cleanup(root, id);
                if (pid != 0)
                {
                    // 超时后把目标机上的 cmd 进程树杀掉：否则 uwfmgr 还在跑，
                    // 老师重试时会撞到“另一个操作正在进行”。
                    try
                    {
                        string killErr;
                        uint ignored;
                        StartRemoteProcess(t, "taskkill.exe /PID " + pid + " /T /F", out killErr, out ignored);
                    }
                    catch
                    {
                    }
                }
                r.TimedOut = true;
                r.StdErr = "等待目标机返回超时（" + (timeoutMs / 1000) + " 秒）。";
                r.ExitCode = -13;
                return r;
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        /// <summary>远程 .cmd 固定按 GBK 写入：脚本里是 chcp 936，用教师机的 ANSI（英文系统 1252）写会把中文路径变问号。</summary>
        private static Encoding ScriptEncoding()
        {
            try { return Encoding.GetEncoding(936); }
            catch { return Encoding.Default; }
        }

        /// <summary>路径等字面量进 .cmd 时把 % 转义成 %%，否则会被 cmd 当变量展开。</summary>
        private static string CmdText(string text)
        {
            return text == null ? "" : text.Replace("%", "%%");
        }

        private static void Cleanup(string root, string id)
        {
            try { File.Delete(Path.Combine(root, "run_" + id + ".cmd")); } catch { }
            try { File.Delete(Path.Combine(root, "out_" + id + ".txt")); } catch { }
            try { File.Delete(Path.Combine(root, "rc_" + id + ".txt")); } catch { }
            try { File.Delete(Path.Combine(root, "done_" + id + ".txt")); } catch { }
        }

        /// <summary>直接启动一个程序（不等待、不重定向输出），用于交互式安装包。</summary>
        public static UwfResult LaunchAndWait(RemoteTarget t, string commandLine, int timeoutMs)
        {
            UwfResult r = new UwfResult();
            r.Command = commandLine;
            string err;
            uint pid = 0;
            StartRemoteProcess(t, commandLine, out err, out pid);
            if (err.Length > 0)
            {
                r.StdErr = err;
                r.ExitCode = -12;
                return r;
            }
            string waitScript = "$ErrorActionPreference='Stop'; $p=" + pid + "; $sw=[Diagnostics.Stopwatch]::StartNew(); " +
                                "while($sw.ElapsedMilliseconds -lt " + timeoutMs + "){ " +
                                "$proc=Get-CimInstance Win32_Process -Filter ('ProcessId=' + $p) -ErrorAction SilentlyContinue; " +
                                "if(-not $proc){ 'DONE=1'; exit 0 }; Start-Sleep -Seconds 2 }; 'TIMEOUT=1'; exit 124";
            UwfResult wait = Exec(t, EncodedPowerShell(waitScript), timeoutMs + 30000);
            r.StdOut = wait.All;
            r.ExitCode = wait.Ok ? 0 : (wait.TimedOut ? -13 : wait.ExitCode);
            r.TimedOut = wait.TimedOut || wait.ExitCode == 124;
            if (r.TimedOut) r.StdErr = "等待学生机安装程序退出超时（" + (timeoutMs / 60000) + " 分钟）。";
            return r;
        }

        /// <summary>启动远程进程并带回 PID：后面靠它做“还在装吗”的心跳，而不是干等 30 分钟。</summary>
        public static bool StartProcess(RemoteTarget t, string commandLine, out string error, out uint pid)
        {
            StartRemoteProcess(t, commandLine, out error, out pid);
            return error.Length == 0 && pid != 0;
        }

        /// <summary>进程是否还在：1 = 在，0 = 已退出，-1 = 查不到（网络/WMI 抖动，不等于退出）。</summary>
        public static int ProcessAlive(RemoteTarget t, uint pid)
        {
            if (pid == 0) return 0;
            try
            {
                ManagementScope scope = BuildScope(t, @"root\cimv2", 10);
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT ProcessId FROM Win32_Process WHERE ProcessId=" + pid)))
                using (ManagementObjectCollection list = s.Get())
                {
                    foreach (ManagementObject mo in list)
                    {
                        mo.Dispose();
                        return 1;
                    }
                    return 0;
                }
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// 等远程进程退出，边等边回报“已用多少秒”，并且随时可以取消（取消时顺手杀掉学生机上的进程树）。
        /// 用“直接启动进程 + 轮询 PID”的方式，不用 cmd 包一层：
        /// cmd 包装会等整个控制台进程组，安装包一旦拉起子进程就会连着子进程一起挂住，
        /// 表现就是“安装永远不结束”。直接盯安装包自己的 PID，它退出就是退出。
        /// </summary>
        public static UwfResult WaitProcess(RemoteTarget t, uint pid, int timeoutMs, Action<int> heartbeat,
                                            Func<bool> cancelled)
        {
            UwfResult r = new UwfResult();
            r.Command = "wait pid " + pid;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            int errors = 0;
            int lastBeat = -1;

            while (true)
            {
                if (cancelled != null && cancelled())
                {
                    // 取消时把安装包连子进程一起杀掉，别在学生机上留个看不见的安装窗口
                    try
                    {
                        string killErr;
                        uint ignored;
                        StartRemoteProcess(t, "taskkill.exe /PID " + pid + " /T /F", out killErr, out ignored);
                    }
                    catch { }
                    r.ExitCode = -15;
                    r.StdErr = "已取消（学生机上的安装进程已结束）。";
                    return r;
                }

                int alive = ProcessAlive(t, pid);
                if (alive == 0)
                {
                    r.ExitCode = 0;
                    r.StdOut = "安装程序已退出（用时 " + (int)sw.Elapsed.TotalSeconds + " 秒）";
                    return r;
                }
                if (alive < 0)
                {
                    errors++;
                    if (errors >= 5)
                    {
                        r.ExitCode = -1;
                        r.StdErr = "连续多次查不到安装进程（网络或 WMI 中断），无法确认是否安装完成。请到学生机上看一眼。";
                        return r;
                    }
                }
                else errors = 0;

                if (sw.ElapsedMilliseconds >= timeoutMs)
                {
                    r.ExitCode = -13;
                    r.TimedOut = true;
                    r.StdErr = "等待安装程序退出超时（" + (timeoutMs / 60000) + " 分钟）。安装可能还在学生机上进行，请到机器上看，或先别恢复还原。";
                    return r;
                }

                int sec = (int)sw.Elapsed.TotalSeconds;
                if (heartbeat != null && sec / 5 != lastBeat)
                {
                    lastBeat = sec / 5;
                    try { heartbeat(sec); } catch { }
                }
                System.Threading.Thread.Sleep(500);
            }
        }

        /// <summary>兼容旧签名：不取消。</summary>
        public static UwfResult WaitProcess(RemoteTarget t, uint pid, int timeoutMs, Action<int> heartbeat)
        {
            return WaitProcess(t, pid, timeoutMs, heartbeat, null);
        }

        // ---------------------------------------------------------------- installer run（带回传输出）

        /// <summary>
        /// 以“登录用户”的会话启动安装程序（安装界面出现在学生机屏幕上），并把输出与退出码写进文件。
        /// 只用于「以登录用户运行」；默认安装走 StartProcess + WaitProcess（直接盯安装包自己的 PID）。
        /// 注意：这里用批处理跑安装包——批处理只等它启动的那个进程，不会被安装包拉起的子进程连累；
        /// 等待也只认批处理写出来的 done 标记，不去等计划任务的“运行中”状态（那个会被子进程拖住）。
        /// </summary>
        public static bool StartInstallInteractive(RemoteTarget t, string commandLine, string workDir,
                                                   out string reportId, out uint outerPid, out string error)
        {
            reportId = "";
            outerPid = 0;
            error = "";
            if (string.IsNullOrEmpty(workDir)) workDir = @"C:\Windows\Temp\UWFTeacher\deploy";

            string auth = ConnectShare(t);
            if (auth.Length > 0) { error = auth; return false; }
            try
            {
                string root = ShareRoot(t);
                try { Directory.CreateDirectory(root); }
                catch (Exception ex) { error = "无法访问 \\\\" + t.Host + "\\C$（" + ex.Message + "）。"; return false; }

                string id = Guid.NewGuid().ToString("N").Substring(0, 8);
                string outName = "inst_" + id + ".out";     // 安装包自己的输出
                string rcName = "inst_" + id + ".rc";       // 安装包的退出码
                string doneName = "inst_" + id + ".done";   // 安装包跑完的标记（批处理在安装包退出后写）
                string runName = "inst_" + id + ".cmd";     // 外层脚本（我们启动它）
                string innerName = "inst_" + id + "_inner.cmd";
                string psName = "inst_" + id + ".ps1";
                string psLogName = "inst_" + id + ".pslog";

                // 内层（在计划任务里、以登录用户身份执行）：切到安装包目录 → 运行 → 写输出/退出码/done
                string inner =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    "cd /d \"" + CmdText(workDir) + "\" 2>nul\r\n" +
                    commandLine + " > \"C:\\Windows\\Temp\\UWFTeacher\\" + outName + "\" 2>&1\r\n" +
                    "> \"C:\\Windows\\Temp\\UWFTeacher\\" + rcName + "\" echo %ERRORLEVEL%\r\n" +
                    "> \"C:\\Windows\\Temp\\UWFTeacher\\" + doneName + "\" echo 1\r\n";

                // 外层：把内层排进计划任务（Interactive 令牌，不需要密码，只在用户已登录时运行），
                // 然后只等 done 标记——不等任务状态，避免被安装包的子进程拖住
                string ps =
                    "$ErrorActionPreference='Continue'\r\n" +
                    "$u=(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).UserName\r\n" +
                    "if(-not $u){ 'NO-LOGON-USER'; exit 3 }\r\n" +
                    "$n='UWFt-" + id + "'\r\n" +
                    "$a=New-ScheduledTaskAction -Execute 'cmd.exe' -Argument ('/c \"C:\\Windows\\Temp\\UWFTeacher\\" + innerName + "\"')\r\n" +
                    "$p=New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest\r\n" +
                    "Register-ScheduledTask -TaskName $n -Action $a -Principal $p -Force | Out-Null\r\n" +
                    "Start-ScheduledTask -TaskName $n\r\n" +
                    "$deadline=(Get-Date).AddMinutes(30)\r\n" +
                    "while((Get-Date) -lt $deadline){ " +
                    "if(Test-Path 'C:\\Windows\\Temp\\UWFTeacher\\" + doneName + "'){ break }; Start-Sleep -Seconds 2 }\r\n" +
                    "Unregister-ScheduledTask -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue\r\n" +
                    "'TASK-END'\r\n";
                File.WriteAllText(Path.Combine(root, psName), ps, new UTF8Encoding(true));

                string outer =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"C:\\Windows\\Temp\\UWFTeacher\\" + psName + "\" > \"C:\\Windows\\Temp\\UWFTeacher\\" + psLogName + "\" 2>&1\r\n";

                try
                {
                    File.WriteAllText(Path.Combine(root, innerName), inner, ScriptEncoding());
                    File.WriteAllText(Path.Combine(root, runName), outer, ScriptEncoding());
                }
                catch (Exception ex)
                {
                    error = "无法写入远程脚本：" + ex.Message;
                    return false;
                }

                string startErr;
                StartRemoteProcess(t, "cmd.exe /c \"C:\\Windows\\Temp\\UWFTeacher\\" + runName + "\"", out startErr, out outerPid);
                if (startErr.Length > 0)
                {
                    error = startErr;
                    try { CleanupInstall(root, id); } catch { }
                    return false;
                }
                reportId = id;
                return true;
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        /// <summary>
        /// 等安装跑完（done 标记出现），随后读回安装包的输出与退出码，写进返回值。
        /// 边等边回报已用秒数；随时可取消（取消时结束计划任务并杀掉外层脚本进程树）。
        /// </summary>
        public static UwfResult WaitInstall(RemoteTarget t, string reportId, uint outerPid, int timeoutMs,
                                            Action<int> heartbeat, Func<bool> cancelled)
        {
            UwfResult r = new UwfResult();
            r.Command = "install " + reportId;

            string auth = ConnectShare(t);
            if (auth.Length > 0) { r.StdErr = auth; r.ExitCode = -14; return r; }
            try
            {
                string root = ShareRoot(t);
                string doneFile = Path.Combine(root, "inst_" + reportId + ".done");
                string outFile = Path.Combine(root, "inst_" + reportId + ".out");
                string rcFile = Path.Combine(root, "inst_" + reportId + ".rc");
                string psLog = Path.Combine(root, "inst_" + reportId + ".pslog");

                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                int lastBeat = -1;
                while (true)
                {
                    if (cancelled != null && cancelled())
                    {
                        try
                        {
                            string e1, e2;
                            uint u;
                            StartRemoteProcess(t, "schtasks.exe /end /tn UWFt-" + reportId, out e1, out u);
                            if (outerPid != 0) StartRemoteProcess(t, "taskkill.exe /PID " + outerPid + " /T /F", out e2, out u);
                        }
                        catch { }
                        r.ExitCode = -15;
                        r.StdErr = "已取消（学生机上的安装进程已结束）。";
                        return r;
                    }

                    bool done = false;
                    try { done = File.Exists(doneFile); } catch { }
                    if (done) break;

                    if (sw.ElapsedMilliseconds >= timeoutMs)
                    {
                        r.TimedOut = true;
                        r.ExitCode = -13;
                        r.StdErr = "等待安装脚本结束超时（" + (timeoutMs / 60000) + " 分钟）。安装可能仍在学生机上进行，请到机器上确认，先别恢复还原。";
                        return r;
                    }

                    int sec = (int)sw.Elapsed.TotalSeconds;
                    if (heartbeat != null && sec / 5 != lastBeat)
                    {
                        lastBeat = sec / 5;
                        try { heartbeat(sec); } catch { }
                    }
                    System.Threading.Thread.Sleep(500);
                }

                string output = "";
                string rcText = "";
                string psOut = "";
                try { output = File.ReadAllText(outFile, Uwf.OemEncoding()); } catch { }
                try { rcText = File.ReadAllText(rcFile).Trim(); } catch { }
                try { psOut = File.ReadAllText(psLog, Uwf.OemEncoding()); } catch { }

                int rc;
                if (int.TryParse(rcText, out rc)) r.ExitCode = rc;
                else
                {
                    r.ExitCode = -1;
                    // 退出码都没写出来：要么安装包把 cmd 打崩了，要么交互模式里根本没有登录用户
                    r.StdErr = psOut.IndexOf("NO-LOGON-USER", StringComparison.OrdinalIgnoreCase) >= 0
                        ? "学生机上当前没有登录的用户，无法以登录用户身份启动。让一台学生机登录后再试，或去掉“以登录用户身份运行”。"
                        : (psOut.Length > 0 ? UiShort(psOut, 400) : "拿不到安装程序的退出码。");
                }
                r.StdOut = output;
                if (output.Length == 0 && psOut.Length > 0) r.StdOut = UiShort(psOut, 400);

                try { CleanupInstall(root, reportId); } catch { }
                return r;
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        private static string UiShort(string s, int max)
        {
            if (s == null) return "";
            s = s.Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        private static void CleanupInstall(string root, string id)
        {
            string[] names = { "inst_" + id + ".cmd", "inst_" + id + "_inner.cmd", "inst_" + id + ".ps1",
                               "inst_" + id + ".out", "inst_" + id + ".rc", "inst_" + id + ".done", "inst_" + id + ".pslog" };
            foreach (string n in names) { try { File.Delete(Path.Combine(root, n)); } catch { } }
        }

        public static UwfResult Launch(RemoteTarget t, string commandLine)
        {
            UwfResult r = new UwfResult();
            r.Command = commandLine;
            string err;
            StartRemoteProcess(t, commandLine, out err);
            if (err.Length > 0)
            {
                r.StdErr = err;
                r.ExitCode = -12;
            }
            else
            {
                r.StdOut = "已启动";
            }
            return r;
        }

        private static void StartRemoteProcess(RemoteTarget t, string commandLine, out string error)
        {
            uint ignoredPid;
            StartRemoteProcess(t, commandLine, out error, out ignoredPid);
        }

        private static void StartRemoteProcess(RemoteTarget t, string commandLine, out string error, out uint processId)
        {
            error = "";
            processId = 0;
            try
            {
                ManagementScope scope = BuildScope(t, @"root\cimv2", 10);
                using (ManagementClass mc = new ManagementClass(scope, new ManagementPath("Win32_Process"), null))
                {
                    using (ManagementBaseObject inParams = mc.GetMethodParameters("Create"))
                    {
                        inParams["CommandLine"] = commandLine;
                        using (ManagementBaseObject outParams = mc.InvokeMethod("Create", inParams, null))
                        {
                            uint ret = 0;
                            try { ret = Convert.ToUInt32(outParams["ReturnValue"]); } catch { }
                            try { processId = Convert.ToUInt32(outParams["ProcessId"]); } catch { }
                            if (ret != 0)
                            {
                                error = "目标机拒绝执行命令（WMI 返回码 " + ret + "）。请确认账号是目标机管理员，且目标机开启了 WMI。";
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = "无法连接目标机的 WMI（" + ex.Message + "）。请确认目标机已开机、防火墙允许 WMI/RPC、账号有管理员权限。";
                return;
            }
            return;
        }

        // ---------------------------------------------------------------- 换壁纸

        /// <summary>
        /// 远程换桌面壁纸：图片推到 C:\Windows\Temp\UWFTeacher，再用计划任务（登录用户 Interactive 令牌）
        /// 在用户会话里调 SystemParametersInfo 生效——WMI 直接创建的进程在 session 0，
        /// 改不了已登录用户的桌面，必须借计划任务进用户会话（与远程安装同一套路）。
        /// style: fill / fit / stretch / center / tile。
        /// </summary>
        public static UwfResult SetWallpaper(RemoteTarget t, string localImage, string style, int timeoutMs, Func<bool> cancelled)
        {
            UwfResult r = new UwfResult();
            r.Command = "换壁纸 " + Path.GetFileName(localImage);

            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            // 图片 / BMP / 结果标记放 Public 下的专用目录：C:\Windows\Temp 会被很多机房镜像的开机清理脚本清空，
            // 而且标准用户默认读不了里面别人创建的文件（表现为设完壁纸重启后桌面变黑）。Public 对所有用户可读可写。
            string dir = @"C:\Users\Public\UWFtool\wallpaper";
            string ext = (Path.GetExtension(localImage) ?? "").ToLowerInvariant();
            if (ext.Length == 0 || ext.Length > 5) ext = ".jpg";
            // 图片用固定文件名：换一次覆盖一次，不往目标机堆垃圾文件
            //（壁纸注册表指向它，所以成功后保留图片，只清脚本）
            string imgName = "uwf_wallpaper" + ext;
            // 转出的 BMP 用固定名并长期保留：注册表 Wallpaper 指向它，
            // 删了重启桌面就黑；每次换壁纸覆盖，不会堆积
            string bmpName = "uwf_wallpaper_set.bmp";
            string innerName = "wall_" + id + ".ps1";          // 计划任务里跑：真正改壁纸（用户会话）
            string outerPsName = "wall_" + id + ".outer.ps1";  // WMI 里跑：注册计划任务并等完成标记
            string runName = "wall_" + id + ".cmd";
            string doneName = "wall_" + id + ".done";
            string logName = "wall_" + id + ".log";

            string auth = ConnectShare(t);
            if (auth.Length > 0) { r.StdErr = auth; r.ExitCode = -14; return r; }
            try
            {
                string root = @"\\" + t.Host + @"\C$\Users\Public\UWFtool\wallpaper";
                try { Directory.CreateDirectory(root); }
                catch (Exception ex) { r.StdErr = "无法访问 \\\\" + t.Host + "\\C$（" + ex.Message + "）。"; r.ExitCode = -14; return r; }

                // 1) 推图片
                try
                {
                    CopyFileWithProgress(localImage, Path.Combine(root, imgName), null);
                }
                catch (Exception ex)
                {
                    r.StdErr = "分发壁纸文件失败：" + ex.Message;
                    r.ExitCode = -15;
                    return r;
                }

                // 2) 写脚本
                string ws, tile;
                switch (style)
                {
                    case "fit": ws = "6"; tile = "0"; break;
                    case "stretch": ws = "2"; tile = "0"; break;
                    case "tile": ws = "0"; tile = "1"; break;
                    case "center": ws = "0"; tile = "0"; break;
                    default: ws = "10"; tile = "0"; break; // fill（铺满、比例不变）
                }

                string inner =
                    "$ErrorActionPreference='Stop'\r\n" +
                    "$done='" + dir + "\\" + doneName + "'\r\n" +
                    "$img='" + dir + "\\" + imgName + "'\r\n" +
                    "$bmp='" + dir + "\\" + bmpName + "'\r\n" +
                    "try{\r\n" +
                    "if(-not (Test-Path $img)){ throw ('壁纸文件不存在：' + $img) }\r\n" +
                    "Set-ItemProperty -Path 'HKCU:\\Control Panel\\Desktop' -Name WallpaperStyle -Value '" + ws + "' -Type String\r\n" +
                    "Set-ItemProperty -Path 'HKCU:\\Control Panel\\Desktop' -Name TileWallpaper -Value '" + tile + "' -Type String\r\n" +
                    // PNG / GIF / 部分 JPG 直接喂给 SystemParametersInfo 会失败（表现为壁纸变黑），
                    // 统一用 GDI+ 转成 BMP 再设，BMP 是桌面壁纸支持最稳的格式
                    "Add-Type -AssemblyName System.Drawing\r\n" +
                    "$im=[System.Drawing.Image]::FromFile($img)\r\n" +
                    "$im.Save($bmp, [System.Drawing.Imaging.ImageFormat]::Bmp)\r\n" +
                    "$im.Dispose()\r\n" +
                    "$def=@\"\r\n" +
                    "using System;\r\n" +
                    "using System.Runtime.InteropServices;\r\n" +
                    "public static class UwfWp {\r\n" +
                    "  [DllImport(\"user32.dll\", CharSet=CharSet.Auto)]\r\n" +
                    "  public static extern bool SystemParametersInfo(int a, int b, string c, int d);\r\n" +
                    "}\r\n" +
                    "\"@\r\n" +
                    "Add-Type -TypeDefinition $def\r\n" +
                    "$ok=[UwfWp]::SystemParametersInfo(20, 0, $bmp, 3)\r\n" +
                    "if(-not $ok){ throw 'SystemParametersInfo 设置失败：系统拒绝了这张图（转 BMP 后仍失败，多半是用户会话状态异常）' }\r\n" +
                    "Set-Content -Path $done -Value 'OK'\r\n" +
                    "}catch{\r\n" +
                    "Set-Content -Path $done -Value ('ERR: ' + $_.Exception.Message)\r\n" +
                    "}\r\n" +
                    "exit 0\r\n";

                string outerPs =
                    "$ErrorActionPreference='Continue'\r\n" +
                    // 先清掉上次可能残留的结果标记，避免还没跑完就误读旧结果
                    "Remove-Item '" + dir + "\\" + doneName + "' -ErrorAction SilentlyContinue\r\n" +
                    "$u=(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).UserName\r\n" +
                    "if(-not $u){ Set-Content -Path '" + dir + "\\" + doneName + "' -Value 'ERR: 目标机当前没有用户登录桌面，壁纸只能设给已登录的桌面'; exit 3 }\r\n" +
                    "$n='UWFt-wall_" + id + "'\r\n" +
                    "$a=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -File \"" + dir + "\\" + innerName + "\"'\r\n" +
                    "$p=New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest\r\n" +
                    "try{\r\n" +
                    "Register-ScheduledTask -TaskName $n -Action $a -Principal $p -Force | Out-Null\r\n" +
                    "Start-ScheduledTask -TaskName $n\r\n" +
                    "$deadline=(Get-Date).AddSeconds(90)\r\n" +
                    "while((Get-Date) -lt $deadline){ if(Test-Path '" + dir + "\\" + doneName + "'){ break }; Start-Sleep -Seconds 1 }\r\n" +
                    "Unregister-ScheduledTask -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue\r\n" +
                    "}catch{ Set-Content -Path '" + dir + "\\" + doneName + "' -Value ('ERR: ' + $_.Exception.Message) }\r\n" +
                    "'TASK-END'\r\n";

                string outer =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + dir + "\\" + outerPsName + "\" > \"" + dir + "\\" + logName + "\" 2>&1\r\n";

                try
                {
                    File.WriteAllText(Path.Combine(root, innerName), inner, new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(root, outerPsName), outerPs, new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(root, runName), outer, ScriptEncoding());
                }
                catch (Exception ex)
                {
                    r.StdErr = "无法写入远程脚本：" + ex.Message;
                    r.ExitCode = -15;
                    return r;
                }

                // 3) 启动外层脚本（WMI，管理员上下文），由它把真正干活的脚本排进计划任务
                string startErr;
                StartRemoteProcess(t, "cmd.exe /c \"" + dir + "\\" + runName + "\"", out startErr);
                if (startErr.Length > 0)
                {
                    r.StdErr = startErr;
                    r.ExitCode = -12;
                    CleanupWallpaper(root, id);
                    return r;
                }

                // 4) 等 done 标记，读回结果
                string doneFile = Path.Combine(root, doneName);
                string logFile = Path.Combine(root, logName);
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                string doneVal = "";
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (cancelled != null && cancelled()) { r.StdErr = "已取消"; r.ExitCode = -1; return r; }
                    if (File.Exists(doneFile))
                    {
                        try { doneVal = File.ReadAllText(doneFile).Trim(); } catch { }
                        if (doneVal.Length > 0) break;
                    }
                    System.Threading.Thread.Sleep(500);
                }

                if (doneVal.Length == 0)
                {
                    string log = "";
                    try { log = File.ReadAllText(logFile).Trim(); } catch { }
                    r.StdErr = "等了 " + (timeoutMs / 1000) + " 秒没等到结果。" +
                               (log.Length > 0 ? "日志：" + log : "目标机上的计划任务可能没跑起来（需要系统支持 PowerShell 计划任务命令）。");
                    r.ExitCode = -13;
                    return r;
                }

                if (doneVal == "OK")
                {
                    r.StdOut = "已设置";
                    r.ExitCode = 0;
                }
                else
                {
                    r.StdErr = doneVal.StartsWith("ERR:") ? doneVal.Substring(4).Trim() : doneVal;
                    r.ExitCode = -1;
                }
                return r;
            }
            finally
            {
                try { CleanupWallpaper(@"\\" + t.Host + @"\C$\Users\Public\UWFtool\wallpaper", id); } catch { }
                DisconnectShare(t);
            }
        }

        private static void CleanupWallpaper(string root, string id)
        {
            foreach (string f in new string[]
            {
                "wall_" + id + ".ps1", "wall_" + id + ".outer.ps1", "wall_" + id + ".cmd",
                "wall_" + id + ".done", "wall_" + id + ".log"
            })
            {
                try { File.Delete(Path.Combine(root, f)); } catch { }
            }
            // 注意：uwf_wallpaper_set.bmp 不能删——注册表 Wallpaper 指向它，
            // SPI 只写注册表路径不复制文件；删了之后重启桌面就变黑。
            // BMP 与源图都是固定名，每次换壁纸覆盖，不会堆积。
        }

        // ---------------------------------------------------------------- 老师提醒（弹窗+图片）

        /// <summary>
        /// 在学生机已登录用户桌面弹「老师提醒你」消息框：可带图片。
        /// 文本与图片先推到 C:\Users\Public\UWFtool\msg，再用计划任务（Interactive 令牌）在用户会话里
        /// 起一个 powershell 弹 Windows Forms 消息框（非阻塞，老师继续做别的事不挡学生）。
        /// 学生点「知道了」即关，不往学生机留任何脚本。
        /// </summary>
        public static UwfResult ShowTeacherMsg(RemoteTarget t, string title, string text, string localImage, int timeoutMs, Func<bool> cancelled)
        {
            UwfResult r = new UwfResult();
            r.Command = "老师提醒 " + Wui.Short(title, 40);

            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string dir = @"C:\Users\Public\UWFtool\msg";
            string imgName = "uwf_msg" + (Path.GetExtension(localImage ?? "") ?? "").ToLowerInvariant();
            if (imgName.Length < 10) imgName = "uwf_msg.png";
            string innerName = "msg_" + id + ".ps1";          // 计划任务里跑：真正弹窗（用户会话）
            string outerPsName = "msg_" + id + ".outer.ps1";  // WMI 里跑：注册计划任务并等完成标记
            string runName = "msg_" + id + ".cmd";
            string doneName = "msg_" + id + ".done";
            string logName = "msg_" + id + ".log";

            string auth = ConnectShare(t);
            if (auth.Length > 0) { r.StdErr = auth; r.ExitCode = -14; return r; }
            try
            {
                string root = @"\\" + t.Host + @"\C$\Users\Public\UWFtool\msg";
                try { Directory.CreateDirectory(root); }
                catch (Exception ex) { r.StdErr = "无法访问 \\\\" + t.Host + "\\C$（" + ex.Message + "）。"; r.ExitCode = -14; return r; }

                // 1) 推图片（可选）
                bool hasImg = !string.IsNullOrEmpty(localImage) && File.Exists(localImage);
                if (hasImg)
                {
                    try { CopyFileWithProgress(localImage, Path.Combine(root, imgName), null); }
                    catch (Exception ex)
                    {
                        r.StdErr = "分发提醒图片失败：" + ex.Message;
                        r.ExitCode = -15;
                        return r;
                    }
                }

                // 2) 写脚本：用 PowerShell 弹 System.Windows.Forms 消息框（带图片 + 标题，非阻塞）
                string titleEsc = (title ?? "").Replace("'", "''");
                string textEsc = (text ?? "").Replace("'", "''");
                string inner =
                    "$ErrorActionPreference='Continue'\r\n" +
                    "$done='" + dir + "\\" + doneName + "'\r\n" +
                    "Remove-Item $done -ErrorAction SilentlyContinue\r\n" +
                    "Add-Type -AssemblyName System.Windows.Forms\r\n" +
                    "Add-Type -AssemblyName System.Drawing\r\n" +
                    "$f=New-Object System.Windows.Forms.Form\r\n" +
                    "$f.Text='" + titleEsc + "'\r\n" +
                    "$f.StartPosition='CenterScreen'\r\n" +
                    "$f.TopMost=$true\r\n" +
                    "$f.FormBorderStyle='FixedDialog'\r\n" +
                    "$f.MaximizeBox=$false\r\n" +
                    "$f.MinimizeBox=$false\r\n" +
                    "$f.ShowInTaskbar=$false\r\n" +
                    "$f.Width=460\r\n" +
                    "$lab=New-Object System.Windows.Forms.Label\r\n" +
                    "$lab.AutoSize=$false\r\n" +
                    "$lab.Dock='Top'\r\n" +
                    "$lab.TextAlign='MiddleLeft'\r\n" +
                    "$lab.Padding=New-Object System.Windows.Forms.Padding(24,20,24,12)\r\n" +
                    "$lab.Font=New-Object System.Drawing.Font('Microsoft YaHei UI',12)\r\n" +
                    "$lab.Text='" + titleEsc + "'\r\n" +
                    "$f.Controls.Add($lab)\r\n";
                if (hasImg)
                {
                    inner +=
                        "$pb=New-Object System.Windows.Forms.PictureBox\r\n" +
                        "$pb.SizeMode='Zoom'\r\n" +
                        "$pb.Dock='Fill'\r\n" +
                        "$img='" + dir + "\\" + imgName + "'\r\n" +
                        "if(Test-Path $img){ try{ $pb.Image=[System.Drawing.Image]::FromFile($img) }catch{ } }\r\n" +
                        "$f.Controls.Add($pb)\r\n";
                }
                inner +=
                    "$msg=New-Object System.Windows.Forms.Label\r\n" +
                    "$msg.AutoSize=$false\r\n" +
                    "$msg.Dock='Bottom'\r\n" +
                    "$msg.TextAlign='MiddleLeft'\r\n" +
                    "$msg.Padding=New-Object System.Windows.Forms.Padding(24,12,24,8)\r\n" +
                    "$msg.Font=New-Object System.Drawing.Font('Microsoft YaHei UI',11)\r\n" +
                    "$msg.Text='" + textEsc + "'\r\n" +
                    "$f.Controls.Add($msg)\r\n" +
                    "$ok=New-Object System.Windows.Forms.Button\r\n" +
                    "$ok.Text='知道了'\r\n" +
                    "$ok.Width=96\r\n" +
                    "$ok.Height=32\r\n" +
                    "$ok.DialogResult='OK'\r\n" +
                    "$f.AcceptButton=$ok\r\n" +
                    "$f.CancelButton=$ok\r\n" +
                    "$ok.Add_Click({ $f.Close() })\r\n" +
                    "$f.Controls.Add($ok)\r\n" +
                    // 布局：标题上、图片中（若有）、文本下、按钮右下
                    "$ok.Anchor='Bottom|Right'\r\n" +
                    "$ok.Location=New-Object System.Drawing.Point(($f.ClientSize.Width-$ok.Width-24),($f.ClientSize.Height-$ok.Height-16))\r\n" +
                    "$f.Shown += { Set-Content -Path $done -Value 'OK' }\r\n" +
                    "$f.ShowDialog()\r\n" +
                    "exit 0\r\n";

                string outerPs =
                    "$ErrorActionPreference='Continue'\r\n" +
                    "$u=(Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).UserName\r\n" +
                    "if(-not $u){ Set-Content -Path '" + dir + "\\" + doneName + "' -Value 'ERR: 目标机当前没有用户登录桌面，提醒窗口无法弹出'; exit 3 }\r\n" +
                    "$n='UWFt-msg_" + id + "'\r\n" +
                    "$a=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + dir + "\\" + innerName + "\"'\r\n" +
                    "$p=New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest\r\n" +
                    "try{\r\n" +
                    "Register-ScheduledTask -TaskName $n -Action $a -Principal $p -Force | Out-Null\r\n" +
                    "Start-ScheduledTask -TaskName $n\r\n" +
                    "$deadline=(Get-Date).AddSeconds(15)\r\n" +
                    "while((Get-Date) -lt $deadline){ if(Test-Path '" + dir + "\\" + doneName + "'){ break }; Start-Sleep -Seconds 1 }\r\n" +
                    "Unregister-ScheduledTask -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue\r\n" +
                    "}catch{ Set-Content -Path '" + dir + "\\" + doneName + "' -Value ('ERR: ' + $_.Exception.Message) }\r\n" +
                    "'TASK-END'\r\n";

                string outer =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + dir + "\\" + outerPsName + "\" > \"" + dir + "\\" + logName + "\" 2>&1\r\n";

                try
                {
                    File.WriteAllText(Path.Combine(root, innerName), inner, new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(root, outerPsName), outerPs, new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(root, runName), outer, ScriptEncoding());
                }
                catch (Exception ex)
                {
                    r.StdErr = "无法写入远程脚本：" + ex.Message;
                    r.ExitCode = -15;
                    return r;
                }

                // 3) 启动外层脚本（WMI，管理员上下文），由它把真正弹窗的脚本排进计划任务
                string startErr;
                StartRemoteProcess(t, "cmd.exe /c \"" + dir + "\\" + runName + "\"", out startErr);
                if (startErr.Length > 0)
                {
                    r.StdErr = startErr;
                    r.ExitCode = -12;
                    CleanupMsg(root, id);
                    return r;
                }

                // 4) 等 done 标记（窗口已弹出），读回结果
                string doneFile = Path.Combine(root, doneName);
                string logFile = Path.Combine(root, logName);
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                string doneVal = "";
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (cancelled != null && cancelled()) { r.StdErr = "已取消"; r.ExitCode = -1; return r; }
                    if (File.Exists(doneFile))
                    {
                        try { doneVal = File.ReadAllText(doneFile).Trim(); } catch { }
                        if (doneVal.Length > 0) break;
                    }
                    System.Threading.Thread.Sleep(500);
                }

                if (doneVal.Length == 0)
                {
                    string log = "";
                    try { log = File.ReadAllText(logFile).Trim(); } catch { }
                    r.StdErr = "等了 " + (timeoutMs / 1000) + " 秒没等到提醒窗口弹出。" +
                               (log.Length > 0 ? "日志：" + log : "目标机上的计划任务可能没跑起来（需要系统支持 PowerShell 计划任务命令）。");
                    r.ExitCode = -13;
                    return r;
                }

                if (doneVal == "OK")
                {
                    r.StdOut = "已弹出提醒";
                    r.ExitCode = 0;
                }
                else
                {
                    r.StdErr = doneVal.StartsWith("ERR:") ? doneVal.Substring(4).Trim() : doneVal;
                    r.ExitCode = -1;
                }
                return r;
            }
            finally
            {
                try { CleanupMsg(@"\\" + t.Host + @"\C$\Users\Public\UWFtool\msg", id); } catch { }
                DisconnectShare(t);
            }
        }

        private static void CleanupMsg(string root, string id)
        {
            foreach (string f in new string[]
            {
                "msg_" + id + ".ps1", "msg_" + id + ".outer.ps1", "msg_" + id + ".cmd",
                "msg_" + id + ".done", "msg_" + id + ".log"
            })
            {
                try { File.Delete(Path.Combine(root, f)); } catch { }
            }
            // 图片用固定名，下次覆盖；弹窗脚本不留，但图片保留避免残留
        }

        // ---------------------------------------------------------------- static ip

        /// <summary>
        /// 把「改静态IP」脚本写到学生机 C:\Users\Public\UWFtool\ip 并启动。
        /// 脚本自动找活动网卡改 IP / 掩码 / 网关 / DNS，排队恢复 UWF 保护后自动重启，跑完删除自身；
        /// 一旦 IP 改掉连接就断，结果无法回传——成功与否只能等新 IP 上线来确认。
        /// </summary>
        public static UwfResult SetStaticIp(RemoteTarget t, string ip, int prefixLen, string gateway, string dns)
        {
            UwfResult r = new UwfResult();
            r.Command = "改静态IP " + ip;
            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string dir = @"C:\Users\Public\UWFtool\ip";
            string psName = "ip_" + id + ".ps1";
            string runName = "ip_" + id + ".cmd";

            string auth = ConnectShare(t);
            if (auth.Length > 0) { r.StdErr = auth; r.ExitCode = -14; return r; }
            try
            {
                string root = @"\\" + t.Host + @"\C$\Users\Public\UWFtool\ip";
                try { Directory.CreateDirectory(root); }
                catch (Exception ex) { r.StdErr = "无法访问 \\\\" + t.Host + "\\C$（" + ex.Message + "）。"; r.ExitCode = -14; return r; }

                // ps1（UTF-8 BOM）：找活动网卡 → 改 IP（先停 DHCP、清旧地址路由）→ 排队恢复 UWF 保护
                // 失败时不重启、不恢复保护也不动 IP：机器留在旧地址，老师能连上来查 ip_change.log
                string ps =
                    "$ErrorActionPreference='Stop'\r\n" +
                    "$dir='" + dir + "'\r\n" +
                    "$log=Join-Path $dir 'ip_change.log'\r\n" +
                    "function W([string]$m){ Add-Content -Path $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss')+' '+$m) }\r\n" +
                    "try{\r\n" +
                    "W('--- start: set ip " + ip + "/" + prefixLen + " ---')\r\n" +
                    "$ad=Get-NetAdapter | Where-Object {$_.Status -eq 'Up'} | Sort-Object ifIndex | Select-Object -First 1\r\n" +
                    "if(-not $ad){ throw '没有找到活动网卡（Status=Up）' }\r\n" +
                    "$if=$ad.ifIndex\r\n" +
                    "W('adapter: '+$ad.Name+' (ifIndex '+$if+')')\r\n" +
                    "Set-NetIPInterface -InterfaceIndex $if -Dhcp Disabled -ErrorAction SilentlyContinue\r\n" +
                    "Remove-NetIPAddress -InterfaceIndex $if -Confirm:$false -ErrorAction SilentlyContinue\r\n" +
                    "Remove-NetRoute -InterfaceIndex $if -Confirm:$false -ErrorAction SilentlyContinue\r\n" +
                    (gateway.Length > 0
                        ? "New-NetIPAddress -InterfaceIndex $if -IPAddress '" + ip + "' -PrefixLength " + prefixLen + " -DefaultGateway '" + gateway + "' -ErrorAction Stop | Out-Null\r\n"
                        : "New-NetIPAddress -InterfaceIndex $if -IPAddress '" + ip + "' -PrefixLength " + prefixLen + " -ErrorAction Stop | Out-Null\r\n") +
                    (dns.Length > 0
                        ? "Set-DnsClientServerAddress -InterfaceIndex $if -ServerAddresses ('" + dns + "'.Split(',')) -ErrorAction Stop\r\n"
                        : "") +
                    "W('ip set ok')\r\n" +
                    "}catch{\r\n" +
                    "try{ W('ERROR: '+$_.Exception.Message) }catch{}\r\n" +
                    "& \"$env:SystemRoot\\System32\\uwfmgr.exe\" filter enable 2>$null | Out-Null\r\n" +
                    "W('failed: no reboot, filter enable queued')\r\n" +
                    "exit 1\r\n" +
                    "}\r\n" +
                    "& \"$env:SystemRoot\\System32\\uwfmgr.exe\" filter enable 2>$null | Out-Null\r\n" +
                    "W('filter enable queued, reboot in 3s')\r\n" +
                    "exit 0\r\n";

                // cmd（GBK）：跑 ps1 → 成功才删脚本并重启；失败只删脚本（机器留在旧地址便于排查）
                string run =
                    "@echo off\r\n" +
                    "chcp 936 >nul 2>&1\r\n" +
                    "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + dir + "\\" + psName + "\" > \"" + dir + "\\" + psName + ".log\" 2>&1\r\n" +
                    "if errorlevel 1 goto fail\r\n" +
                    "shutdown.exe /r /t 3 /f /c \"UWFtool: IP changed, rebooting\"\r\n" +
                    "del /q \"" + dir + "\\" + psName + "\" \"" + dir + "\\" + psName + ".log\" >nul 2>&1\r\n" +
                    "del /q \"%~f0\" >nul 2>&1\r\n" +
                    "goto :eof\r\n" +
                    ":fail\r\n" +
                    "del /q \"" + dir + "\\" + psName + "\" \"" + dir + "\\" + psName + ".log\" >nul 2>&1\r\n" +
                    "del /q \"%~f0\" >nul 2>&1\r\n";

                try
                {
                    File.WriteAllText(Path.Combine(root, psName), ps, new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(root, runName), run, ScriptEncoding());
                }
                catch (Exception ex)
                {
                    r.StdErr = "无法写入远程脚本：" + ex.Message;
                    r.ExitCode = -15;
                    return r;
                }

                string err;
                uint pid;
                bool started = StartProcess(t, "cmd.exe /c \"" + dir + "\\" + runName + "\"", out err, out pid);
                if (!started)
                {
                    r.StdErr = err.Length > 0 ? err : "改IP脚本启动失败。";
                    r.ExitCode = -12;
                    try { File.Delete(Path.Combine(root, psName)); } catch { }
                    try { File.Delete(Path.Combine(root, runName)); } catch { }
                    return r;
                }
                r.StdOut = "已启动（脚本会自动改IP、恢复保护并重启）";
                r.ExitCode = 0;
                return r;
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        // ---------------------------------------------------------------- actions
        /// <summary>verb: enable / disable / restart / shutdown</summary>
        public static UwfResult Action(RemoteTarget t, string verb, RemoteState st)
        {
            string method;
            string className = "UWF_Filter";
            switch (verb)
            {
                case "enable": method = "Enable"; break;
                case "disable": method = "Disable"; break;
                case "restart": method = "RestartSystem"; break;
                case "shutdown": method = "ShutdownSystem"; break;
                case "servicing-enable": method = "Enable"; className = "UWF_Servicing"; break;
                case "servicing-disable": method = "Disable"; className = "UWF_Servicing"; break;
                default: throw new ArgumentException("unknown verb " + verb);
            }

            if (st != null && st.Ok && st.Transport == RemoteTransport.Wmi)
            {
                try
                {
                    UwfResult wr = WmiCall(t, "SELECT * FROM " + className, method);
                    if (wr.Ok) return wr;
                }
                catch
                {
                }
            }

            bool powerOff = verb == "restart" || verb == "shutdown";
            string command = verb == "servicing-enable" ? "uwfmgr.exe servicing enable" :
                             verb == "servicing-disable" ? "uwfmgr.exe servicing disable" :
                             "uwfmgr.exe filter " + verb;
            UwfResult r = Exec(t, command, powerOff ? 30000 : 90000);
            if (powerOff && r.TimedOut)
            {
                // 目标机往往在把结果写回之前就已重启/关机：命令已启动却等不到 done 文件，
                // 这种超时视为已提交，否则批量重启会被大面积误标为失败。
                r.TimedOut = false;
                r.ExitCode = 0;
                r.StdOut = "已提交（目标机未及返回结果，视为" + (verb == "restart" ? "重启" : "关机") + "已开始）";
            }
            return r;
        }

        private static UwfResult WmiCall(RemoteTarget t, string query, string method)
        {
            UwfResult r = new UwfResult();
            r.Command = "WMI " + method;
            ManagementScope scope = BuildScope(t, UwfNs, 10);
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query)))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        object ret = mo.InvokeMethod(method, null);
                        uint code = 0;
                        try { code = Convert.ToUInt32(ret); } catch { }
                        r.ExitCode = (int)code;
                        r.StdOut = code == 0 ? "已提交" : "返回码 " + code;
                        return r;
                    }
                }
            }
            r.ExitCode = -1;
            r.StdErr = "目标机上没有找到对应的 UWF 对象。";
            return r;
        }

        // ---------------------------------------------------------------- installed apps / uninstall

        public class RemoteAppInfo
        {
            public string Name = "";
            public string Version = "";
            public string Publisher = "";
            public string UninstallString = "";
            public string QuietUninstallString = "";
            public bool WindowsInstaller;
            /// <summary>注册表 DisplayIcon：多数安装包写的是主程序 exe（可能带 ,0 图标序号尾巴），
            /// 创建快捷方式时用它当目标路径。</summary>
            public string Icon = "";
        }

        /// <summary>
        /// 扫目标机上的已安装程序：读卸载注册表（HKLM/HKCU × 64/32 位）。
        /// 不用 Win32_Product——它每次查询都会触发 MSI 修复校验，又慢又可能弹修复。
        /// </summary>
        public static List<RemoteAppInfo> ScanInstalledApps(RemoteTarget t, int timeoutMs, out string error)
        {
            error = "";
            List<RemoteAppInfo> list = new List<RemoteAppInfo>();
            UwfResult r = Exec(t, EncodedPowerShell(BuildScanAppsScript()), timeoutMs);
            if (r.TimedOut)
            {
                error = "扫描超时（" + (timeoutMs / 1000) + " 秒）。";
                return list;
            }
            if (r.ExitCode != 0 && r.All.Trim().Length == 0)
            {
                error = Wui.Short(r.All.Length > 0 ? r.All : "执行扫描脚本失败", 200);
                return list;
            }

            // 同名条目会重复（64/32 位注册表各一份）：合并，优先保留带卸载命令的那条
            Dictionary<string, RemoteAppInfo> byName = new Dictionary<string, RemoteAppInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in r.All.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("APP|")) continue;
                RemoteAppInfo a = ParseAppLine(line.Substring(4));
                if (a == null || a.Name.Length == 0) continue;

                RemoteAppInfo prev;
                if (byName.TryGetValue(a.Name, out prev))
                {
                    if (prev.UninstallString.Length == 0 && a.UninstallString.Length > 0) byName[a.Name] = a;
                }
                else byName[a.Name] = a;
            }
            list.AddRange(byName.Values);
            list.Sort(delegate(RemoteAppInfo x, RemoteAppInfo y) { return string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase); });
            return list;
        }

        private static string BuildScanAppsScript()
        {
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            ps.AppendLine("$ks='HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*',");
            ps.AppendLine("'HKLM:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*',");
            ps.AppendLine("'HKCU:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*',");
            ps.AppendLine("'HKCU:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*'");
            ps.AppendLine("Get-ItemProperty $ks | ForEach-Object {");
            ps.AppendLine("  $n=$_.DisplayName; if($n -and $_.SystemComponent -ne 1){");
            ps.AppendLine("    $u=[string]$_.UninstallString; $q=[string]$_.QuietUninstallString;");
            ps.AppendLine("    $v=[string]$_.DisplayVersion; $p=[string]$_.Publisher; $i=[string]$_.DisplayIcon;");
            ps.AppendLine("    $f=0; if($_.WindowsInstaller -eq 1){$f=2};");
            ps.AppendLine("    ('APP|'+($n -replace '\\|','/')+'|'+($v -replace '\\|','/')+'|'+($p -replace '\\|','/')+'|'+($u -replace '\\|','/')+'|'+($q -replace '\\|','/')+'|'+$f+'|'+($i -replace '\\|','/'))");
            ps.AppendLine("  } }");
            return ps.ToString();
        }

        private static RemoteAppInfo ParseAppLine(string body)
        {
            string[] parts = body.Split('|');
            if (parts.Length < 6) return null;
            RemoteAppInfo a = new RemoteAppInfo();
            a.Name = parts[0].Trim();
            a.Version = parts[1].Trim();
            a.Publisher = parts[2].Trim();
            a.UninstallString = parts[3].Trim();
            a.QuietUninstallString = parts[4].Trim();
            int flags;
            int.TryParse(parts[5].Trim(), out flags);
            a.WindowsInstaller = (flags & 2) != 0;
            if (parts.Length >= 7) a.Icon = parts[6].Trim();
            return a;
        }

        /// <summary>开始菜单快捷方式扫描结果：一个 .lnk 对应一条。</summary>
        public class RemoteLinkInfo
        {
            public string Name = "";       // 显示名：.lnk 文件名（不带扩展名），如 "IDLE (Python 3.6 64-bit)"
            public string LinkPath = "";   // .lnk 完整路径（诊断用）
            public string TargetPath = ""; // 解析出的目标 exe
            public string Args = "";       // 快捷方式自带的启动参数
            public string WorkDir = "";    // 快捷方式自带的起始位置
        }

        /// <summary>
        /// 扫目标机开始菜单里的全部程序快捷方式（公共 + 当前用户两处），用 WScript.Shell 解析出目标 exe。
        /// 装一个 Python，除了主程序，IDLE / 命令行这类子工具也能列出来——注册表卸载表里没有它们。
        /// </summary>
        public static List<RemoteLinkInfo> ScanStartMenuLinks(RemoteTarget t, int timeoutMs, out string error)
        {
            error = "";
            List<RemoteLinkInfo> list = new List<RemoteLinkInfo>();
            UwfResult r = Exec(t, EncodedPowerShell(BuildScanLinksScript()), timeoutMs);
            if (r.TimedOut)
            {
                error = "扫描超时（" + (timeoutMs / 1000) + " 秒）。";
                return list;
            }
            if (r.ExitCode != 0 && r.All.Trim().Length == 0)
            {
                error = Wui.Short(r.All.Length > 0 ? r.All : "执行扫描脚本失败", 200);
                return list;
            }

            // 公共开始菜单和用户开始菜单常有同一份 .lnk：同名去重，保留第一条
            Dictionary<string, RemoteLinkInfo> byName = new Dictionary<string, RemoteLinkInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in r.All.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("LNKERR|")) { error = line.Substring(7).Trim(); continue; }
                if (!line.StartsWith("LNK|")) continue;
                string[] parts = line.Substring(4).Split('|');
                // 脚本格式 LNK|名称|lnk路径|目标|参数|工作目录 → 去掉前缀后是 5 段（工作目录可为空）
                // 之前误写成 < 6：所有开始菜单条目全被丢弃，IDLE 这类子工具从来没进过列表
                if (parts.Length < 5) continue;
                RemoteLinkInfo l = new RemoteLinkInfo();
                l.Name = parts[0].Trim();
                l.LinkPath = parts[1].Trim();
                l.TargetPath = parts[2].Trim();
                l.Args = parts[3].Trim();
                l.WorkDir = parts[4].Trim();
                if (l.Name.Length == 0 || l.TargetPath.Length == 0) continue;
                if (!byName.ContainsKey(l.Name)) byName[l.Name] = l;
            }
            // 脚本一行结果都没回（连计数行都没有）：多半是脚本没跑起来或被截断，明确报出来，
            // 不能静默返回空列表——那会让「扫不到 IDLE 这类子工具」变成无头案
            if (byName.Count == 0 && error.Length == 0 && !r.All.Contains("LNKEND|"))
            {
                error = Wui.Short(r.All.Length > 0 ? r.All : "扫描脚本没有返回任何结果", 200);
            }
            list.AddRange(byName.Values);
            list.Sort(delegate(RemoteLinkInfo x, RemoteLinkInfo y) { return string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase); });
            return list;
        }

        private static string BuildScanLinksScript()
        {
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference='SilentlyContinue'");
            ps.AppendLine("$sh=$null");
            ps.AppendLine("try{ $sh=New-Object -ComObject WScript.Shell }catch{ }");
            ps.AppendLine("if(-not $sh){ 'LNKERR|WScript.Shell COM 创建失败（目标机 PowerShell/COM 组件异常）'; exit }");
            ps.AppendLine("$dirs=@(\"$env:ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\",");
            ps.AppendLine("\"$env:APPDATA\\Microsoft\\Windows\\Start Menu\\Programs\",");
            // 远程执行多在 SYSTEM 上下文，$env:APPDATA 指向的是系统配置文件而不是登录学生的——
            // 枚举所有用户资料的开始菜单，才能扫到按用户安装的软件（如 Python 的 IDLE）
            ps.AppendLine("\"C:\\Users\\*\\AppData\\Roaming\\Microsoft\\Windows\\Start Menu\\Programs\")");
            ps.AppendLine("$n=0");
            ps.AppendLine("Get-ChildItem -Path $dirs -Filter '*.lnk' -Recurse | ForEach-Object {");
            ps.AppendLine("  $l=$sh.CreateShortcut($_.FullName); $t=[string]$l.TargetPath;");
            ps.AppendLine("  if($t -and $t.ToLower().EndsWith('.exe') -and (Test-Path $t)){");
            ps.AppendLine("    ('LNK|'+($_.BaseName -replace '\\|','/')+'|'+($_.FullName -replace '\\|','/')+'|'+($t -replace '\\|','/')+'|'+([string]$l.Arguments -replace '\\|','/')+'|'+([string]$l.WorkingDirectory -replace '\\|','/'));");
            ps.AppendLine("    $n++");
            ps.AppendLine("  } }");
            ps.AppendLine("'LNKEND|'+$n");
            return ps.ToString();
        }

        /// <summary>
        /// 按程序条目拼远程卸载命令行：有 QuietUninstallString 直接用；MSI 转成 msiexec /x {GUID} /quiet；
        /// Inno（unins000.exe）补 /VERYSILENT。识别不出就原样跑 UninstallString，老师可在附加参数里补 /S 等。
        /// </summary>
        public static string BuildUninstallCommand(RemoteAppInfo app, bool silent, string extraArgs)
        {
            string q = (app.QuietUninstallString ?? "").Trim();
            string u = (app.UninstallString ?? "").Trim();
            string extra = (extraArgs ?? "").Trim();
            string cmd;

            if (app.WindowsInstaller || Regex.IsMatch(u, @"msiexec(\.exe)?\s", RegexOptions.IgnoreCase))
            {
                Match m = Regex.Match(u, @"\{[0-9A-Fa-f\-]{36}\}");
                if (m.Success) cmd = "msiexec.exe /x " + m.Value + (silent ? " /quiet /norestart" : "");
                else if (q.Length > 0 && silent) cmd = q;
                else cmd = u.Length > 0 ? u : q;
            }
            else if (silent && q.Length > 0)
            {
                cmd = q;
            }
            else if (silent && Regex.IsMatch(u, @"unins\d{3,}\.exe", RegexOptions.IgnoreCase))
            {
                cmd = u + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            }
            else
            {
                cmd = u.Length > 0 ? u : q;
            }

            if (extra.Length > 0) cmd = cmd.Length > 0 ? cmd + " " + extra : extra;
            return cmd;
        }

        public static UwfResult AddFileExclusion(RemoteTarget t, string path)
        {
            return Exec(t, "uwfmgr.exe file add-exclusion \"" + CmdText(path) + "\"", 90000);
        }

        public static UwfResult RemoveFileExclusion(RemoteTarget t, string path)
        {
            return Exec(t, "uwfmgr.exe file remove-exclusion \"" + CmdText(path) + "\"", 90000);
        }

        public static UwfResult AddRegExclusion(RemoteTarget t, string key)
        {
            return Exec(t, "uwfmgr.exe registry add-exclusion \"" + CmdText(key) + "\"", 90000);
        }

        public static UwfResult RemoveRegExclusion(RemoteTarget t, string key)
        {
            return Exec(t, "uwfmgr.exe registry remove-exclusion \"" + CmdText(key) + "\"", 90000);
        }

        // ---------------------------------------------------------------- files / details

        /// <summary>把本地安装包推到目标机默认目录（C:\Windows\Temp\UWFTeacher\deploy），返回目标机上的完整路径。</summary>
        public static string PushFile(RemoteTarget t, string localFile, out string error)
        {
            return PushFileTo(t, localFile, @"C:\Windows\Temp\UWFTeacher\deploy", out error);
        }

        /// <summary>把本地文件复制到目标机 remoteDir（C:\... 形式），返回目标机上的完整路径。</summary>
        public static string PushFileTo(RemoteTarget t, string localFile, string remoteDir, out string error)
        {
            return PushFileTo(t, localFile, remoteDir, out error, null);
        }

        /// <summary>
        /// 同上，但边复制边回报字节进度。
        /// 几百 MB 的安装包走 SMB 要几分钟，没有进度看起来就像卡死（老师端只剩一个 0 / 1 台）。
        /// </summary>
        public static string PushFileTo(RemoteTarget t, string localFile, string remoteDir, out string error,
                                        Action<long, long> progress)
        {
            error = "";
            string auth = ConnectShare(t);
            if (auth.Length > 0) { error = auth; return null; }
            try
            {
                string name = Path.GetFileName(localFile);
                try
                {
                    string destDir = UncOf(t, remoteDir.TrimEnd('\\'));
                    Directory.CreateDirectory(destDir);
                    string destFile = Path.Combine(destDir, name);
                    CopyFileWithProgress(localFile, destFile, progress);

                    // 复制完核对大小：SMB 中断有时不报错，装到一半的安装包反而更难排查
                    try
                    {
                        long srcLen = new FileInfo(localFile).Length;
                        long dstLen = new FileInfo(destFile).Length;
                        if (srcLen != dstLen)
                        {
                            error = "复制不完整：" + dstLen + " / " + srcLen + " 字节（网络中断？请重试）";
                            return null;
                        }
                    }
                    catch (Exception ex)
                    {
                        error = "复制后无法核对文件大小：" + ex.Message;
                        return null;
                    }
                    return remoteDir.TrimEnd('\\') + "\\" + name;
                }
                catch (Exception ex)
                {
                    error = "分发失败：" + ex.Message;
                    return null;
                }
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        /// <summary>分块复制并回调进度（块 1 MB，最多每 0.8 秒回调一次，避免刷爆 UI 线程）。</summary>
        private static void CopyFileWithProgress(string src, string dst, Action<long, long> progress)
        {
            const int bufSize = 1024 * 1024;
            long total = 0;
            try { total = new FileInfo(src).Length; } catch { }

            using (FileStream input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufSize, FileOptions.SequentialScan))
            using (FileStream output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None, bufSize))
            {
                byte[] buffer = new byte[bufSize];
                long done = 0;
                DateTime last = DateTime.MinValue;
                DateTime lastMove = DateTime.Now;
                int lastPct = -1;
                while (true)
                {
                    // 目标机中途掉线时 SMB 写会一直挂着：3 分钟没有任何进展就当作失败，别让界面永远卡在 0%
                    if ((DateTime.Now - lastMove).TotalSeconds > 180)
                        throw new IOException("复制超过 3 分钟没有任何进展（学生机可能掉线、磁盘已满或被关机）");

                    int read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    output.Write(buffer, 0, read);
                    done += read;
                    lastMove = DateTime.Now;

                    int pct = total > 0 ? (int)(done * 100 / total) : -1;
                    if (progress != null && (pct != lastPct || (DateTime.Now - last).TotalMilliseconds >= 800))
                    {
                        last = DateTime.Now;
                        lastPct = pct;
                        try { progress(done, total); } catch { }
                    }
                }
                output.Flush();
                if (progress != null) { try { progress(done, total > 0 ? total : done); } catch { } }
            }
        }

        /// <summary>把本地目录（含全部子目录与文件）递归复制到目标机 remoteParent 下的同名目录，返回目标机上的完整路径。</summary>
        public static string PushDirectory(RemoteTarget t, string localDir, string remoteParent, out string error)
        {
            return PushDirectory(t, localDir, remoteParent, out error, null);
        }

        /// <summary>同上，但边复制边回报“已复制多少个文件 / 多少字节”——大目录复制几分钟没动静就像卡死。</summary>
        public static string PushDirectory(RemoteTarget t, string localDir, string remoteParent, out string error,
                                           Action<int, long> progress)
        {
            error = "";
            string auth = ConnectShare(t);
            if (auth.Length > 0) { error = auth; return null; }
            try
            {
                string name = new DirectoryInfo(localDir).Name;
                string remoteDir = remoteParent.TrimEnd('\\') + "\\" + name;
                try
                {
                    int[] fileCount = new int[1];
                    long[] byteCount = new long[1];
                    DateTime[] lastBeat = new DateTime[] { DateTime.MinValue };
                    CopyTree(localDir, UncOf(t, remoteDir), delegate
                    {
                        fileCount[0]++;
                        if (progress != null && (DateTime.Now - lastBeat[0]).TotalMilliseconds >= 800)
                        {
                            lastBeat[0] = DateTime.Now;
                            try { progress(fileCount[0], byteCount[0]); } catch { }
                        }
                    }, byteCount);
                    if (progress != null) { try { progress(fileCount[0], byteCount[0]); } catch { } }
                    return remoteDir;
                }
                catch (Exception ex)
                {
                    error = "分发目录失败：" + ex.Message;
                    return null;
                }
            }
            finally
            {
                DisconnectShare(t);
            }
        }

        private static void CopyTree(string src, string dst, Action onFile, long[] byteCount)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                try { byteCount[0] += new FileInfo(f).Length; } catch { }
                if (onFile != null) onFile();
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)), onFile, byteCount);
            }
        }

        /// <summary>目标机本地路径 → 本机可访问的 UNC：C:\Windows\x → \\主机\C$\Windows\x。</summary>
        public static string UncOf(RemoteTarget t, string remotePath)
        {
            if (remotePath != null && remotePath.Length >= 2 && remotePath[1] == ':')
            {
                return @"\\" + t.Host + @"\" + remotePath[0] + "$" + remotePath.Substring(2);
            }
            return remotePath;
        }

        public class RemoteShortcut
        {
            public string LinkPath = "";    // 目标机上的 .lnk 完整路径，如 C:\Users\Public\Desktop\Foo.lnk
            public string TargetPath = "";
            public string Arguments = "";   // 启动参数（如 IDLE：pythonw.exe 后面带的 idle.pyw 路径）
            public string WorkDir = "";
            public string IconPath = "";
            public string Description = "";
        }

        /// <summary>
        /// 在目标机创建快捷方式：在教师机本地用 WScript.Shell 生成 .lnk，
        /// 再经管理共享复制到目标机——不往学生机写脚本、不需要学生端常驻程序。
        /// </summary>
        public static UwfResult CreateShortcut(RemoteTarget t, RemoteShortcut s)
        {
            UwfResult r = new UwfResult();
            r.Command = "创建快捷方式 " + s.LinkPath;
            string tmp = Path.Combine(Path.GetTempPath(), "uwflnk_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".lnk");
            object ws = null;
            object sc = null;
            try
            {
                Type wsType = Type.GetTypeFromProgID("WScript.Shell");
                if (wsType == null) throw new InvalidOperationException("本机缺少 WScript.Shell 组件");
                ws = Activator.CreateInstance(wsType);
                sc = wsType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, ws, new object[] { tmp });
                Type scType = sc.GetType();
                scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { s.TargetPath });
                scType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { s.Arguments ?? "" });
                if (s.WorkDir.Length > 0) scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { s.WorkDir });
                if (s.IconPath.Length > 0) scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { s.IconPath });
                if (s.Description.Length > 0) scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { s.Description });
                scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            }
            catch (Exception ex)
            {
                r.StdErr = "生成快捷方式失败：" + ex.Message;
                r.ExitCode = -15;
                TryDelete(tmp);
                return r;
            }
            finally
            {
                try { if (sc != null && System.Runtime.InteropServices.Marshal.IsComObject(sc)) System.Runtime.InteropServices.Marshal.ReleaseComObject(sc); } catch { }
                try { if (ws != null && System.Runtime.InteropServices.Marshal.IsComObject(ws)) System.Runtime.InteropServices.Marshal.ReleaseComObject(ws); } catch { }
            }

            string auth = ConnectShare(t);
            if (auth.Length > 0)
            {
                r.StdErr = auth;
                r.ExitCode = -14;
                TryDelete(tmp);
                return r;
            }
            try
            {
                string dest = UncOf(t, s.LinkPath);
                string destDir = Path.GetDirectoryName(dest);
                if (destDir != null && destDir.Length > 0) Directory.CreateDirectory(destDir);
                File.Copy(tmp, dest, true);
                r.StdOut = "快捷方式已创建：" + s.LinkPath;
            }
            catch (Exception ex)
            {
                r.StdErr = "复制快捷方式到目标机失败：" + ex.Message;
                r.ExitCode = -16;
            }
            finally
            {
                DisconnectShare(t);
                TryDelete(tmp);
            }
            return r;
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { }
        }

        public static List<string> FetchFileExclusions(RemoteTarget t, RemoteState st)
        {
            List<string> list = new List<string>();
            if (st != null && st.Ok && st.Transport == RemoteTransport.Wmi)
            {
                try
                {
                    ManagementScope scope = BuildScope(t, UwfNs, 10);
                    EachMo(scope, "SELECT * FROM UWF_Volume WHERE CurrentSession=FALSE", delegate(ManagementObject mo)
                    {
                        using (ManagementBaseObject outp = mo.InvokeMethod("GetExclusions", null, null))
                        {
                            list.AddRange(ReadStringArray(outp, "ExcludedFiles", "FileName"));
                        }
                    });
                    if (list.Count > 0) return list;
                }
                catch
                {
                }
            }

            UwfResult r = Exec(t, "uwfmgr.exe file get-exclusions all", 90000);
            foreach (string raw in r.All.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length < 3) continue;
                if (Regex.IsMatch(line, @"^[A-Za-z]:\\") || (line.StartsWith(@"\") && line.Length > 2))
                {
                    if (!list.Contains(line)) list.Add(line);
                }
            }
            return list;
        }

        public static List<string> FetchRegExclusions(RemoteTarget t)
        {
            List<string> list = new List<string>();
            UwfResult r = Exec(t, "uwfmgr.exe registry get-exclusions", 90000);
            foreach (string raw in r.All.Split('\n'))
            {
                string line = raw.Trim();
                if (Regex.IsMatch(line, @"^(HKLM|HKCU|HKEY_LOCAL_MACHINE|HKEY_CURRENT_USER)\\", RegexOptions.IgnoreCase))
                {
                    if (!list.Contains(line)) list.Add(line);
                }
            }
            return list;
        }

        public static List<string> ReadStringArray(ManagementBaseObject result, string arrayProp, string itemProp)
        {
            List<string> list = new List<string>();
            if (result == null) return list;
            object value = null;
            try { value = result[arrayProp]; } catch { }
            Array arr = value as Array;
            if (arr == null) return list;
            foreach (object item in arr)
            {
                ManagementBaseObject mbo = item as ManagementBaseObject;
                if (mbo != null)
                {
                    object v = null;
                    try { v = mbo[itemProp]; } catch { }
                    if (v == null)
                    {
                        foreach (PropertyData pd in mbo.Properties)
                        {
                            if (pd.Value is string) { v = pd.Value; break; }
                        }
                    }
                    if (v != null) list.Add(Convert.ToString(v));
                }
                else if (item != null)
                {
                    list.Add(Convert.ToString(item));
                }
            }
            return list;
        }

        // ---------------------------------------------------------------- discovery probe

        public class ProbeResult
        {
            public string Host = "";
            public string Name = "";
            public bool WmiOk;
            public bool UwfOk;
            public bool NoUwf;
            public bool ReadFailed;
            public bool FilterCurrent;
            public bool FilterNext;
            public long OverlayUsedMb = -1;
            public bool Servicing;
            public bool Protected;
            public string Error = "";
        }

        /// <summary>轻量探测：只走 WMI，不做 SMB 回退，用于扫描网段时快速判断是不是 UWF 机器。</summary>
        public static ProbeResult Probe(RemoteTarget t, int timeoutSeconds)
        {
            ProbeResult p = new ProbeResult();
            p.Host = t.Host;

            ManagementScope baseScope;
            try
            {
                baseScope = BuildScope(t, @"root\cimv2", timeoutSeconds);
                p.WmiOk = true;
            }
            catch (Exception ex)
            {
                p.Error = Wui.Short(ex.Message, 100);
                return p;
            }

            try
            {
                EachMo(baseScope, "SELECT Name FROM Win32_ComputerSystem", delegate(ManagementObject mo)
                {
                    p.Name = Str(mo, "Name");
                });
            }
            catch
            {
            }

            try
            {
                ManagementScope uwf = BuildScope(t, UwfNs, timeoutSeconds);
                bool found = false;
                try
                {
                    EachMo(uwf, "SELECT * FROM UWF_Filter", delegate(ManagementObject mo)
                    {
                        p.FilterCurrent = Bool(mo, "CurrentEnabled");
                        p.FilterNext = Bool(mo, "NextEnabled");
                        found = true;
                    });
                }
                catch (Exception ex)
                {
                    if (IsNoUwfError(ex))
                    {
                        p.NoUwf = true;
                        p.Error = "未安装 UWF 组件";
                        return p;
                    }
                    throw;
                }
                if (!found)
                {
                    p.NoUwf = true;
                    p.Error = "未安装 UWF 组件";
                    return p;
                }
                p.UwfOk = true;
                try
                {
                    EachMo(uwf, "SELECT * FROM UWF_Servicing", delegate(ManagementObject mo)
                    {
                        p.Servicing = Bool(mo, "CurrentEnabled");
                    });
                }
                catch
                {
                }
                try
                {
                    EachMo(uwf, "SELECT * FROM UWF_Overlay", delegate(ManagementObject mo)
                    {
                        p.OverlayUsedMb = Num(mo, "OverlayConsumption");
                    });
                }
                catch
                {
                }
                // 缓存里已有写入 = 当前确实在拦截写入：部分版本的 WMI 把 CurrentEnabled 读成陈旧的 false，
                // 只看它会让刚扫进来的机器全部显示“未开启保护”，总览「保护中」永远是 0。
                if (!p.FilterCurrent && p.FilterNext && p.OverlayUsedMb > 0)
                {
                    p.FilterCurrent = true;
                    p.FilterNext = true;
                }
                p.Protected = p.FilterCurrent && !p.Servicing;
            }
            catch (Exception ex)
            {
                if (IsNoUwfError(ex))
                {
                    p.NoUwf = true;
                    p.Error = "未安装 UWF 组件";
                }
                else
                {
                    p.ReadFailed = true;
                    p.Error = "已连上 WMI，但读不到 UWF（" + Wui.Short(ex.Message, 70) + "）";
                }
            }
            return p;
        }
        // ---------------------------------------------------------------- diagnosis

        public static string Diagnose(RemoteTarget t)
        {
            StringBuilder sb = new StringBuilder();
            bool ping = Ping(t.Host, 1200);
            sb.AppendLine((ping ? "√" : "×") + " 网络可达（ping）：" + (ping ? "通" : "不通（有些机器禁 ping，下面再看端口/共享）"));

            string share = ConnectShare(t);
            bool smb = false;
            try
            {
                smb = Directory.Exists(@"\\" + t.Host + @"\C$\Windows");
            }
            catch
            {
            }
            finally
            {
                DisconnectShare(t);
            }
            sb.AppendLine((smb ? "√" : "×") + " 管理共享 \\\\" + t.Host + "\\C$：" +
                          (smb ? "可访问" : "不可访问" + (share.Length > 0 ? "（" + share + "）" : "（共享未开启 / 防火墙拦截 / 账号不是管理员）")));

            bool wmi = false;
            string wmiError = "";
            try
            {
                BuildScope(t, @"root\cimv2", 8);
                wmi = true;
            }
            catch (Exception ex)
            {
                wmiError = ex.Message;
            }
            sb.AppendLine((wmi ? "√" : "×") + " WMI 连接：" + (wmi ? "正常" : "失败（" + Wui.Short(wmiError, 70) + "）"));

            bool uwf = false;
            bool noUwf = false;
            string uwfError = "";
            if (wmi)
            {
                try
                {
                    ManagementScope uwfScope = BuildScope(t, UwfNs, 8);
                    string fe;
                    if (UwfFilterPresent(uwfScope, out fe)) uwf = true;
                    else if (fe == "没有 UWF 组件") noUwf = true;
                    else uwfError = fe;
                }
                catch (Exception ex)
                {
                    if (IsNoUwfError(ex)) noUwf = true;
                    else uwfError = ex.Message;
                }
            }
            if (uwf) sb.AppendLine("√ 远程 UWF 接口：可用（走 WMI 快通道）");
            else if (noUwf) sb.AppendLine("— 远程 UWF 接口：目标机没有 UWF 组件（不是企业版 / 教育版，或未启用）");
            else sb.AppendLine("— 远程 UWF 接口：不可用（将改用 SMB 通道）" + (uwfError.Length > 0 ? "（" + Wui.Short(uwfError, 70) + "）" : ""));

            RemoteState st = Query(t, 40000);
            sb.AppendLine((st.Ok ? "√" : "×") + " 状态读取：" +
                          (st.Ok ? "成功，通道 " + st.TransportText + (st.UwfPresent ? "" : "，目标机没有 UWF") : "失败（" + Wui.Short(st.Error, 90) + "）"));

            string hint = st.Ok ? "" : st.ErrorHint;
            if (hint.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("建议：" + hint);
            }
            if (!smb && !wmi)
            {
                sb.AppendLine();
                sb.AppendLine("建议：在目标机上以管理员身份执行一次 tools\\启用远程管理.cmd，然后重启目标机。");
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- helpers

        private static object Val(ManagementObject mo, string name)
        {
            try { return mo[name]; }
            catch { return null; }
        }

        private static string Str(ManagementObject mo, string name)
        {
            object v = Val(mo, name);
            return v == null ? "" : Convert.ToString(v).Trim();
        }

        private static bool Bool(ManagementObject mo, string name)
        {
            object v = Val(mo, name);
            if (v == null) return false;
            try { return Convert.ToBoolean(v); } catch { return false; }
        }

        private static long Num(ManagementObject mo, string name)
        {
            object v = Val(mo, name);
            if (v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }
    }
}
