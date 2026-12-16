using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WinButton = System.Windows.Controls.Button;

namespace UwfTeacher
{
    /// <summary>
    /// 搜索学生机窗口（DiscoveryForm 的 WPF 版）：扫描局域网，自动发现开了 UWF 的机器，
    /// 勾选后加入机器清单。扫描分两步：探测在线（ping / 445 / 135 / ARP）→ WMI 确认 UWF。
    /// </summary>
    internal class WDiscoveryWindow : Window
    {
        private class Host
        {
            public string Ip = "";
            public string Name = "";
            public Remote.ProbeResult Probe;
            public bool Selected;
        }

        private class Row
        {
            public Host H;
            public Border Box;          // 行容器（过滤时改 Visibility）
            public CheckBox Sel;
            public TextBlock Name, Uwf, State, Note;
        }

        private readonly Func<string, RemoteTarget> _targetFor;
        private readonly List<Host> _hosts = new List<Host>();
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);

        private TextBox _prefixes;
        private TextBlock _preview;
        private StackPanel _list;
        private TextBlock _status;
        private ProgressBar _bar;
        private WinButton _btnStart, _btnStop, _btnAdd;
        private CheckBox _onlyUwf, _onlyFailed;

        private CancellationTokenSource _cts;
        private bool _running;
        /// <summary>老师是否亲手勾过复选框：只有亲手勾过才按“勾选”加入，否则按“全部在线机器”加入。</summary>
        private bool _userPicked;

        public List<Machine> Result = new List<Machine>();

        public WDiscoveryWindow(Func<string, RemoteTarget> targetFor)
        {
            _targetFor = targetFor;
            Title = "搜索学生机 · 自动发现局域网里的 UWF 机器";

            Grid body;
            Wui.Frame(this, "搜索学生机 · 自动发现 UWF 机器", out body, 900, 640, true, false);

            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 输入区
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 列表
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 进度
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 按钮

            // ---------------- 输入区
            Grid top = new Grid();
            top.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Md, Wui.Space.Xxl, Wui.Space.Xs);
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = Wui.VStack();
            left.Children.Add(Wui.Text("要扫描的范围（每行一个；支持网段 / 区间 / CIDR）", Wui.SizeCap, true, Wui.KTextMut));
            _prefixes = Wui.Input();
            _prefixes.AcceptsReturn = true;
            _prefixes.Height = 72;
            _prefixes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _prefixes.VerticalContentAlignment = VerticalAlignment.Top;
            _prefixes.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            _prefixes.Text = string.Join("\r\n", LocalPrefixes().ToArray());
            _prefixes.TextChanged += delegate { UpdatePreview(); };
            left.Children.Add(_prefixes);
            top.Children.Add(left);

            StackPanel right = Wui.VStack();
            right.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            right.VerticalAlignment = VerticalAlignment.Top;
            _preview = Wui.Wrap(Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut2));
            _preview.MinHeight = 36;
            _preview.LineHeight = 15;
            StackPanel btns = Wui.HStack();
            btns.Margin = new Thickness(0, Wui.Space.Sm, 0, 0);
            _btnStart = Wui.PrimaryButton("开始搜索");
            _btnStart.Padding = new Thickness(18, 7, 18, 8);
            _btnStart.MinWidth = 110;
            _btnStart.Click += delegate { StartScan(); };
            _btnStop = Wui.Button("停止");
            _btnStop.Padding = new Thickness(16, 7, 16, 8);
            _btnStop.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _btnStop.IsEnabled = false;
            _btnStop.Click += delegate { if (_cts != null) _cts.Cancel(); };
            btns.Children.Add(_btnStart);
            btns.Children.Add(_btnStop);
            right.Children.Add(btns);
            right.Children.Add(_preview);
            Grid.SetColumn(right, 1);
            top.Children.Add(right);
            body.Children.Add(top);
            Grid.SetRow(top, 0);

            // 列表头 + 列表
            StackPanel table = Wui.VStack();
            table.Children.Add(GridHead());
            _list = Wui.VStack();
            table.Children.Add(_list);
            Border tableCard = Wui.PanelCard(table);
            ScrollViewer sv = Wui.Scroll(tableCard);
            sv.Margin = new Thickness(Wui.Space.Xxl, 0, Wui.Space.Xxl, 0);
            body.Children.Add(sv);
            Grid.SetRow(sv, 1);   // 列表区吃剩余高度（Star 行）

            // 进度行
            Grid mid = new Grid();
            mid.Margin = new Thickness(Wui.Space.Xxl, Wui.Space.Md, Wui.Space.Xxl, Wui.Space.Xs);
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _bar = new ProgressBar();
            _bar.Style = (Style)Application.Current.Resources["Progress"];
            _bar.Height = 6;
            _bar.Width = 200;
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            _bar.IsIndeterminate = true;
            _bar.Visibility = Visibility.Collapsed;
            _bar.VerticalAlignment = VerticalAlignment.Center;
            mid.Children.Add(_bar);
            _status = Wui.Text("点「开始搜索」，会先探测整个范围，再逐台确认是不是 UWF 机器。", Wui.SizeCap, false, Wui.KTextMut);
            _status.Margin = new Thickness(Wui.Space.Md, 0, 0, 0);
            _status.VerticalAlignment = VerticalAlignment.Center;
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_status, 1);
            mid.Children.Add(_status);
            body.Children.Add(mid);
            Grid.SetRow(mid, 2);

            // 底部按钮
            Grid bottom = new Grid();
            bottom.Margin = new Thickness(Wui.Space.Xxl, 0, Wui.Space.Xxl, Wui.Space.Lg);
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            WinButton all = Wui.Button("全选");
            all.Padding = new Thickness(12, 6, 12, 7);
            all.Click += delegate { SetAll(true); };
            WinButton none = Wui.Button("全不选");
            none.Padding = new Thickness(12, 6, 12, 7);
            none.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            none.Click += delegate { SetAll(false); };
            WinButton uwfOnly = Wui.Button("只选 UWF");
            uwfOnly.Padding = new Thickness(12, 6, 12, 7);
            uwfOnly.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            uwfOnly.Click += delegate { SelectUwfOnly(); };

            _onlyUwf = Wui.Check("只看 UWF");
            _onlyUwf.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _onlyUwf.Checked += delegate { ApplyFilter(); };
            _onlyUwf.Unchecked += delegate { ApplyFilter(); };
            _onlyFailed = Wui.Check("只看异常");
            _onlyFailed.Margin = new Thickness(Wui.Space.Lg, 0, 0, 0);
            _onlyFailed.Checked += delegate { ApplyFilter(); };
            _onlyFailed.Unchecked += delegate { ApplyFilter(); };

            // 每个控件必须显式指定列号：不指定会全落到第 0 列叠在一起（表现为“卡在一起”）
            Grid.SetColumn(all, 0);
            Grid.SetColumn(none, 1);
            Grid.SetColumn(uwfOnly, 2);
            Grid.SetColumn(_onlyUwf, 3);
            Grid.SetColumn(_onlyFailed, 4);
            bottom.Children.Add(all);
            bottom.Children.Add(none);
            bottom.Children.Add(uwfOnly);
            bottom.Children.Add(_onlyUwf);
            bottom.Children.Add(_onlyFailed);

            WinButton close = Wui.Button("取消");
            close.Padding = new Thickness(16, 7, 16, 8);
            close.Click += delegate { Close(); };
            Grid.SetColumn(close, 7);
            bottom.Children.Add(close);
            _btnAdd = Wui.PrimaryButton("加入机器清单");
            _btnAdd.Padding = new Thickness(16, 7, 16, 8);
            _btnAdd.Margin = new Thickness(Wui.Space.Sm, 0, 0, 0);
            _btnAdd.IsEnabled = false;
            _btnAdd.Click += delegate { Accept(); };
            Grid.SetColumn(_btnAdd, 6);
            bottom.Children.Add(_btnAdd);
            body.Children.Add(bottom);
            Grid.SetRow(bottom, 3);

            UpdatePreview();
        }

        // ---------------------------------------------------------------- 表头 / 行
        private FrameworkElement GridHead()
        {
            Grid g = new Grid();
            g.Margin = new Thickness(Wui.Space.Md, Wui.Space.Sm, Wui.Space.Md, Wui.Space.Xs);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string[] heads = { "", "IP 地址", "计算机名", "UWF", "状态", "说明" };
            for (int i = 1; i < heads.Length; i++)
            {
                TextBlock h = Wui.Text(heads[i], Wui.SizeTiny, true, Wui.KTextMut);
                Grid.SetColumn(h, i);
                g.Children.Add(h);
            }
            return g;
        }

        private Row MakeRow(Host h)
        {
            Row r = new Row();
            r.H = h;

            Border bd = new Border();
            bd.CornerRadius = new CornerRadius(Wui.Radius.Control - 2);
            bd.Padding = new Thickness(Wui.Space.Md, 7, Wui.Space.Md, 8);
            bd.SetResourceReference(Border.BackgroundProperty, Wui.KCard);
            bd.MouseEnter += delegate { bd.SetResourceReference(Border.BackgroundProperty, Wui.KCardSub); };
            bd.MouseLeave += delegate { bd.SetResourceReference(Border.BackgroundProperty, Wui.KCard); };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            r.Sel = Wui.Check("");
            r.Sel.VerticalAlignment = VerticalAlignment.Center;
            // Click 只在用户真的点了才触发（代码设 IsChecked 不会），
            // 用来区分「老师自己勾的」和「探测完自动勾的」。
            r.Sel.Click += delegate { _userPicked = true; };
            r.Sel.Checked += delegate { h.Selected = true; UpdateCounts(); };
            r.Sel.Unchecked += delegate { h.Selected = false; UpdateCounts(); };
            g.Children.Add(r.Sel);

            TextBlock ip = Wui.Text(h.Ip, Wui.SizeBody, false, Wui.KText);
            ip.FontFamily = Wui.MonoFamily;
            ip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ip, 1);
            g.Children.Add(ip);

            r.Name = Wui.Text("…", Wui.SizeBody, false, Wui.KTextMut);
            r.Name.VerticalAlignment = VerticalAlignment.Center;
            r.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(r.Name, 2);
            g.Children.Add(r.Name);

            r.Uwf = Wui.Text("…", Wui.SizeBody, true, Wui.KTextMut);
            r.Uwf.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.Uwf, 3);
            g.Children.Add(r.Uwf);

            r.State = Wui.Text("探测中", Wui.SizeBody, false, Wui.KAccent);
            r.State.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.State, 4);
            g.Children.Add(r.State);

            r.Note = Wui.Text("", Wui.SizeTiny, false, Wui.KTextMut2);
            r.Note.VerticalAlignment = VerticalAlignment.Center;
            r.Note.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(r.Note, 5);
            g.Children.Add(r.Note);

            bd.Child = g;
            r.Box = bd;
            return r;
        }

        // ---------------------------------------------------------------- 预览 / 本机网段
        private void UpdatePreview()
        {
            if (_preview == null) return;
            string err;
            List<string> ips = SubnetScanner.ExpandTargets(_prefixes.Text, out err);
            if (ips.Count == 0)
            {
                _preview.Text = err.Length > 0 ? err : "请输入要扫描的网段";
                _preview.SetResourceReference(TextBlock.ForegroundProperty, err.Length > 0 ? Wui.KAmber : Wui.KTextMut2);
            }
            else
            {
                _preview.Text = "将扫描 " + ips.Count + " 个地址\r\n" + ips[0] + " … " + ips[ips.Count - 1];
                _preview.SetResourceReference(TextBlock.ForegroundProperty, err.Length > 0 ? Wui.KAmber : Wui.KTextMut2);
            }
        }

        /// <summary>本机所在网段前缀（有网关的网卡优先；过滤虚拟网卡）。</summary>
        public static List<string> LocalPrefixes()
        {
            List<string> list = new List<string>();
            List<string> fallback = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (IsVirtualAdapter(ni)) continue;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;
                        byte[] b = ua.Address.GetAddressBytes();
                        if (b[0] == 169 && b[1] == 254) continue;
                        string prefix = b[0] + "." + b[1] + "." + b[2] + ".";
                        if (hasGateway && !list.Contains(prefix)) list.Add(prefix);
                        else if (!fallback.Contains(prefix)) fallback.Add(prefix);
                    }
                }
            }
            catch
            {
            }
            if (list.Count == 0) list = fallback;
            if (list.Count == 0) list.Add("192.168.1.");
            return list;
        }

        private static bool IsVirtualAdapter(NetworkInterface ni)
        {
            string name = (ni.Name + " " + ni.Description).ToLowerInvariant();
            string[] words = { "vmware", "virtualbox", "hyper-v", "vethernet", "tap-", "tun", "vpn",
                               "bluetooth", "wsl", "tailscale", "zerotier", "npcap", "loopback",
                               "docker", "parallels", "qemu", "radmin" };
            foreach (string w in words) if (name.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // ---------------------------------------------------------------- 扫描
        private void StartScan()
        {
            if (_running) return;

            string err;
            List<string> ips = SubnetScanner.ExpandTargets(_prefixes.Text, out err);
            if (ips.Count == 0)
            {
                Wui.Message(this, "没有扫描目标", err.Length > 0 ? err : "请先填写要扫描的网段，例如 192.168.1.");
                return;
            }
            if (err.Length > 0)
            {
                if (!Wui.Confirm(this, "提示", err + "\r\n\r\n继续扫描？")) return;
            }

            _hosts.Clear();
            _rows.Clear();
            _list.Children.Clear();
            _btnAdd.IsEnabled = false;
            _btnAdd.Content = "加入机器清单";
            _btnStart.IsEnabled = false;
            _btnStop.IsEnabled = true;
            _bar.Visibility = Visibility.Visible;
            _bar.IsIndeterminate = false;
            _bar.Minimum = 0;
            _bar.Maximum = ips.Count;
            _bar.Value = 0;
            _running = true;
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            System.Windows.Threading.Dispatcher ui = this.Dispatcher;

            _status.Text = "正在探测 " + ips.Count + " 个地址（ping / 445 / 135 / ARP）…";
            Log.Info("开始搜索学生机：" + ips.Count + " 个地址（" + ips[0] + " 起）。");

            Task.Factory.StartNew(delegate
            {
                List<string> alive = new List<string>();
                object aliveLock = new object();
                int pinged = 0;
                int uwfCount = 0;
                int noUwfCount = 0;
                int failedCount = 0;
                string fatal = "";
                try
                {
                    try
                    {
                        Parallel.ForEach(ips, new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = token }, delegate(string ip)
                        {
                            if (Remote.IsAlive(ip)) { lock (aliveLock) alive.Add(ip); }
                            int n = Interlocked.Increment(ref pinged);
                            if (n % 6 == 0)
                            {
                                int val = n;
                                string cur = ip;
                                ui.BeginInvoke(new Action(delegate
                                {
                                    _bar.Value = Math.Min(_bar.Maximum, val);
                                    _status.Text = "正在探测 " + cur + "…（" + val + " / " + ips.Count + "）";
                                }));
                            }
                        });
                    }
                    catch (OperationCanceledException)
                    {
                    }

                    alive.Sort(delegate(string a, string b) { return CompareIp(a, b); });

                    ui.Invoke(new Action(delegate
                    {
                        _bar.Value = 0;
                        _bar.Maximum = Math.Max(1, alive.Count);
                        _status.Text = "在线 " + alive.Count + " 台，正在确认哪些装了 UWF…";
                        foreach (string ip in alive)
                        {
                            Host h = new Host();
                            h.Ip = ip;
                            _hosts.Add(h);
                            Row r = MakeRow(h);
                            _rows[ip] = r;
                            _list.Children.Add(r.Box);
                        }
                    }));

                    int probed = 0;
                    try
                    {
                        // 探测并发提到 24：每台只做两次 WMI 连接，机房几十台不必一台台排长队
                        Parallel.ForEach(alive, new ParallelOptions { MaxDegreeOfParallelism = 24, CancellationToken = token }, delegate(string ip)
                        {
                            Remote.ProbeResult pr = Remote.Probe(_targetFor(ip), 10);
                            if (pr.Name.Length == 0 && pr.WmiOk)
                            {
                                try
                                {
                                    string host = Dns.GetHostEntry(ip).HostName;
                                    int dot = host.IndexOf('.');
                                    pr.Name = dot > 0 ? host.Substring(0, dot) : host;
                                }
                                catch
                                {
                                }
                            }
                            if (pr.UwfOk) Interlocked.Increment(ref uwfCount);
                            else if (pr.NoUwf) Interlocked.Increment(ref noUwfCount);
                            else Interlocked.Increment(ref failedCount);

                            int n = Interlocked.Increment(ref probed);
                            ui.BeginInvoke(new Action(delegate
                            {
                                ApplyProbe(ip, pr);
                                _bar.Value = Math.Min(_bar.Maximum, n);
                            }));
                        });
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
                catch (Exception ex)
                {
                    // 任何一台机器的探测异常都不能让整个扫描"卡死"：后台线程一旦悄悄退出，
                    // _running 就永远是 true，「开始搜索」从此点不动（表现就是"扫描用不了"）。
                    fatal = ex.GetBaseException().Message;
                }
                finally
                {
                    bool cancelled = token.IsCancellationRequested;
                    int uwf = uwfCount, noUwf = noUwfCount, failed = failedCount;
                    string fatalMsg = fatal;
                    try
                    {
                        ui.BeginInvoke(new Action(delegate
                        {
                            _running = false;
                            _btnStart.IsEnabled = true;
                            _btnStop.IsEnabled = false;
                            _bar.Visibility = Visibility.Collapsed;
                            UpdateCounts();
                            if (fatalMsg.Length > 0)
                            {
                                _status.Text = "搜索中断：" + fatalMsg;
                                Log.Error("搜索学生机中断：" + fatalMsg);
                                foreach (Row r in _rows.Values) ApplyFilterRow(r);
                                return;
                            }
                            _status.Text = (cancelled ? "已停止：" : "搜索完成：") +
                                           "在线 " + _hosts.Count + " 台 · UWF " + uwf + " 台" +
                                           (noUwf > 0 ? " · 无 UWF " + noUwf + " 台" : "") +
                                           (failed > 0 ? " · 读不到 " + failed + " 台" : "") + "。";
                            Log.Info("搜索完成：在线 " + _hosts.Count + " 台，UWF " + uwf + " 台，无 UWF " + noUwf + " 台，读取失败 " + failed + " 台。");
                        }));
                    }
                    catch
                    {
                        // 窗口已经关掉：Dispatcher 不可用，忽略
                    }
                }
            }, token);
        }

        private static int CompareIp(string a, string b)
        {
            long x = IpValue(a), y = IpValue(b);
            if (x == y) return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            return x < y ? -1 : 1;
        }

        private static long IpValue(string ip)
        {
            try
            {
                string[] p = ip.Split('.');
                long v = 0;
                for (int i = 0; i < 4 && i < p.Length; i++)
                {
                    int o;
                    if (!int.TryParse(p[i], out o)) return 0;
                    v = (v << 8) | (long)(byte)o;
                }
                return v;
            }
            catch
            {
                return 0;
            }
        }

        private void ApplyProbe(string ip, Remote.ProbeResult pr)
        {
            Row r;
            if (!_rows.TryGetValue(ip, out r)) return;
            Host h = r.H;
            h.Probe = pr;
            h.Name = pr.Name;

            r.Name.Text = pr.Name.Length > 0 ? pr.Name : "—";
            if (pr.UwfOk)
            {
                r.Uwf.Text = "有";
                r.Uwf.SetResourceReference(TextBlock.ForegroundProperty, Wui.KGreen);
                if (pr.Servicing)
                {
                    r.State.Text = "维修模式";
                    r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAmber);
                    r.Note.Text = "维修模式运行中（Windows 更新），改动不会还原";
                }
                else if (pr.Protected)
                {
                    r.State.Text = "保护已开启";
                    r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KGreen);
                    r.Note.Text = "";
                }
                else
                {
                    r.State.Text = "未开启保护";
                    r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAmber);
                    r.Note.Text = "过滤器当前是关闭的";
                }
                r.Sel.IsChecked = true;
            }
            else if (pr.NoUwf)
            {
                r.Uwf.Text = "无";
                r.Uwf.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                r.State.Text = "不是 UWF 机器";
                r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                r.Note.Text = "未安装 UWF 组件（专业版 / 家庭版不支持）";
                r.Sel.IsChecked = false;
            }
            else if (pr.WmiOk)
            {
                r.Uwf.Text = "?";
                r.Uwf.SetResourceReference(TextBlock.ForegroundProperty, Wui.KAmber);
                r.State.Text = "读取失败";
                r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KRed);
                r.Note.Text = pr.Error.Length > 0 ? pr.Error : "WMI 已连上，但读不到 UWF";
                r.Sel.IsChecked = false;
            }
            else
            {
                r.Uwf.Text = "?";
                r.Uwf.SetResourceReference(TextBlock.ForegroundProperty, Wui.KTextMut);
                r.State.Text = "无法连接";
                r.State.SetResourceReference(TextBlock.ForegroundProperty, Wui.KRed);
                r.Note.Text = pr.Error.Length > 0 ? pr.Error : "WMI 连接失败（账号 / 防火墙 / 目标机未准备）";
                r.Sel.IsChecked = false;
            }
            ApplyFilterRow(r);
        }

        private void ApplyFilter()
        {
            foreach (Row r in _rows.Values) ApplyFilterRow(r);
        }

        private void ApplyFilterRow(Row r)
        {
            bool visible = true;
            if (_onlyUwf != null && _onlyUwf.IsChecked == true)
                visible = r.H.Probe != null && r.H.Probe.UwfOk;
            if (_onlyFailed != null && _onlyFailed.IsChecked == true)
                visible = visible && r.H.Probe != null && (r.H.Probe.ReadFailed || !r.H.Probe.WmiOk);
            r.Box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetAll(bool on)
        {
            _userPicked = true;
            foreach (Row r in _rows.Values) r.Sel.IsChecked = on;
        }

        private void SelectUwfOnly()
        {
            _userPicked = true;
            foreach (Row r in _rows.Values)
                r.Sel.IsChecked = r.H.Probe != null && r.H.Probe.UwfOk;
        }

        private void UpdateCounts()
        {
            int n = 0, ready = 0;
            foreach (Host h in _hosts)
            {
                if (h.Selected) n++;
                if (h.Probe != null) ready++;
            }
            // 没亲手勾过机器时按钮也要能点：按「全部在线机器」加入，
            // 否则老师搜到几十台却看到一个灰掉的按钮，只会以为功能坏了。
            if (_userPicked && n > 0)
            {
                _btnAdd.Content = "加入机器清单 (" + n + ")";
                _btnAdd.IsEnabled = true;
            }
            else
            {
                _btnAdd.Content = "加入全部在线机器 (" + ready + ")";
                _btnAdd.IsEnabled = ready > 0;
            }
        }

        private void Accept()
        {
            Result.Clear();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 老师亲手勾过 → 只加勾选的；没勾过 → 把探测完成的在线机器全加进来。
            // 以前没勾时只加「确认有 UWF」的，一旦账号/防火墙不对就会“搜到 40 台只加进 1 台”。
            bool anySelected = _userPicked;
            foreach (Host h in _hosts) { if (h.Selected) { anySelected = true; break; } }
            foreach (Host h in _hosts)
            {
                if (anySelected)
                {
                    if (!h.Selected) continue;
                }
                else if (h.Probe == null) continue;
                if (h.Probe == null) continue;   // 还没探测完的机器不要加进清单：会显示“无法连接”且说明列一片空白
                string name = h.Name.Length > 0 ? h.Name : h.Ip;
                if (!seen.Add(name))
                {
                    // 克隆系统经常多台同名：重名时改用 IP，别把第二台直接吞掉
                    name = h.Ip;
                    if (!seen.Add(name)) continue;
                }
                Machine m = new Machine();
                m.Name = name;
                if (h.Name.Length > 0) m.Note = h.Ip;
                m.Group = "扫描 " + PrefixOf(h.Ip);
                m.State = new RemoteState();
                m.State.Ok = h.Probe.WmiOk;
                m.State.Transport = RemoteTransport.Wmi;
                m.State.UwfPresent = h.Probe.UwfOk;
                m.State.FilterCurrent = h.Probe.FilterCurrent;
                m.State.FilterNext = h.Probe.FilterNext;
                m.State.ServicingCurrent = h.Probe.Servicing;
                m.State.ServicingNext = m.State.ServicingCurrent;
                m.State.Error = h.Probe.WmiOk ? "" : h.Probe.Error;
                // 读不到状态的机器也要如实显示“读不到”，不能假装正常，
                // 否则老师以为已经配好了，刷新时才全部报红。
                m.StatusText = h.Probe.WmiOk ? "正常" : "读不到状态";
                m.LastSeen = DateTime.Now;
                if (m.State.UwfPresent)
                {
                    VolumeState v = new VolumeState();
                    v.Letter = "C:";
                    v.ProtectedCurrent = m.State.FilterCurrent;
                    v.ProtectedNext = m.State.FilterNext;
                    m.State.Volumes.Add(v);
                }
                Result.Add(m);
            }
            if (Result.Count == 0)
            {
                Wui.Message(this, "没有可加入的机器",
                    _hosts.Count == 0
                        ? "还没有扫描结果。请先点「开始搜索」。"
                        : "这次没有探测到可加入的在线机器。\r\n\r\n" +
                          "常见原因：学生机没开机、和教师机不在同一网段，或者网段范围没写对。");
                return;
            }
            DialogResult = true;
            Close();
        }

        private static string PrefixOf(string ip)
        {
            int idx = ip.LastIndexOf('.');
            return idx > 0 ? ip.Substring(0, idx + 1) + "x" : ip;
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
            }
            base.OnClosing(e);
        }
    }
}
