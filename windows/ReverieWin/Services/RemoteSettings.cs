// RemoteSettings.cs — 远程服务独立持久化（remote.json），对应原版 SettingsStore 里的 remoteEnabled /
// remotePairingCode / remoteDevices 三项，以及 RemoteServer / RemoteStateBridge 对它们的读写。
//
// 设计取舍：
// - 不碰主项目现有 settings 文件/类型（lead 并行编辑），单独存 %LOCALAPPDATA%\ReverieWin\remote.json；
//   默认关闭（与原版 remoteEnabled 默认 false 一致）。
// - 设备表只存 token 的 SHA-256（原版 RemoteDevice.tokenSha256），不存 token 明文。
// - 服务端 / 设置页 / 测试可各自构造一个 store 指向不同文件；线程安全，写盘失败不抛（记录 LastError）。

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReverieWin.Services;

/// <summary>已配对设备（原版 RemoteDevice；字段名与线上无关，仅本机持久化用）。</summary>
public sealed class RemoteDeviceInfo
{
    /// <summary>设备名（沿用 hello.device 的原始值，不 trim；原版 RemoteDevice.name）。</summary>
    public string Name { get; set; } = "";

    /// <summary>设备 token 的 SHA-256 小写十六进制（64 位）。</summary>
    public string TokenSha256 { get; set; } = "";

    /// <summary>配对时间（Unix 秒）。</summary>
    public double PairedAt { get; set; }

    /// <summary>最近活跃时间（Unix 秒；最多每 60 秒刷新一次）。</summary>
    public double LastSeen { get; set; }

    public RemoteDeviceInfo Clone() => new()
    {
        Name = Name,
        TokenSha256 = TokenSha256,
        PairedAt = PairedAt,
        LastSeen = LastSeen,
    };
}

/// <summary>AddDevice 的返回值：落盘后的设备记录 + 仅此一次返回的 token 明文。</summary>
public sealed record RemotePairedDevice(RemoteDeviceInfo Device, string Token);

/// <summary>
/// 远程设置存储：enabled + pairingCode + devices，独立文件 remote.json。
/// 所有公开成员线程安全；Changed 事件在锁外触发。
/// </summary>
public sealed class RemoteSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<RemoteDeviceInfo> _devices = new();
    private bool _enabled;
    private string _pairingCode = "";
    private string? _lastError;

    /// <summary>打开（或首次创建）remote.json。path 缺省用 %LOCALAPPDATA%\ReverieWin\remote.json。</summary>
    public RemoteSettingsStore(string? path = null)
    {
        _path = string.IsNullOrWhiteSpace(path) ? DefaultPath() : Path.GetFullPath(path);
        Load();
    }

    /// <summary>默认存储位置：%LOCALAPPDATA%\ReverieWin\remote.json。</summary>
    public static string DefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root)) root = AppContext.BaseDirectory;
        return Path.Combine(root, "ReverieWin", "remote.json");
    }

    public string FilePath => _path;

    /// <summary>最近一次读写失败原因（成功为 null）；设置页/日志可展示。</summary>
    public string? LastError
    {
        get { lock (_gate) return _lastError; }
    }

    /// <summary>远程服务开关；默认 false（原版 remoteEnabled 默认 false）。写入即落盘并触发 Changed。</summary>
    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            bool changed;
            lock (_gate)
            {
                changed = _enabled != value;
                if (changed)
                {
                    _enabled = value;
                    SaveLocked();
                }
            }
            if (changed) RaiseChanged();
        }
    }

    /// <summary>当前 6 位配对码（设置页「显示配对码」用；对端是手机时也可用二维码，本项目只暴露文本码）。</summary>
    public string PairingCode
    {
        get { lock (_gate) return _pairingCode; }
    }

    /// <summary>设备列表快照（深拷贝，随便改不影响存储）。</summary>
    public IReadOnlyList<RemoteDeviceInfo> Devices
    {
        get
        {
            lock (_gate)
            {
                var list = new List<RemoteDeviceInfo>(_devices.Count);
                foreach (var d in _devices) list.Add(d.Clone());
                return list;
            }
        }
    }

    /// <summary>enabled / pairingCode / devices 任一变化时触发（TouchDevice 与纯 Save 不触发）。</summary>
    public event Action? Changed;

    /// <summary>重新读盘；文件缺失/损坏/字段非法时回落到默认值并写回一个合法的 remote.json。</summary>
    public void Load()
    {
        bool changed;
        lock (_gate)
        {
            _lastError = null;
            var loaded = false;
            try
            {
                if (File.Exists(_path))
                {
                    var text = File.ReadAllText(_path, Encoding.UTF8);
                    var file = JsonSerializer.Deserialize<RemoteSettingsFile>(text, JsonOptions);
                    if (file is not null)
                    {
                        _enabled = file.Enabled;
                        _pairingCode = RemoteAuth.ValidCode(file.PairingCode) ? file.PairingCode! : "";
                        _devices.Clear();
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var d in file.Devices ?? new List<RemoteDeviceInfo>())
                        {
                            if (d is null) continue;
                            var name = d.Name ?? "";
                            var digest = d.TokenSha256 ?? "";
                            if (name.Length == 0 || digest.Length == 0) continue;
                            if (!seen.Add(digest)) continue;
                            _devices.Add(new RemoteDeviceInfo
                            {
                                Name = name,
                                TokenSha256 = digest,
                                PairedAt = Fin(d.PairedAt),
                                LastSeen = Fin(d.LastSeen),
                            });
                        }
                        loaded = true;
                    }
                }
            }
            catch (Exception ex)
            {
                // 损坏的 remote.json：不崩溃，回落到默认值（远程关闭、新配对码、空设备表），随后覆盖写回。
                _lastError = "读取 remote.json 失败：" + ex.Message;
                loaded = false;
            }

            changed = !loaded || !RemoteAuth.ValidCode(_pairingCode);
            if (changed)
            {
                _enabled = loaded && _enabled;
                _devices.Clear();
                _pairingCode = RemoteAuth.NewPairingCode();
            }
            // 首次运行/修复后落盘，保证配对码跨重启稳定。
            if (changed || !File.Exists(_path)) SaveLocked();
        }
        if (changed) RaiseChanged();
    }

    /// <summary>强制落盘（正常情况下各写操作已自动保存；设置页「保存」或退出时也可调用）。</summary>
    public bool Save()
    {
        lock (_gate) return SaveLocked();
    }

    /// <summary>换一个新配对码（旧码立即失效；已配对设备不受影响）。返回新码。</summary>
    public string RegeneratePairingCode()
    {
        string code;
        lock (_gate)
        {
            code = RemoteAuth.NewPairingCode();
            _pairingCode = code;
            SaveLocked();
        }
        RaiseChanged();
        return code;
    }

    /// <summary>
    /// 新增已配对设备。token 为 null 时生成新 token（调用方直接把同一 token 发给设备）；
    /// token 非 null 时（测试/迁移用）按其 SHA-256 存档。返回设备记录与 token 明文（仅此一次）。
    /// </summary>
    public RemotePairedDevice AddDevice(string deviceName, double now, string? token = null)
    {
        if (string.IsNullOrEmpty(deviceName)) deviceName = "Device";
        var plain = token ?? RemoteAuth.NewToken();
        var digest = RemoteAuth.TokenSha256(plain);
        RemoteDeviceInfo info;
        lock (_gate)
        {
            // 同摘要（同 token 重新配对）时替换旧记录，避免重复行。
            _devices.RemoveAll(d => string.Equals(d.TokenSha256, digest, StringComparison.Ordinal));
            info = new RemoteDeviceInfo { Name = deviceName, TokenSha256 = digest, PairedAt = now, LastSeen = now };
            _devices.Add(info);
            SaveLocked();
        }
        RaiseChanged();
        return new RemotePairedDevice(info.Clone(), plain);
    }

    /// <summary>按 token 摘要删除设备；返回是否确实删除。调用方随后应通知 RemoteServer.DevicesChanged()。</summary>
    public bool RemoveDevice(string tokenSha256)
    {
        bool removed;
        lock (_gate)
        {
            removed = _devices.RemoveAll(d => string.Equals(d.TokenSha256, tokenSha256, StringComparison.Ordinal)) > 0;
            if (removed) SaveLocked();
        }
        if (removed) RaiseChanged();
        return removed;
    }

    /// <summary>按设备名或摘要前缀删除（设置页 UI 便捷用）；返回删除数量。</summary>
    public int RemoveDevices(Func<RemoteDeviceInfo, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        int removed;
        lock (_gate)
        {
            removed = _devices.RemoveAll(d => predicate(d.Clone()));
            if (removed > 0) SaveLocked();
        }
        if (removed > 0) RaiseChanged();
        return removed;
    }

    /// <summary>是否存在该 token 摘要对应的设备。</summary>
    public bool HasDevice(string tokenSha256)
    {
        lock (_gate)
        {
            foreach (var d in _devices)
                if (string.Equals(d.TokenSha256, tokenSha256, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>当前所有设备 token 摘要的集合（服务器做设备撤销检查用）。</summary>
    public HashSet<string> DeviceDigests()
    {
        lock (_gate)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in _devices) set.Add(d.TokenSha256);
            return set;
        }
    }

    /// <summary>
    /// 刷新设备 lastSeen：仅当 force 或 now - lastSeen >= 60 时更新并落盘（原版 RemoteStateBridge.touch）。
    /// 返回是否更新。不触发 Changed（避免每秒/每分钟刷 UI），但会写盘。
    /// </summary>
    public bool TouchDevice(string tokenSha256, double now, bool force = false)
    {
        lock (_gate)
        {
            foreach (var d in _devices)
            {
                if (!string.Equals(d.TokenSha256, tokenSha256, StringComparison.Ordinal)) continue;
                if (force || now - d.LastSeen >= 60)
                {
                    d.LastSeen = now;
                    SaveLocked();
                    return true;
                }
                return false;
            }
            return false;
        }
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch { /* 订阅者异常不应影响存储/服务端 */ }
    }

    private bool SaveLocked()
    {
        try
        {
            var file = new RemoteSettingsFile
            {
                Enabled = _enabled,
                PairingCode = _pairingCode,
                Devices = _devices,
            };
            var json = JsonSerializer.Serialize(file, JsonOptions);
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, _path, overwrite: true);
            _lastError = null;
            return true;
        }
        catch (Exception ex)
        {
            _lastError = "写入 remote.json 失败：" + ex.Message;
            return false;
        }
    }

    private static double Fin(double value) => double.IsFinite(value) ? value : 0;
}

/// <summary>remote.json 的落盘结构（enabled / pairingCode / devices）。</summary>
internal sealed class RemoteSettingsFile
{
    public bool Enabled { get; set; }
    public string? PairingCode { get; set; }
    public List<RemoteDeviceInfo>? Devices { get; set; }
}
