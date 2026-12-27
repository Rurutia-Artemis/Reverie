using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ReverieWin.Services;

/// <summary>
/// 原版 macOS 用 Network.framework 的 <c>NWListener.Service(name: macName, type: "_reverie._tcp",
/// txtRecord: ["port": String(port)])</c> 做 Bonjour 广播，安卓显示端用 <c>NsdManager</c> 搜索
/// <c>_reverie._tcp.</c>。Windows 没有内建 Bonjour 发布 API，这里用最简 mDNS 响应器等价实现：
/// 组播组 224.0.0.251:5353，发布 PTR <c>_reverie._tcp.local</c> → 实例、SRV（端口）、TXT（port=…）、
/// A（本机私网 IPv4）。纯 best-effort：绑定/组播失败只记录 LastError，不影响 WebSocket 服务本身。
/// 与原版差异：仅 IPv4 A 记录（不发 AAAA），不实现 mDNS 缓存/冲突探测/重复回答抑制。
/// </summary>
public sealed class RemoteMdnsAdvertiser : IDisposable
{
    public const string ServiceType = "_reverie._tcp";
    public const string ServiceTypeFull = "_reverie._tcp.local.";
    public const string DefaultHostName = "reverie-win.local.";
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;
    private const uint Ttl = 120;

    private readonly object _gate = new();
    private Socket? _socket;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _disposed;

    /// <summary>实例名（原版 = Host.current().localizedName；Windows 默认 = 计算机名）。</summary>
    public string InstanceName { get; }
    /// <summary>SRV 目标主机名（以 .local. 结尾）。</summary>
    public string HostName { get; }
    /// <summary>SRV 端口。</summary>
    public int Port { get; }
    /// <summary>要发布的私网 IPv4 地址。</summary>
    public IReadOnlyList<IPAddress> Addresses { get; private set; } = Array.Empty<IPAddress>();
    public bool Active { get; private set; }
    public string? LastError { get; private set; }
    public Action<string>? Log { get; set; }

    /// <summary>实例全名：<c>{InstanceName}._reverie._tcp.local.</c>（空格等保留为 UTF-8 标签，与 Bonjour 一致）。</summary>
    public string InstanceFullName => InstanceName + "." + ServiceTypeFull;

    public RemoteMdnsAdvertiser(string instanceName, int port, string? hostName = null)
    {
        InstanceName = string.IsNullOrWhiteSpace(instanceName) ? Environment.MachineName : instanceName.Trim();
        Port = port;
        HostName = NormalizeHost(hostName);
    }

    private static string NormalizeHost(string? hostName)
    {
        var h = (hostName ?? DefaultHostName).Trim().ToLowerInvariant();
        if (!h.EndsWith('.')) h += ".";
        if (!h.EndsWith(".local.", StringComparison.Ordinal)) h = DefaultHostName;
        return h;
    }

    /// <summary>开始广播。失败不抛异常，返回 false 并设置 LastError。</summary>
    public bool Start()
    {
        lock (_gate)
        {
            if (_disposed) return false;
            if (Active) return true;
            try
            {
                Addresses = RemoteServer.LocalAddresses()
                    .Select(s => IPAddress.TryParse(s, out var ip) ? ip : null)
                    .Where(ip => ip != null && ip.AddressFamily == AddressFamily.InterNetwork)
                    .Select(ip => ip!)
                    .ToList();
                if (Addresses.Count == 0)
                {
                    // 没有私网地址（例如只有回环）时退回任意 Up 的非回环 IPv4，便于本机/测试使用。
                    try
                    {
                        var fallback = NetworkInterface.GetAllNetworkInterfaces()
                            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                            .Select(u => u.Address)
                            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                        if (fallback != null) Addresses = new[] { fallback };
                    }
                    catch { }
                }

                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.MulticastLoopback = true;
                try { socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255); } catch { }
                try
                {
                    socket.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
                }
                catch (SocketException)
                {
                    // 5353 被系统 mDNS 占用时退回临时端口：仍可发公告/单播应答。
                    socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                }

                var joined = 0;
                foreach (var addr in Addresses)
                {
                    try
                    {
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                            new MulticastOption(MulticastGroup, addr));
                        joined++;
                    }
                    catch (SocketException) { }
                }
                if (joined == 0)
                {
                    try
                    {
                        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                            new MulticastOption(MulticastGroup, IPAddress.Any));
                        joined++;
                    }
                    catch (SocketException) { }
                }

                _socket = socket;
                Active = true;
                LastError = null;

                // 主动公告（原版 Bonjour 注册后也会立刻发公告）。
                Send(BuildAnnouncement(goodbye: false));

                _cts = new CancellationTokenSource();
                _loop = Task.Run(() => ReceiveLoop(socket, _cts.Token));
                Log?.Invoke($"mDNS: advertising {InstanceFullName} -> {HostName}:{Port} ({Addresses.Count} A record(s), joined={joined})");
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Active = false;
                try { _socket?.Dispose(); } catch { }
                _socket = null;
                Log?.Invoke("mDNS: start failed: " + ex.Message + "（可忽略，改用 IP 手动连接）");
                return false;
            }
        }
    }

    /// <summary>发送 goodbye（TTL=0）并停止；幂等。</summary>
    public void Stop()
    {
        Socket? socket;
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            if (!Active && _socket == null) return;
            socket = _socket;
            cts = _cts;
            loop = _loop;
            _socket = null;
            _cts = null;
            _loop = null;
            Active = false;
            if (socket != null)
            {
                try { Send(BuildAnnouncement(goodbye: true), socket); } catch { }
            }
        }
        try { cts?.Cancel(); } catch { }
        try { socket?.Dispose(); } catch { }
        try { loop?.Wait(500); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    private void ReceiveLoop(Socket socket, CancellationToken token)
    {
        var buffer = new byte[9000];
        while (!token.IsCancellationRequested)
        {
            try
            {
                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                int n = socket.ReceiveFrom(buffer, ref remote);
                if (n <= 0) continue;
                var query = buffer.AsSpan(0, n).ToArray();
                if (TryBuildResponse(query, out var response) && response != null)
                {
                    var src = (IPEndPoint)remote;
                    if (src.Port == MdnsPort) Send(response, socket);
                    else
                    {
                        try { socket.SendTo(response, src); } catch (SocketException) { Send(response, socket); }
                    }
                }
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (token.IsCancellationRequested) { break; }
            catch (SocketException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) Log?.Invoke("mDNS: receive error: " + ex.Message);
            }
        }
    }

    private void Send(byte[] packet, Socket? socket = null)
    {
        var s = socket ?? _socket;
        if (s == null) return;
        try
        {
            s.SendTo(packet, new IPEndPoint(MulticastGroup, MdnsPort));
        }
        catch (SocketException) { }
    }

    // ---------------------------------------------------------------- 报文构造

    /// <summary>主动公告：PTR + SRV + TXT + A；goodbye 时 TTL=0。</summary>
    internal byte[] BuildAnnouncement(bool goodbye)
    {
        var answers = new List<byte[]>
        {
            Record(EncodeName(ServiceTypeFull), 12, 1, goodbye ? 0 : Ttl, EncodeName(InstanceFullName)),
            Record(EncodeName(InstanceFullName), 33, 0x8001, goodbye ? 0 : Ttl, SrvData()),
            Record(EncodeName(InstanceFullName), 16, 0x8001, goodbye ? 0 : Ttl, TxtData()),
        };
        foreach (var addr in Addresses)
            answers.Add(Record(EncodeName(HostName), 1, 0x8001, goodbye ? 0 : Ttl, addr.GetAddressBytes()));
        return Packet(0, answers, new List<byte[]>());
    }

    /// <summary>针对一条 mDNS 查询构造应答（供接收循环与测试使用）。无匹配返回 false。</summary>
    internal bool TryBuildResponse(byte[] query, out byte[]? response)
    {
        response = null;
        if (query.Length < 12) return false;
        if ((query[2] & 0x80) != 0) return false; // 只应答查询（QR=0），避免回环放大
        int qd = (query[4] << 8) | query[5];
        int pos = 12;
        var questions = new List<(string Name, int Type, int Class)>();
        for (int i = 0; i < qd; i++)
        {
            if (!TryReadName(query, ref pos, out var name) || pos + 4 > query.Length) return false;
            int type = (query[pos] << 8) | query[pos + 1];
            int qclass = (query[pos + 2] << 8) | query[pos + 3];
            pos += 4;
            questions.Add((name.ToLowerInvariant(), type, qclass));
        }
        if (questions.Count == 0) return false;

        var answers = new List<byte[]>();
        var additional = new List<byte[]>();
        bool wantPtr = false, wantSrv = false, wantTxt = false, wantA = false;
        foreach (var q in questions)
        {
            bool any = q.Type == 255;
            string n = q.Name;
            // 解析出的名字统一带尾点（如 "_reverie._tcp."），因此短服务名两种写法都认。
            if (n == ServiceTypeFull || n == ServiceType || n == ServiceType + ".")
            {
                if (any || q.Type == 12) wantPtr = true;
                if (any) { wantSrv = wantTxt = wantA = true; }
            }
            else if (n == InstanceFullName.ToLowerInvariant())
            {
                if (any || q.Type == 33) wantSrv = true;
                if (any || q.Type == 16) wantTxt = true;
            }
            else if (n == HostName.ToLowerInvariant())
            {
                if (any || q.Type == 1) wantA = true;
            }
        }
        if (!wantPtr && !wantSrv && !wantTxt && !wantA) return false;

        if (wantPtr)
            answers.Add(Record(EncodeName(ServiceTypeFull), 12, 1, Ttl, EncodeName(InstanceFullName)));
        if (wantSrv)
        {
            answers.Add(Record(EncodeName(InstanceFullName), 33, 0x8001, Ttl, SrvData()));
            wantA = true;
        }
        if (wantTxt)
            answers.Add(Record(EncodeName(InstanceFullName), 16, 0x8001, Ttl, TxtData()));
        if (wantA)
            foreach (var addr in Addresses)
                additional.Add(Record(EncodeName(HostName), 1, 0x8001, Ttl, addr.GetAddressBytes()));

        response = Packet(0, answers, additional);
        return true;
    }

    private byte[] SrvData()
    {
        var target = EncodeName(HostName);
        var data = new byte[6 + target.Length];
        // priority=0, weight=0
        data[4] = (byte)(Port >> 8);
        data[5] = (byte)Port;
        Buffer.BlockCopy(target, 0, data, 6, target.Length);
        return data;
    }

    /// <summary>TXT 记录：单条 <c>port=&lt;port&gt;</c>（对应原版 txtRecord ["port": String(port)]）。</summary>
    private byte[] TxtData()
    {
        var value = Encoding.UTF8.GetBytes("port=" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var data = new byte[1 + value.Length];
        data[0] = (byte)value.Length;
        Buffer.BlockCopy(value, 0, data, 1, value.Length);
        return data;
    }

    private static byte[] Packet(int id, List<byte[]> answers, List<byte[]> additional)
    {
        var buf = new List<byte>(512);
        void U16(int v) { buf.Add((byte)(v >> 8)); buf.Add((byte)v); }
        U16(id);
        U16(0x8400); // QR=1, AA=1
        U16(0); // QDCOUNT
        U16(answers.Count);
        U16(0);
        U16(additional.Count);
        foreach (var a in answers) buf.AddRange(a);
        foreach (var a in additional) buf.AddRange(a);
        return buf.ToArray();
    }

    private static byte[] Record(byte[] name, int type, int @class, uint ttl, byte[] rdata)
    {
        var buf = new List<byte>(name.Length + 10 + rdata.Length);
        buf.AddRange(name);
        buf.Add((byte)(type >> 8)); buf.Add((byte)type);
        buf.Add((byte)(@class >> 8)); buf.Add((byte)@class);
        buf.Add((byte)(ttl >> 24)); buf.Add((byte)(ttl >> 16)); buf.Add((byte)(ttl >> 8)); buf.Add((byte)ttl);
        buf.Add((byte)(rdata.Length >> 8)); buf.Add((byte)rdata.Length);
        buf.AddRange(rdata);
        return buf.ToArray();
    }

    /// <summary>DNS 名编码（不做压缩；标签按 UTF-8，<=63 字节；实例名过长时截断）。</summary>
    internal static byte[] EncodeName(string name)
    {
        var buf = new List<byte>(name.Length + 8);
        var trimmed = name.TrimEnd('.');
        if (trimmed.Length > 0)
        {
            foreach (var rawLabel in trimmed.Split('.'))
            {
                var label = rawLabel;
                var bytes = Encoding.UTF8.GetBytes(label);
                if (bytes.Length > 63)
                {
                    // 按 UTF-8 字符边界截到 63 字节以内
                    int cut = 63;
                    while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
                    bytes = bytes.AsSpan(0, cut).ToArray();
                }
                buf.Add((byte)bytes.Length);
                buf.AddRange(bytes);
            }
        }
        buf.Add(0);
        return buf.ToArray();
    }

    /// <summary>解析 DNS 名（支持压缩指针），返回小写、带结尾点的名字。</summary>
    internal static bool TryReadName(byte[] data, ref int pos, out string name)
    {
        name = "";
        var labels = new List<string>();
        int p = pos;
        int jumped = -1;
        int guard = 0;
        int end = -1;
        while (true)
        {
            if (p >= data.Length) return false;
            int len = data[p];
            if (len == 0)
            {
                p++;
                if (end < 0) end = p;
                break;
            }
            if ((len & 0xC0) == 0xC0)
            {
                if (p + 1 >= data.Length) return false;
                int ptr = ((len & 0x3F) << 8) | data[p + 1];
                if (end < 0) end = p + 2;
                if (++guard > 20 || ptr >= data.Length) return false;
                p = ptr;
                if (jumped < 0) jumped = p;
                continue;
            }
            if ((len & 0xC0) != 0) return false;
            if (p + 1 + len > data.Length) return false;
            labels.Add(Encoding.UTF8.GetString(data, p + 1, len));
            p += 1 + len;
            if (++guard > 128) return false;
        }
        pos = end;
        name = labels.Count == 0 ? "." : string.Join(".", labels) + ".";
        return true;
    }
}
