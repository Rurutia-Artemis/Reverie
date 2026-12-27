// RemoteServer.cs — 局域网 WebSocket 服务端（逐条移植自 macOS 原版 Remote/RemoteServer.swift）。
//
// 原版用 Network.framework（NWListener + NWProtocolWebSocket + Bonjour）。
// Windows 等价实现：TcpListener 双栈监听 + 手写 RFC6455 握手/帧 + RemoteMdns 做 mDNS 广播；
// 其余（端口 47800..47809、私网限制、32 连接上限、hello/welcome/reject、配对限流、
// 状态广播 100ms 合并 + 去重、8MiB 背压、15s 心跳 + 60s 超时、设备撤销）逐条对齐原版。
//
// 生命周期：Start() → 监听 → 客户端接入；Stop() 关闭所有连接并复位状态。构造后不启动就没有 socket/定时器。
// 线程模型：TcpListener 只负责 accept；每个连接有独立读循环（本类）与写循环（Outbox 队列）。
//           共享状态由 _gate 保护；不持锁做阻塞 I/O，也不持锁调用用户回调（Snapshot / CommandReceived / Log）。

using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace ReverieWin.Services;

/// <summary>服务端可调参数。默认值即原版常量；测试用短间隔/小上限时可覆盖。</summary>
public sealed class RemoteServerOptions
{
    /// <summary>起始端口（原版 47800）。</summary>
    public int StartPort { get; set; } = RemoteProtocol.DefaultPort;

    /// <summary>端口占用时最多尝试的端口个数（原版 10 个：47800..47809）。</summary>
    public int PortAttempts { get; set; } = RemoteProtocol.PortAttempts;

    /// <summary>客户端总数上限（含未认证；原版 32）。</summary>
    public int MaxClients { get; set; } = RemoteProtocol.MaxClients;

    /// <summary>客户端单条文本消息上限（原版 16 KiB）。</summary>
    public int MaxMessageBytes { get; set; } = RemoteProtocol.MaxMessageBytes;

    /// <summary>每客户端未发送完数据上限（原版 8 MiB）。</summary>
    public long MaxPendingBytes { get; set; } = RemoteProtocol.MaxPendingBytes;

    /// <summary>心跳间隔（原版 15 秒）。</summary>
    public TimeSpan PingInterval { get; set; } = RemoteProtocol.PingInterval;

    /// <summary>客户端无响应超时（原版 60 秒）。</summary>
    public TimeSpan ClientTimeout { get; set; } = RemoteProtocol.ClientTimeout;

    /// <summary>状态广播合并窗口（原版 100 毫秒）。</summary>
    public TimeSpan FlushWindow { get; set; } = RemoteProtocol.FlushWindow;

    /// <summary>HTTP 升级握手最长等待（Windows 补充；原版由 NWConnection 的队列与 60 秒超时覆盖）。</summary>
    public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>单帧 payload 硬上限（Windows 补充，防恶意超大帧占内存；超过即按协议错误 1009 关闭）。</summary>
    public int HardMaxFrameBytes { get; set; } = 1024 * 1024;
}

/// <summary>
/// HTTP → WebSocket 升级握手（RFC6455 服务端侧）。原版由 NWProtocolWebSocket 完成；这里独立出来便于单测。
/// 不校验路径（原版 NWListener 也不限制路径；安卓客户端用 /ws）与 Origin。
/// </summary>
public static class RemoteHandshake
{
    /// <summary>RFC6455 固定 GUID。</summary>
    public const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    /// <summary>
    /// 解析 HTTP 请求头（不含结尾的 \r\n\r\n），生成响应字节。
    /// statusCode 为 101 表示升级成功；400/426 表示拒绝（response 里是对应的 HTTP 错误响应，写回后应关闭连接）。
    /// 400 的响应体与原版 Network.framework WebSocket 握手失败一致：仅状态行 + Connection: close。
    /// </summary>
    public static bool TryAccept(string requestHeaders, out byte[] response, out int statusCode, out string? error)
    {
        // 400 Bad Request：所有格式/头校验失败都回它（426 会覆盖为带 Sec-WebSocket-Version 的响应）。
        response = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
        statusCode = 400;
        error = null;
        try
        {
            var lines = (requestHeaders ?? "").Split("\r\n");
            if (lines.Length == 0) { error = "empty request"; return false; }
            var requestLine = lines[0].Split(' ');
            if (requestLine.Length != 3 || requestLine[0] != "GET" || requestLine[2] != "HTTP/1.1")
            {
                error = "request line must be 'GET <path> HTTP/1.1'";
                return false;
            }
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length == 0) continue;
                var colon = line.IndexOf(':');
                if (colon <= 0) { error = "malformed header line"; return false; }
                var name = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();
                headers[name] = headers.TryGetValue(name, out var existing) ? existing + "," + value : value;
            }
            if (!HasToken(headers, "Upgrade", "websocket"))
            {
                error = "missing Upgrade: websocket";
                return false;
            }
            if (!HasToken(headers, "Connection", "upgrade"))
            {
                error = "missing Connection: Upgrade";
                return false;
            }
            if (!headers.TryGetValue("Sec-WebSocket-Key", out var key) || string.IsNullOrWhiteSpace(key))
            {
                error = "missing Sec-WebSocket-Key";
                return false;
            }
            if (!headers.TryGetValue("Sec-WebSocket-Version", out var version) || version.Trim() != "13")
            {
                error = "unsupported Sec-WebSocket-Version (want 13)";
                statusCode = 426;
                response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 426 Upgrade Required\r\n" +
                    "Sec-WebSocket-Version: 13\r\n" +
                    "Connection: close\r\n" +
                    "Content-Length: 0\r\n\r\n");
                return false;
            }
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + WebSocketGuid)));
            response = Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
            statusCode = 101;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool HasToken(Dictionary<string, string> headers, string name, string token)
    {
        if (!headers.TryGetValue(name, out var value)) return false;
        foreach (var part in value.Split(','))
            if (string.Equals(part.Trim(), token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>
/// 远程服务端。用法：
/// <code>
/// var server = new RemoteServer(settings, options: null, macName: "我的电脑");
/// server.Snapshot = () => bridge.BuildSnapshot();
/// server.CommandReceived += cmd => bridge.HandleCommand(cmd);
/// server.Start();          // 返回是否成功绑定（端口 47800..47809）；失败时 Status="启动失败：…"
/// server.Publish(messages); // 100ms 合并后广播给已认证客户端
/// server.DevicesChanged();  // 设备被移除后踢掉对应连接
/// server.Stop();
/// </code>
/// </summary>
public sealed class RemoteServer : IDisposable
{
    private const int HardMaxTextFrame = 1024 * 1024;

    private readonly RemoteSettingsStore _settings;
    private readonly RemoteServerOptions _options;
    private readonly string _macName;
    private readonly object _gate = new();

    private TcpListener? _listener;
    private readonly Dictionary<long, Client> _clients = new();
    private long _nextClientId;
    private Timer? _heartbeatTimer;
    private Timer? _flushTimer;
    private bool _running;
    private int _generation;
    private string _status = "未开启";
    private int? _port;
    private List<string> _addresses = new();
    private readonly Dictionary<string, byte[]> _cached = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _pending = new(StringComparer.Ordinal);
    private bool _flushScheduled;
    private readonly RemotePairingLimiter _limiter = new();
    private int _disposed;

    /// <summary>服务端构造。</summary>
    /// <param name="settings">配对码/设备表/开关的持久化存储。</param>
    /// <param name="options">可调参数；null 使用原版常量。</param>
    /// <param name="macName">welcome.macName 与 mDNS 实例名；null 用 Environment.MachineName（原版 Host.current().localizedName）。</param>
    public RemoteServer(RemoteSettingsStore settings, RemoteServerOptions? options = null, string? macName = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _options = options ?? new RemoteServerOptions();
        _macName = string.IsNullOrWhiteSpace(macName)
            ? (string.IsNullOrWhiteSpace(Environment.MachineName) ? "Windows" : Environment.MachineName)
            : macName!;
    }

    /// <summary>状态快照回调（新设备配对/登录成功后依次下发；对应原版 RemoteServer.snapshot）。</summary>
    public Func<IReadOnlyList<RemoteMessage>>? Snapshot { get; set; }

    /// <summary>客户端命令回调（已认证、已记录响应、已 touch 后触发；对应原版 RemoteServer.onCommand）。</summary>
    public event Action<RemoteCommand>? CommandReceived;

    /// <summary>调试日志回调（可选）。原版用 NSLog；Windows 下由 Bridge/设置页决定写哪里。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>实现 IDisposable（等价 Stop）。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
    }

    // ── 只读状态（设置页绑定用） ──────────────────────────────────────────────

    public bool Running { get { lock (_gate) return _running; } }

    /// <summary>实际监听端口（47800..47809）；未运行时 null。</summary>
    public int? Port { get { lock (_gate) return _port; } }

    /// <summary>"未开启" / "正在启动…" / "局域网服务已开启" / "启动失败：…"（与原版文案一致）。</summary>
    public string Status { get { lock (_gate) return _status; } }

    /// <summary>本机私网地址（用于设置页展示/二维码；与原版 localAddresses 一致：枚举 Up 网卡，含回环 127.0.0.1/::1）。</summary>
    public IReadOnlyList<string> Addresses { get { lock (_gate) return _addresses.ToArray(); } }

    /// <summary>
    /// 已认证连接数（有 digest 的客户端；与原版 connectionCount = clients.filter { $0.digest != nil }.count 一致）。
    /// 设置页「已连接设备数」用这个；未完成配对/登录的连接不计入。
    /// </summary>
    public int ConnectionCount
    {
        get
        {
            lock (_gate)
            {
                var n = 0;
                foreach (var c in _clients.Values) if (c.Digest is not null) n++;
                return n;
            }
        }
    }

    /// <summary>当前 TCP 连接总数（含握手/未认证；用于 32 上限诊断，对应原版 clients.count）。</summary>
    public int TotalConnections { get { lock (_gate) return _clients.Count; } }

    /// <summary>welcome.macName 与 mDNS 实例名。</summary>
    public string MacName => _macName;

    public RemoteSettingsStore Settings => _settings;

    /// <summary>Status/Port/Addresses/Running 变化（设置页刷新用）。</summary>
    public event Action? StatusChanged;

    /// <summary>连接数变化（配对成功/断开/踢出；设置页刷新用）。</summary>
    public event Action? ConnectionsChanged;

    // ── 启停 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 开始监听：在 StartPort..StartPort+PortAttempts-1 内找第一个可绑定端口（原版 47800..47809）。
    /// 成功返回 true；全部占用或绑定失败返回 false（Status="启动失败：…"），可稍后重试。
    /// 原版 start() 不清除设备/配对码；这里同样只清 cached/pending 等广播缓存（与原版 start 一致）。
    /// </summary>
    public bool Start()
    {
        if (Volatile.Read(ref _disposed) != 0) return false;
        TcpListener? listener = null;
        var boundPort = 0;
        string? bindError = null;
        int generation;
        lock (_gate)
        {
            if (_running) return true;
            _running = true;
            generation = ++_generation;
            _cached.Clear();
            _pending.Clear();
            _flushScheduled = false;
            _addresses = LocalAddresses().ToList();
            _port = null;
            _status = "正在启动…";
        }
        RaiseStatusChanged();

        var attempts = Math.Max(1, _options.PortAttempts);
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var candidate = _options.StartPort + attempt;
            try
            {
                listener = BindListener(candidate);
                boundPort = candidate;
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                bindError = ex.Message;
                listener = null;
            }
            catch (Exception ex)
            {
                bindError = ex.Message;
                listener = null;
                break;
            }
        }

        if (listener is null)
        {
            lock (_gate)
            {
                if (generation == _generation)
                {
                    _running = false;
                    _listener = null;
                    _port = null;
                    _addresses = new List<string>();
                    _status = "启动失败：" + (bindError ?? "unknown error");
                }
            }
            LogMessage("Remote listen failed: " + (bindError ?? "unknown error"));
            RaiseStatusChanged();
            return false;
        }

        var cancelled = false;
        lock (_gate)
        {
            if (!_running || generation != _generation)
            {
                cancelled = true;
            }
            else
            {
                _listener = listener;
                _port = boundPort;
                _status = "局域网服务已开启";
                if (_options.PingInterval > TimeSpan.Zero)
                    _heartbeatTimer = new Timer(_ => Heartbeat(), null, _options.PingInterval, _options.PingInterval);
            }
        }
        if (cancelled)
        {
            try { listener.Stop(); } catch { /* ignore */ }
            return false;
        }
        LogMessage($"Remote listening port={boundPort}");
        RaiseStatusChanged();
        _ = Task.Run(() => AcceptLoopAsync(listener, generation));
        return true;
    }

    /// <summary>停止监听、关闭所有连接、复位端口/状态/缓存（原版 stop）。幂等。</summary>
    public void Stop()
    {
        TcpListener? listener;
        List<Client> clients;
        bool wasActive;
        string previousStatus;
        lock (_gate)
        {
            wasActive = _running || _listener is not null || _clients.Count > 0;
            previousStatus = _status;
            _running = false;
            _generation++;
            listener = _listener;
            _listener = null;
            clients = new List<Client>(_clients.Values);
            _clients.Clear();
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
            _flushTimer?.Dispose();
            _flushTimer = null;
            _flushScheduled = false;
            _cached.Clear();
            _pending.Clear();
            _port = null;
            _status = "未开启";
            _addresses = new List<string>();
        }
        try { listener?.Stop(); } catch { /* ignore */ }
        foreach (var c in clients)
        {
            StopTimeout(c);
            CleanupClient(c);
        }
        RaiseConnectionsChanged();
        if (wasActive || previousStatus != "未开启") RaiseStatusChanged();
        LogMessage("Remote stopped");
    }

    // ── 广播 / 设备撤销 / 发布 ──────────────────────────────────────────────

    /// <summary>
    /// 发布一组状态消息（appearance/music/lyrics/artwork/quota/cost 的任意子集，通常整组）。
    /// 100ms 合并窗口内多次调用只保留每个 type 的最后一份；flush 时按固定顺序
    /// ["appearance","music","lyrics","artwork","quota","cost"] 发送，与上次已发内容逐字节相同则跳过。
    /// 未启动时直接丢弃（与原版 publish 的 `guard running` 一致）。
    /// </summary>
    public void Publish(IEnumerable<RemoteMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (!Running) return;
        var encoded = new List<(string Type, byte[] Bytes)>();
        foreach (var m in messages)
        {
            if (m is null) continue;
            encoded.Add((m.Type, RemoteCodec.Encode(m)));
        }
        if (encoded.Count == 0) return;
        lock (_gate)
        {
            if (!_running) return;
            foreach (var (type, bytes) in encoded) _pending[type] = bytes;
            if (_flushScheduled) return;
            _flushScheduled = true;
            _flushTimer = new Timer(_ => Flush(), null, _options.FlushWindow, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>设备表变化后调用：已认证但摘要不在当前设备表里的连接立即断开（原版 devicesChanged）。</summary>
    public void DevicesChanged()
    {
        List<Client> remove = new();
        lock (_gate)
        {
            if (!_running) return;
            var valid = _settings.DeviceDigests();
            foreach (var c in _clients.Values)
                if (c.Digest is not null && !valid.Contains(c.Digest)) remove.Add(c);
        }
        foreach (var c in remove) RemoveClient(c.Id, "device-removed");
    }

    // ── 广播 flush ──────────────────────────────────────────────────────────

    private void Flush()
    {
        var sends = new List<(Client Client, byte[] Bytes)>();
        lock (_gate)
        {
            _flushScheduled = false;
            _flushTimer?.Dispose();
            _flushTimer = null;
            if (!_running)
            {
                _pending.Clear();
                return;
            }
            foreach (var type in RemoteProtocol.BroadcastOrder)
            {
                if (!_pending.TryGetValue(type, out var bytes)) continue;
                if (_cached.TryGetValue(type, out var previous) && previous.AsSpan().SequenceEqual(bytes)) continue;
                _cached[type] = bytes;
                foreach (var c in _clients.Values)
                    if (c.Digest is not null) sends.Add((c, bytes));
            }
            _pending.Clear();
        }
        foreach (var (c, bytes) in sends) SendData(c, bytes);
    }

    // ── 心跳 / 超时 ─────────────────────────────────────────────────────────

    private void Heartbeat()
    {
        var addressesChanged = false;
        List<long>? removals = null;
        lock (_gate)
        {
            if (!_running) return;
            var fresh = LocalAddresses();
            if (!_addresses.SequenceEqual(fresh, StringComparer.Ordinal))
            {
                _addresses = fresh.ToList();
                addressesChanged = true;
            }
            var now = Uptime;
            foreach (var c in _clients.Values)
            {
                if (now - c.LastResponse >= _options.ClientTimeout.TotalSeconds)
                {
                    removals ??= new List<long>();
                    removals.Add(c.Id);
                    continue;
                }
                if (c.Digest is null) continue; // 未认证只检查 60 秒超时，不发 ping
                c.Outbox.Writer.TryWrite(new OutboundFrame(PingFrame, 0, false));
            }
        }
        if (addressesChanged) RaiseStatusChanged();
        if (removals is not null)
            foreach (var id in removals) RemoveClient(id, "timeout");
    }

    private void OnTimeout(object? state)
    {
        var c = (Client)state!;
        var remove = false;
        lock (_gate)
        {
            if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
            if (Uptime - c.LastResponse >= _options.ClientTimeout.TotalSeconds) remove = true;
            else ScheduleTimeoutLocked(c);
        }
        if (remove) RemoveClient(c.Id, "timeout");
    }

    private void ScheduleTimeoutLocked(Client c)
    {
        c.TimeoutTimer?.Dispose();
        c.TimeoutTimer = null;
        var remaining = _options.ClientTimeout.TotalSeconds - (Uptime - c.LastResponse);
        if (remaining < 0) remaining = 0;
        c.TimeoutTimer = new Timer(OnTimeout, c, TimeSpan.FromSeconds(remaining), Timeout.InfiniteTimeSpan);
    }

    private void StopTimeout(Client c)
    {
        try { c.TimeoutTimer?.Dispose(); } catch { /* ignore */ }
        c.TimeoutTimer = null;
    }

    /// <summary>收到客户端响应（文本消息 / pong）后刷新 lastResponse 并重排 60 秒超时（锁内调用）。</summary>
    private void RespondedLocked(Client c, double uptime)
    {
        c.LastResponse = uptime;
        ScheduleTimeoutLocked(c);
    }

    private void OnPong(Client c)
    {
        string? digest;
        lock (_gate)
        {
            if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
            RespondedLocked(c, Uptime);
            digest = c.Digest;
        }
        if (digest is not null) TouchDeviceSafe(digest, NowUnix(), force: false);
    }

    // ── 连接接入 ────────────────────────────────────────────────────────────

    private static TcpListener BindListener(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.IPv6Any, port);
            l.Server.DualMode = true;
            l.Start();
            return l;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or NotSupportedException or PlatformNotSupportedException)
        {
            // 极少数禁用 IPv6 的机器：回退为仅 IPv4 监听（Windows 平台差异；macOS 原版始终双栈）。
        }
        var v4 = new TcpListener(IPAddress.Any, port);
        v4.Start();
        return v4;
    }

    private async Task AcceptLoopAsync(TcpListener listener, int generation)
    {
        while (true)
        {
            TcpClient tcp;
            try
            {
                tcp = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            catch (InvalidOperationException) { break; }
            catch (Exception) { break; }
            OnAccepted(tcp, generation);
        }
    }

    private void OnAccepted(TcpClient tcp, int generation)
    {
        try
        {
            var endpoint = tcp.Client.RemoteEndPoint as IPEndPoint;
            if (endpoint is null)
            {
                tcp.Close();
                return;
            }
            var ip = endpoint.Address;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var address = ip.ToString();
            if (!RemoteAuth.IsPrivateAddress(address))
            {
                LogMessage($"Remote rejected non-private connection from {address}");
                tcp.Close();
                return;
            }
            Client? client = null;
            lock (_gate)
            {
                if (_running && generation == _generation && _clients.Count < _options.MaxClients)
                {
                    try { tcp.NoDelay = true; } catch { /* ignore */ }
                    client = new Client
                    {
                        Id = ++_nextClientId,
                        Tcp = tcp,
                        Stream = tcp.GetStream(),
                        Address = address,
                        LastResponse = Uptime,
                        Cts = new CancellationTokenSource(),
                        Outbox = Channel.CreateUnbounded<OutboundFrame>(new UnboundedChannelOptions
                        {
                            SingleReader = true,
                            SingleWriter = false,
                            AllowSynchronousContinuations = false,
                        }),
                    };
                    _clients[client.Id] = client;
                    ScheduleTimeoutLocked(client);
                }
            }
            if (client is null)
            {
                LogMessage($"Remote rejected connection from {address} (too many clients or stopped)");
                tcp.Close();
                return;
            }
            RaiseConnectionsChanged();
            _ = Task.Run(() => RunClientAsync(client));
        }
        catch (Exception ex)
        {
            try { tcp.Close(); } catch { /* ignore */ }
            LogMessage("Remote accept error: " + ex.Message);
        }
    }

    private async Task RunClientAsync(Client c)
    {
        try
        {
            HandshakeRead? handshake;
            try
            {
                handshake = await ReadHandshakeAsync(c).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                RemoveClient(c.Id, "handshake-timeout");
                return;
            }
            if (handshake is not HandshakeRead hs)
            {
                RemoveClient(c.Id, "handshake");
                return;
            }
            var ok = RemoteHandshake.TryAccept(hs.Headers, out var response, out var statusCode, out var error);
            if (!ok || statusCode != 101)
            {
                LogMessage($"Remote handshake rejected ({statusCode}): {error}");
                try { await c.Stream.WriteAsync(response, c.Cts.Token).ConfigureAwait(false); } catch { /* ignore */ }
                RemoveClient(c.Id, "handshake-rejected");
                return;
            }
            await c.Stream.WriteAsync(response, c.Cts.Token).ConfigureAwait(false);
            c.WriterTask = Task.Run(() => WriterLoopAsync(c));
            await ReadFramesAsync(c, hs.Leftover).ConfigureAwait(false);
            RemoveClient(c.Id, "closed");
        }
        catch (OperationCanceledException)
        {
            RemoveClient(c.Id, "cancelled");
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            RemoveClient(c.Id, "io");
        }
        catch (Exception ex)
        {
            LogMessage("Remote connection error: " + ex.Message);
            RemoveClient(c.Id, "error");
        }
    }

    private async Task<HandshakeRead?> ReadHandshakeAsync(Client c)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(c.Cts.Token);
        cts.CancelAfter(_options.HandshakeTimeout);
        var buffer = new List<byte>(512);
        var chunk = new byte[2048];
        while (buffer.Count <= 16384)
        {
            var n = await c.Stream.ReadAsync(chunk.AsMemory(), cts.Token).ConfigureAwait(false);
            if (n == 0) return null;
            for (var i = 0; i < n; i++) buffer.Add(chunk[i]);
            var end = FindHeaderEnd(buffer);
            if (end >= 0)
            {
                var headerLength = end - 4;
                var terminator = new byte[] { 13, 10, 13, 10 };
                _ = terminator; // 仅说明 end 指向 \r\n\r\n 之后
                var headerBytes = new byte[headerLength];
                buffer.CopyTo(0, headerBytes, 0, headerLength);
                var leftover = new byte[buffer.Count - end];
                buffer.CopyTo(end, leftover, 0, leftover.Length);
                return new HandshakeRead(Encoding.ASCII.GetString(headerBytes), leftover);
            }
        }
        return null;
    }

    private static int FindHeaderEnd(List<byte> bytes)
    {
        for (var i = 3; i < bytes.Count; i++)
            if (bytes[i - 3] == 13 && bytes[i - 2] == 10 && bytes[i - 1] == 13 && bytes[i] == 10) return i + 1;
        return -1;
    }

    // ── 读循环（WebSocket 帧） ──────────────────────────────────────────────

    private async Task ReadFramesAsync(Client c, byte[] leftover)
    {
        var reader = new WsReader(c.Stream, leftover);
        MemoryStream? textBuffer = null;
        while (true)
        {
            WsFrame frame;
            try
            {
                var maybe = await reader.ReadFrameAsync(_options.HardMaxFrameBytes, c.Cts.Token).ConfigureAwait(false);
                if (maybe is null) return; // 对端关闭 / EOF
                frame = maybe.Value;
            }
            catch (WsProtocolException ex)
            {
                CloseWithCode(c, ex.Code);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }

            switch (frame.Opcode)
            {
                case 0x8: // close：原版直接 remove，不回 close 帧
                    RemoveClient(c.Id, "client-close");
                    return;
                case 0x9: // ping：回 pong（同 payload），不计 responded（原版 autoReplyPing 且忽略 .ping）
                    SendControl(c, 0xA, frame.Payload);
                    continue;
                case 0xA: // pong：算响应 + touch
                    OnPong(c);
                    continue;
                case 0x0: // continuation
                    if (textBuffer is null)
                    {
                        CloseWithCode(c, 1002);
                        return;
                    }
                    if (textBuffer.Length + frame.Payload.Length > _options.MaxMessageBytes)
                    {
                        Reject(c, RemoteRejectReason.InvalidMessage);
                        return;
                    }
                    textBuffer.Write(frame.Payload, 0, frame.Payload.Length);
                    if (frame.Fin)
                    {
                        var complete = textBuffer.ToArray();
                        textBuffer = null;
                        HandleText(c, complete);
                        if (!IsCurrent(c)) return;
                    }
                    continue;
                case 0x1: // text
                    if (textBuffer is not null)
                    {
                        CloseWithCode(c, 1002);
                        return;
                    }
                    if (frame.Fin)
                    {
                        HandleText(c, frame.Payload);
                        if (!IsCurrent(c)) return;
                    }
                    else
                    {
                        if (frame.Payload.Length > _options.MaxMessageBytes)
                        {
                            Reject(c, RemoteRejectReason.InvalidMessage);
                            return;
                        }
                        textBuffer = new MemoryStream();
                        textBuffer.Write(frame.Payload, 0, frame.Payload.Length);
                    }
                    continue;
                default: // binary / 保留 opcode：原版 default → reject invalidMessage
                    Reject(c, RemoteRejectReason.InvalidMessage);
                    return;
            }
        }
    }

    private void HandleText(Client c, byte[] payload)
    {
        if (payload.Length > _options.MaxMessageBytes)
        {
            Reject(c, RemoteRejectReason.InvalidMessage);
            return;
        }
        if (!RemoteCodec.TryDecode(payload, out var message, out var error) || message is null)
        {
            LogMessage("Remote invalid message: " + error);
            Reject(c, RemoteRejectReason.InvalidMessage);
            return;
        }
        Handle(c, message);
    }

    // ── 写循环（Outbox） ────────────────────────────────────────────────────

    private async Task WriterLoopAsync(Client c)
    {
        try
        {
            await foreach (var frame in c.Outbox.Reader.ReadAllAsync(c.Cts.Token).ConfigureAwait(false))
            {
                await c.Stream.WriteAsync(frame.Frame, c.Cts.Token).ConfigureAwait(false);
                if (frame.PendingBytes > 0)
                {
                    lock (_gate) c.PendingBytes = Math.Max(0, c.PendingBytes - frame.PendingBytes);
                }
                if (frame.CloseAfter)
                {
                    CleanupClient(c);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 连接被清理：正常退出。
        }
        catch (Exception)
        {
            RemoveClient(c.Id, "send-failed");
        }
    }

    // ── 消息处理（对应原版 RemoteServer.handle） ────────────────────────────

    private void Handle(Client c, RemoteMessage msg)
    {
        RemoteRejectReason? rejectReason = null;
        var revoked = false;
        var pair = false;
        var tokenAuth = false;
        var isCmd = false;
        string? helloDevice = null;
        string? helloCode = null;
        string? helloToken = null;
        RemoteCommand? command = null;

        lock (_gate)
        {
            if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
            var now = Uptime;
            if (c.Digest is null)
            {
                var hello = msg as RemoteHello;
                if (_limiter.Blocked(c.Address, now))
                {
                    rejectReason = RemoteRejectReason.RateLimited;
                }
                else if (hello is null || !RemoteAuth.ValidHello(hello))
                {
                    // 原版：validHello 失败且消息是 hello、带 code（无论 code 是否合法）→ 记一次失败。
                    if (hello is not null && hello.Code is not null) _limiter.Failed(c.Address, now);
                    rejectReason = RemoteRejectReason.InvalidHello;
                }
                else if (hello.Code is not null)
                {
                    pair = true;
                    helloDevice = hello.Device;
                    helloCode = hello.Code;
                }
                else
                {
                    tokenAuth = true;
                    helloToken = hello.Token;
                }
            }
            else
            {
                if (!_settings.HasDevice(c.Digest))
                {
                    revoked = true;
                }
                else if (msg is RemoteCommand cmd)
                {
                    isCmd = true;
                    command = cmd;
                }
                else
                {
                    rejectReason = RemoteRejectReason.InvalidMessage;
                }
            }
        }

        if (revoked)
        {
            RemoveClient(c.Id, "device-removed");
            return;
        }
        if (rejectReason is { } rr)
        {
            Reject(c, rr);
            return;
        }

        if (pair)
        {
            // 配对码比对与设备写盘放在锁外，避免持锁触发 Changed 事件导致跨线程等待。
            var currentCode = _settings.PairingCode;
            if (!RemoteAuth.Equal(helloCode!, currentCode))
            {
                lock (_gate)
                {
                    if (_running && _clients.TryGetValue(c.Id, out var cur) && ReferenceEquals(cur, c))
                        _limiter.Failed(c.Address, Uptime);
                }
                Reject(c, RemoteRejectReason.InvalidCode);
                return;
            }
            RemotePairedDevice paired;
            try
            {
                paired = _settings.AddDevice(helloDevice!, NowUnix());
            }
            catch (Exception ex)
            {
                LogMessage("Remote pair failed: " + ex.Message);
                Reject(c, RemoteRejectReason.InvalidMessage);
                return;
            }
            var digest = RemoteAuth.TokenSha256(paired.Token);
            var ok = false;
            lock (_gate)
            {
                if (_running && _clients.TryGetValue(c.Id, out var cur) && ReferenceEquals(cur, c))
                {
                    c.Digest = digest;
                    _limiter.Succeeded(c.Address);
                    RespondedLocked(c, Uptime);
                    ok = true;
                }
            }
            if (!ok)
            {
                // 连接在写盘期间消失：撤销这次配对，避免留下拿不到 token 的幽灵设备。
                try { _settings.RemoveDevice(digest); } catch { /* ignore */ }
                RemoveClient(c.Id, "pairing-race");
                return;
            }
            RaiseConnectionsChanged();
            LogMessage($"Remote paired device={helloDevice} clients={ConnectionCount}");
            SendWelcomeAndSnapshot(c, paired.Token);
            return;
        }

        if (tokenAuth)
        {
            var device = RemoteAuth.DeviceFor(helloToken!, _settings.Devices);
            if (device is null)
            {
                Reject(c, RemoteRejectReason.InvalidToken);
                return;
            }
            var ok = false;
            lock (_gate)
            {
                if (_running && _clients.TryGetValue(c.Id, out var cur) && ReferenceEquals(cur, c))
                {
                    c.Digest = device.TokenSha256;
                    _limiter.Succeeded(c.Address);
                    RespondedLocked(c, Uptime);
                    ok = true;
                }
            }
            if (!ok)
            {
                RemoveClient(c.Id, "auth-race");
                return;
            }
            TouchDeviceSafe(device.TokenSha256, NowUnix(), force: true);
            RaiseConnectionsChanged();
            SendWelcomeAndSnapshot(c, newToken: null);
            return;
        }

        if (isCmd)
        {
            lock (_gate)
            {
                if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
                RespondedLocked(c, Uptime);
            }
            // 原版 cmd 分支只 responded(c) + onCommand(command)，不 touch（lastSeen 由配对/token 登录/pong 刷新）。
            try
            {
                CommandReceived?.Invoke(command!);
            }
            catch (Exception ex)
            {
                LogMessage("Remote command handler failed: " + ex.Message);
            }
        }
    }

    private void SendWelcomeAndSnapshot(Client c, string? newToken)
    {
        try
        {
            SendData(c, RemoteCodec.Encode(new RemoteWelcome { Token = newToken, MacName = _macName }));
        }
        catch (Exception ex)
        {
            LogMessage("Remote welcome encode failed: " + ex.Message);
            RemoveClient(c.Id, "encode-failed");
            return;
        }
        if (!IsCurrent(c)) return;
        // snapshot 回调在锁外调用；bridge 返回固定顺序的六条消息（appearance/music/lyrics/artwork/quota/cost）。
        List<RemoteMessage>? snapshot = null;
        try
        {
            var fn = Snapshot;
            if (fn is not null)
            {
                var msgs = fn();
                if (msgs is not null) snapshot = new List<RemoteMessage>(msgs);
            }
        }
        catch (Exception ex)
        {
            LogMessage("Remote snapshot failed: " + ex.Message);
        }
        if (snapshot is null) return;
        foreach (var m in snapshot)
        {
            if (m is null) continue;
            if (!IsCurrent(c)) return;
            try
            {
                SendData(c, RemoteCodec.Encode(m));
            }
            catch (Exception ex)
            {
                LogMessage("Remote snapshot message failed: " + ex.Message);
            }
        }
    }

    // ── 发送与断开 ──────────────────────────────────────────────────────────

    /// <summary>发送一条文本消息（计入 8MiB 背压；对端不在/超限则断开）。</summary>
    private void SendData(Client c, byte[] payload)
    {
        var frame = EncodeFrame(0x1, payload);
        var remove = false;
        lock (_gate)
        {
            if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
            if (c.PendingBytes + payload.Length > _options.MaxPendingBytes)
            {
                remove = true;
            }
            else
            {
                c.PendingBytes += payload.Length;
                if (!c.Outbox.Writer.TryWrite(new OutboundFrame(frame, payload.Length, false)))
                {
                    c.PendingBytes = Math.Max(0, c.PendingBytes - payload.Length);
                    remove = true;
                }
            }
        }
        if (remove)
        {
            LogMessage($"Remote client {c.Address} dropped: pending bytes exceeded");
            RemoveClient(c.Id, "pending-bytes");
        }
    }

    private void SendControl(Client c, int opcode, ReadOnlySpan<byte> payload)
    {
        var frame = EncodeFrame(opcode, payload);
        lock (_gate)
        {
            if (!_running || !_clients.TryGetValue(c.Id, out var cur) || !ReferenceEquals(cur, c)) return;
            c.Outbox.Writer.TryWrite(new OutboundFrame(frame, 0, false));
        }
    }

    /// <summary>发送 reject 后断开（原版：先移出 clients、取消超时、更新计数，再发帧，1 秒兜底 cancel）。</summary>
    private void Reject(Client c, RemoteRejectReason reason)
    {
        try
        {
            var frame = EncodeFrame(0x1, RemoteCodec.Encode(new RemoteReject(reason)));
            DetachAndSendFinal(c, frame);
            LogMessage($"Remote reject reason={RemoteWire.ToWire(reason)} address={c.Address}");
        }
        catch (Exception ex)
        {
            LogMessage("Remote reject failed: " + ex.Message);
            RemoveClient(c.Id, "reject-error");
        }
    }

    /// <summary>协议错误：发 WebSocket close 帧（带 code）后断开。</summary>
    private void CloseWithCode(Client c, int code)
    {
        var payload = new byte[] { (byte)(code >> 8), (byte)(code & 0xff) };
        DetachAndSendFinal(c, EncodeFrame(0x8, payload));
    }

    private void DetachAndSendFinal(Client c, byte[] frame)
    {
        var detached = false;
        lock (_gate)
        {
            if (_clients.TryGetValue(c.Id, out var cur) && ReferenceEquals(cur, c))
            {
                _clients.Remove(c.Id);
                detached = true;
            }
        }
        if (!detached) return;
        StopTimeout(c);
        RaiseConnectionsChanged();
        if (c.Outbox.Writer.TryWrite(new OutboundFrame(frame, 0, true)))
        {
            // 写循环写完最后一帧后会 CleanupClient；这里 1 秒兜底（对应原版 asyncAfter 1s cancel）。
            _ = Task.Delay(1000).ContinueWith(
                _ => CleanupClient(c),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        else
        {
            CleanupClient(c);
        }
    }

    private void RemoveClient(long id, string reason)
    {
        Client? c;
        lock (_gate)
        {
            if (!_clients.Remove(id, out c)) c = null;
        }
        if (c is null) return;
        CleanupClient(c);
        RaiseConnectionsChanged();
        LogMessage($"Remote client removed ({reason}) address={c.Address} clients={ConnectionCount}");
    }

    private static void CleanupClient(Client c)
    {
        if (Interlocked.Exchange(ref c.Cleaned, 1) != 0) return;
        try { c.TimeoutTimer?.Dispose(); } catch { /* ignore */ }
        c.TimeoutTimer = null;
        try { c.Cts.Cancel(); } catch { /* ignore */ }
        try { c.Outbox.Writer.TryComplete(); } catch { /* ignore */ }
        try { c.Tcp.Close(); } catch { /* ignore */ }
        try { c.Tcp.Dispose(); } catch { /* ignore */ }
    }

    private bool IsCurrent(Client c)
    {
        lock (_gate) return _running && _clients.TryGetValue(c.Id, out var cur) && ReferenceEquals(cur, c);
    }

    private void TouchDeviceSafe(string digest, double unixNow, bool force)
    {
        try { _settings.TouchDevice(digest, unixNow, force); }
        catch (Exception ex) { LogMessage("Remote touch failed: " + ex.Message); }
    }

    // ── 地址 / 时间 / 日志 ──────────────────────────────────────────────────

    /// <summary>
    /// 本机可被局域网访问的私网地址（原版 localAddresses）：枚举 Up 的 IPv4/IPv6 单播地址，
    /// 用 RemoteAuth.IsPrivateAddress 过滤，去重排序。与原版 getifaddrs(IFF_UP) 一致：回环接口
    /// （Windows 的 Loopback Pseudo-Interface，状态 Up）上的 127.0.0.1 / ::1 也会出现在列表里，
    /// 因为原版 isPrivateAddress 把 127/8、::1、fe80::/10、fd00::/8 都算私网。
    /// </summary>
    public static IReadOnlyList<string> LocalAddresses()
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                IPInterfaceProperties props;
                try { props = ni.GetIPProperties(); }
                catch { continue; }
                foreach (var ua in props.UnicastAddresses)
                {
                    var addr = ua.Address;
                    if (addr.AddressFamily == AddressFamily.InterNetworkV6 && addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
                    if (addr.AddressFamily != AddressFamily.InterNetwork && addr.AddressFamily != AddressFamily.InterNetworkV6) continue;
                    var text = addr.ToString();
                    if (RemoteAuth.IsPrivateAddress(text)) set.Add(text);
                }
            }
        }
        catch
        {
            // 枚举失败时返回空列表；服务本身仍可用（客户端可手动填地址）。
        }
        return set.ToArray();
    }

    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>进程内单调时钟（秒），对应原版 ProcessInfo.processInfo.systemUptime。</summary>
    private static double Uptime => Clock.Elapsed.TotalSeconds;

    /// <summary>Unix 秒（Double），用于设备 lastSeen 等（协议里所有 *At 时间戳）。</summary>
    private static double NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private void LogMessage(string message)
    {
        var log = Log;
        if (log is null) return;
        try { log(message); } catch { /* ignore */ }
    }

    private void RaiseStatusChanged()
    {
        try { StatusChanged?.Invoke(); } catch { /* ignore */ }
    }

    private void RaiseConnectionsChanged()
    {
        try { ConnectionsChanged?.Invoke(); } catch { /* ignore */ }
    }

    // ── 帧格式 ──────────────────────────────────────────────────────────────

    private static byte[] EncodeFrame(int opcode, ReadOnlySpan<byte> payload)
    {
        var len = payload.Length;
        var headerLen = 2 + (len < 126 ? 0 : len <= 65535 ? 2 : 8);
        var frame = new byte[headerLen + len];
        frame[0] = (byte)(0x80 | (opcode & 0x0f)); // FIN=1，服务端帧不 mask
        if (len < 126)
        {
            frame[1] = (byte)len;
        }
        else if (len <= 65535)
        {
            frame[1] = 126;
            frame[2] = (byte)(len >> 8);
            frame[3] = (byte)len;
        }
        else
        {
            frame[1] = 127;
            var l = (long)len;
            for (var i = 0; i < 8; i++) frame[2 + i] = (byte)(l >> (8 * (7 - i)));
        }
        payload.CopyTo(frame.AsSpan(headerLen));
        return frame;
    }

    private static readonly byte[] PingFrame = EncodeFrame(0x9, ReadOnlySpan<byte>.Empty);

    // ── 内部类型 ────────────────────────────────────────────────────────────

    private sealed class Client
    {
        public long Id;
        public TcpClient Tcp = null!;
        public NetworkStream Stream = null!;
        public string Address = "";
        public string? Digest;
        public double LastResponse;
        public long PendingBytes;
        public Timer? TimeoutTimer;
        public CancellationTokenSource Cts = null!;
        public Channel<OutboundFrame> Outbox = null!;
        public Task? WriterTask;
        public int Cleaned;
    }

    private readonly record struct OutboundFrame(byte[] Frame, int PendingBytes, bool CloseAfter);

    private readonly record struct HandshakeRead(string Headers, byte[] Leftover);

    private readonly record struct WsFrame(bool Fin, int Opcode, byte[] Payload);

    private sealed class WsProtocolException : Exception
    {
        public int Code { get; }
        public WsProtocolException(int code) : base("websocket protocol error " + code) { Code = code; }
    }

    /// <summary>读取客户端 WebSocket 帧（客户端帧必须 mask；控制帧 ≤125 且不能分片；RSV 必须为 0）。</summary>
    private sealed class WsReader
    {
        private const int MaxControlPayload = 125;
        private readonly Stream _stream;
        private byte[] _buf;
        private int _pos;
        private int _len;

        public WsReader(Stream stream, byte[] leftover)
        {
            _stream = stream;
            _buf = leftover.Length > 0 ? leftover : new byte[4096];
            _len = leftover.Length;
            _pos = 0;
        }

        private async ValueTask<bool> EnsureAsync(int need, CancellationToken ct)
        {
            if (_len - _pos >= need) return true;
            if (_pos > 0)
            {
                var remaining = _len - _pos;
                if (remaining > 0) Buffer.BlockCopy(_buf, _pos, _buf, 0, remaining);
                _len = remaining;
                _pos = 0;
            }
            if (_buf.Length < need)
            {
                var size = Math.Max(16, _buf.Length);
                while (size < need) size *= 2;
                Array.Resize(ref _buf, size);
            }
            while (_len < need)
            {
                var n = await _stream.ReadAsync(_buf.AsMemory(_len, _buf.Length - _len), ct).ConfigureAwait(false);
                if (n == 0) return false;
                _len += n;
            }
            return true;
        }

        public async ValueTask<WsFrame?> ReadFrameAsync(int hardMaxPayload, CancellationToken ct)
        {
            if (!await EnsureAsync(2, ct).ConfigureAwait(false)) return null;
            var b0 = _buf[_pos];
            var b1 = _buf[_pos + 1];
            var fin = (b0 & 0x80) != 0;
            var rsv = b0 & 0x70;
            var opcode = b0 & 0x0f;
            var masked = (b1 & 0x80) != 0;
            var len7 = b1 & 0x7f;
            if (rsv != 0) throw new WsProtocolException(1002);
            var isControl = opcode >= 0x8;
            if (isControl && (!fin || len7 > MaxControlPayload)) throw new WsProtocolException(1002);
            if (!masked) throw new WsProtocolException(1002); // 客户端 → 服务端必须 mask（RFC6455）

            var headerLen = 2 + (len7 == 126 ? 2 : len7 == 127 ? 8 : 0) + 4;
            if (!await EnsureAsync(headerLen, ct).ConfigureAwait(false)) return null;

            // EnsureAsync 可能压缩/扩容，这里按当前 _pos 重新读取。
            len7 = _buf[_pos + 1] & 0x7f;
            var p = _pos + 2;
            long payloadLen;
            if (len7 == 126)
            {
                payloadLen = ((long)_buf[p] << 8) | _buf[p + 1];
                p += 2;
            }
            else if (len7 == 127)
            {
                ulong v = 0;
                for (var i = 0; i < 8; i++) v = (v << 8) | _buf[p + i];
                p += 8;
                if ((v & 0x8000_0000_0000_0000UL) != 0) throw new WsProtocolException(1002);
                if (v > (ulong)hardMaxPayload) throw new WsProtocolException(1009);
                payloadLen = (long)v;
            }
            else
            {
                payloadLen = len7;
            }
            if (payloadLen > hardMaxPayload) throw new WsProtocolException(1009);
            if (isControl && payloadLen > MaxControlPayload) throw new WsProtocolException(1002);

            var maskKey = new byte[] { _buf[p], _buf[p + 1], _buf[p + 2], _buf[p + 3] };
            var total = headerLen + (int)payloadLen;
            if (!await EnsureAsync(total, ct).ConfigureAwait(false)) return null;

            var payload = payloadLen == 0 ? Array.Empty<byte>() : new byte[payloadLen];
            if (payloadLen > 0)
            {
                Buffer.BlockCopy(_buf, _pos + headerLen, payload, 0, payload.Length);
                for (var i = 0; i < payload.Length; i++) payload[i] ^= maskKey[i & 3];
            }
            _pos += total;
            return new WsFrame(fin, opcode, payload);
        }
    }
}
